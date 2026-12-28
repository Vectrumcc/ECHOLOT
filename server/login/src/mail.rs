//! Mails: plain text, each sent by a task of its own, so that nobody can tell from the time of an answer whether one was sent.

use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Duration;

use lettre::message::Mailbox;
use lettre::message::header::ContentType;
use lettre::transport::smtp::authentication::Credentials;
use lettre::transport::smtp::client::{Tls, TlsParameters};
use lettre::{Address, AsyncSmtpTransport, AsyncTransport, Message, Tokio1Executor};
use tokio::sync::Semaphore;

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

/// So many mails go out at the same time: one slow mail server must not hold up everybody's digits.
const SENDERS: usize = 5;
/// So many may wait for that, or for their next try.
const MOST_WAITING: u32 = 2000;
/// Many mail servers let a stranger wait for some minutes before they take the first mail. After half an hour the digits are worthless.
const PAUSES: [u64; 5] = [5, 60, 180, 420, 600];

/// Sends mails, or writes the digits into the log if there is no mail server.
#[derive(Clone)]
pub struct Post {
    server: Option<(AsyncSmtpTransport<Tokio1Executor>, Mailbox)>,
    senders: Arc<Semaphore>,
    waiting: Arc<Semaphore>,
    /// The mail server has taken a mail since the start.
    works: Arc<AtomicBool>,
}

#[derive(Clone, Copy, PartialEq)]
pub enum Sent {
    Yes,
    /// Refused for good.
    Never,
    /// This one not now, but others may work.
    Later,
    /// The mail server does not answer at all.
    NoAnswer,
}

impl Post {
    pub fn new(settings: Option<&MailSettings>) -> Result<Self, String> {
        let server = settings.map(connect).transpose()?;
        let waiting = Arc::new(Semaphore::new(MOST_WAITING as usize));
        Ok(Self { server, senders: Arc::new(Semaphore::new(SENDERS)), waiting, works: Arc::default() })
    }

    /// Never waits, so that the time of an answer says nothing about a mail.
    pub fn send(&self, mail: Mail) {
        let Ok(place) = self.waiting.clone().try_acquire_owned() else {
            return log("Too many mails are waiting, one was dropped.");
        };
        let post = self.clone();
        tokio::spawn(async move {
            post.keep_trying(&mail).await;
            drop(place);
        });
    }

    async fn keep_trying(&self, mail: &Mail) {
        for pause in PAUSES.map(Some).into_iter().chain([None]) {
            // Whoever waits for a next try holds no place, and stands at the end of the line again after it.
            let turn = self.senders.acquire().await;
            let sent = self.deliver(mail).await;
            drop(turn);
            match (sent, pause) {
                (Sent::Yes | Sent::Never, _) => return,
                (_, Some(seconds)) => tokio::time::sleep(Duration::from_secs(seconds)).await,
                (_, None) => log("A mail was given up."),
            }
        }
    }

    /// At the end: what is on its way still goes out, but nobody waits for long.
    pub async fn finish(&self) {
        let all = self.waiting.acquire_many(MOST_WAITING);
        if tokio::time::timeout(Duration::from_secs(5), all).await.is_err() {
            log(&format!("{} mails were not sent.", MOST_WAITING as usize - self.waiting.available_permits()));
        }
    }

    /// If not, a refusal may be meant for us and not for the receiver.
    pub fn works(&self) -> bool {
        self.works.load(Ordering::Relaxed)
    }

    /// One try.
    pub async fn deliver(&self, mail: &Mail) -> Sent {
        let Some((server, from)) = &self.server else {
            let what = mail.digits.as_deref().map_or(mail.subject.to_owned(), |d| format!("the digits are {d}"));
            log(&format!("No mail server is set. For {}: {what}", masked(&mail.to)));
            return Sent::Yes;
        };
        let Ok(to) = mail.to.parse::<Address>() else { return Sent::Never };
        let message = Message::builder()
            .from(from.clone())
            .to(Mailbox::new(None, to))
            .message_id(Some(format!("<{}@{}>", uuid::Uuid::new_v4(), from.email.domain())))
            .subject(mail.subject)
            .header(ContentType::TEXT_PLAIN)
            .body(mail.text.clone() + "\n");
        let Ok(message) = message else {
            log("A mail could not be written.");
            return Sent::Never;
        };
        match server.send(message).await {
            Ok(_) => {
                self.works.store(true, Ordering::Relaxed);
                Sent::Yes
            }
            Err(e) => {
                // Only the number: the text of the mail server often repeats the address.
                let code = e.status().map_or("no answer".to_owned(), |c| format!("error {c}"));
                log(&format!("A mail could not be sent ({code})."));
                match e.status() {
                    _ if e.is_permanent() => Sent::Never,
                    Some(_) => Sent::Later,
                    None => Sent::NoAnswer,
                }
            }
        }
    }
}

fn connect(s: &MailSettings) -> Result<(AsyncSmtpTransport<Tokio1Executor>, Mailbox), String> {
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
    Ok((server.build(), s.from.clone()))
}
