//! Mails: plain text, sent by a task of their own, so that nobody can tell from the time of an answer whether one was sent.

use std::time::Duration;

use lettre::message::Mailbox;
use lettre::message::header::ContentType;
use lettre::transport::smtp::authentication::Credentials;
use lettre::transport::smtp::client::{Tls, TlsParameters};
use lettre::{Address, AsyncSmtpTransport, AsyncTransport, Message, Tokio1Executor};
use tokio::sync::mpsc;
use tokio::task::JoinHandle;

use crate::log;
use crate::pages::texts::{Lang, masked};
use crate::settings::MailSettings;

pub struct Mail {
    to: String,
    subject: &'static str,
    text: String,
    digits: Option<String>,
}

impl Mail {
    fn new(to: &str, subject: &'static str, text: String) -> Self {
        Self { to: to.to_owned(), subject, text, digits: None }
    }

    fn with_digits(to: &str, subject: &'static str, digits: &str, text: String) -> Self {
        Self { digits: Some(digits.to_owned()), ..Self::new(to, subject, text) }
    }

    pub fn sign_up(to: &str, l: Lang, digits: &str) -> Self {
        let text = l.t(
            "Willkommen an Bord.\n\nDeine sechs Ziffern für ECHOLOT:\n\n    {}\n\nTippe sie auf der Seite ein, auf der du dich angemeldet hast. \
             Sie gelten 30 Minuten.\n\nWenn du das nicht warst, kannst du diese Mail löschen. Ohne die Ziffern entsteht kein Konto.",
            "Welcome aboard.\n\nYour six digits for ECHOLOT:\n\n    {}\n\nType them in on the page where you signed up. \
             They are valid for 30 minutes.\n\nIf this was not you, you can delete this mail. Without the digits there will be no account.",
        );
        Self::with_digits(
            to,
            l.t("Deine sechs Ziffern für ECHOLOT", "Your six digits for ECHOLOT"),
            digits,
            text.replace("{}", digits),
        )
    }

    /// Somebody signs up with an address that has an account. The page looks the same as always, only this mail tells.
    pub fn known(to: &str, l: Lang) -> Self {
        let text = l.t(
            "Jemand wollte mit dieser Adresse ein Konto für ECHOLOT anlegen. Du hast schon eins.\n\nWenn du das warst: Wähle „Anmelden“. \
             Weißt du dein Passwort nicht mehr, wähle „Passwort vergessen“.\n\nWenn du das nicht warst, musst du nichts tun. \
             An deinem Konto hat sich nichts geändert.",
            "Somebody wanted to create an account for ECHOLOT with this address. You already have one.\n\nIf this was you: choose “Sign in”. \
             If you no longer know your password, choose “Forgotten password”.\n\nIf this was not you, there is nothing to do. \
             Nothing about your account has changed.",
        );
        Self::new(to, l.t("Du hast schon ein Konto für ECHOLOT", "You already have an account for ECHOLOT"), text.into())
    }

    pub fn password(to: &str, l: Lang, digits: &str) -> Self {
        let text = l.t(
            "Deine sechs Ziffern für ein neues Passwort:\n\n    {}\n\nTippe sie auf der Seite ein, auf der du danach gefragt hast. \
             Sie gelten 30 Minuten.\n\nWenn du das nicht warst, kannst du diese Mail löschen. Dein Passwort bleibt, wie es ist.",
            "Your six digits for a new password:\n\n    {}\n\nType them in on the page where you asked for them. \
             They are valid for 30 minutes.\n\nIf this was not you, you can delete this mail. Your password stays as it is.",
        );
        Self::with_digits(to, l.t("Neues Passwort für ECHOLOT", "New password for ECHOLOT"), digits, text.replace("{}", digits))
    }

    pub fn new_address(to: &str, l: Lang, digits: &str) -> Self {
        let text = l.t(
            "Diese Adresse soll zu einem Konto für ECHOLOT gehören. Deine sechs Ziffern:\n\n    {}\n\nTippe sie auf der Seite ein, \
             auf der du die Adresse geändert hast. Sie gelten 30 Minuten.\n\nWenn du das nicht warst, kannst du diese Mail löschen.",
            "This address is to belong to an account for ECHOLOT. Your six digits:\n\n    {}\n\nType them in on the page \
             where you changed the address. They are valid for 30 minutes.\n\nIf this was not you, you can delete this mail.",
        );
        Self::with_digits(to, l.t("Neue Adresse für ECHOLOT", "New address for ECHOLOT"), digits, text.replace("{}", digits))
    }

    /// To the address before: whoever has taken an account over cannot do it silently.
    pub fn moved(to: &str, l: Lang) -> Self {
        let text = l.t(
            "Dein Konto für ECHOLOT hat jetzt eine andere E-Mail-Adresse. Diese hier gehört nicht mehr dazu.\n\n\
             Wenn du das nicht warst, antworte auf diese Mail.",
            "Your account for ECHOLOT has another e-mail address now. This one no longer belongs to it.\n\n\
             If this was not you, reply to this mail.",
        );
        Self::new(to, l.t("Deine Adresse für ECHOLOT wurde geändert", "Your address for ECHOLOT was changed"), text.into())
    }

    pub fn unused(to: &str, l: Lang) -> Self {
        let text = l.t(
            "Du hast ECHOLOT fast zwei Jahre nicht gespielt. In 30 Tagen löschen wir dein Konto mit allen Spielständen.\n\n\
             Willst du es behalten, melde dich einfach einmal im Spiel an. Sonst musst du nichts tun.",
            "You have not played ECHOLOT for almost two years. In 30 days we will delete your account with all saves.\n\n\
             If you want to keep it, just sign in once in the game. Otherwise there is nothing to do.",
        );
        Self::new(
            to,
            l.t("Dein Konto für ECHOLOT wird bald gelöscht", "Your account for ECHOLOT will be deleted soon"),
            text.into(),
        )
    }
}

/// Sends mails, or writes the digits into the log if there is no mail server.
#[derive(Clone)]
pub struct Post {
    server: Option<(AsyncSmtpTransport<Tokio1Executor>, Mailbox)>,
}

impl Post {
    pub fn new(settings: Option<&MailSettings>) -> Result<Self, String> {
        let Some(s) = settings else { return Ok(Self { server: None }) };
        // Only to a mail server on this computer the way may be open. Everywhere else it is encrypted, or nothing is sent.
        let tls = if matches!(s.host.as_str(), "127.0.0.1" | "localhost" | "::1") {
            Tls::None
        } else {
            let tls = TlsParameters::new(s.host.clone()).map_err(|_| "SMTP_HOST must be the name of the mail server.")?;
            if s.port == 465 { Tls::Wrapper(tls) } else { Tls::Required(tls) }
        };
        let mut server = AsyncSmtpTransport::<Tokio1Executor>::builder_dangerous(&s.host)
            .port(s.port)
            .tls(tls)
            .timeout(Some(Duration::from_secs(20)));
        if let Some((user, password)) = &s.login {
            server = server.credentials(Credentials::new(user.clone(), password.clone()));
        }
        Ok(Self { server: Some((server.build(), s.from.clone())) })
    }

    /// Starts the task that sends. It ends when nobody can order anything any more and everything is out.
    pub fn start(&self) -> (mpsc::Sender<Mail>, JoinHandle<()>) {
        let (orders, mut open) = mpsc::channel::<Mail>(500);
        let post = self.clone();
        let task = tokio::spawn(async move {
            while let Some(mail) = open.recv().await {
                post.deliver(&mail).await;
            }
        });
        (orders, task)
    }

    /// False = not sent, but later it might work.
    pub async fn deliver(&self, mail: &Mail) -> bool {
        let Some((server, from)) = &self.server else {
            let what = mail.digits.as_deref().map_or(mail.subject.to_owned(), |d| format!("the digits are {d}"));
            log(&format!("No mail server is set. For {}: {what}", masked(&mail.to)));
            return true;
        };
        let Ok(to) = mail.to.parse::<Address>() else { return true };
        let message = Message::builder()
            .from(from.clone())
            .to(Mailbox::new(None, to))
            .message_id(Some(format!("<{}@{}>", uuid::Uuid::new_v4(), from.email.domain())))
            .subject(mail.subject)
            .header(ContentType::TEXT_PLAIN)
            .body(mail.text.clone() + "\n");
        let Ok(message) = message else {
            log("A mail could not be written.");
            return true;
        };
        for pause in [2, 10, 0] {
            match server.send(message.clone()).await {
                Ok(_) => return true,
                Err(e) => {
                    // Only the number: the text of the mail server often repeats the address.
                    let code = e.status().map_or("no answer".to_owned(), |c| format!("error {c}"));
                    log(&format!("A mail could not be sent ({code})."));
                    if e.is_permanent() {
                        return true;
                    }
                }
            }
            tokio::time::sleep(Duration::from_secs(pause)).await;
        }
        false
    }
}
