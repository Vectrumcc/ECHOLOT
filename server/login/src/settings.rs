//! What the service is told from outside (.env.example). Whatever is missing or wrong ends the start with one clear sentence.

use std::net::{IpAddr, SocketAddr};
use std::str::FromStr;

use ipnet::IpNet;
use lettre::message::Mailbox;
use sqlx::postgres::PgConnectOptions;
use url::Url;

pub struct Settings {
    /// Address of this service and of the browser version, without a slash at the end.
    pub public_url: String,
    pub web_url: String,
    pub app: PgConnectOptions,
    pub owner: PgConnectOptions,
    pub proxies: Vec<IpNet>,
    /// None = only on this computer: the digits go into the log.
    pub mail: Option<MailSettings>,
    pub pass_secret: String,
    pub listen: SocketAddr,
}

pub struct MailSettings {
    pub host: String,
    pub port: u16,
    pub login: Option<(String, String)>,
    pub from: Mailbox,
}

impl Settings {
    /// `get` looks a variable up; an empty one counts as missing.
    pub fn read(get: impl Fn(&str) -> Option<String>) -> Result<Self, String> {
        let get = |name: &str| get(name).map(|v| v.trim().to_owned()).filter(|v| !v.is_empty());
        let need = |name: &str, what: &str| get(name).ok_or(format!("{name} is missing: {what}"));

        let (public_url, here) =
            site("PUBLIC_URL", &need("PUBLIC_URL", "the address of this service, for example https://login.example.com")?)?;
        let (web_url, _) =
            site("WEB_URL", &need("WEB_URL", "the address of the browser version, for example https://game.example.com")?)?;
        let app = database("DATABASE_URL", &need("DATABASE_URL", "the database as echolot_app")?)?;
        let owner = database("OWNER_DATABASE_URL", &need("OWNER_DATABASE_URL", "the database as echolot_owner")?)?;

        let mut proxies = Vec::new();
        let list = get("TRUSTED_PROXY").unwrap_or_default();
        for text in list.split(',').map(str::trim).filter(|t| !t.is_empty()) {
            let net = IpNet::from_str(text).or_else(|_| IpAddr::from_str(text).map(IpNet::from));
            proxies.push(net.map_err(|_| {
                format!(
                    "TRUSTED_PROXY must be addresses or networks, separated by commas, for example 172.18.0.0/16, not: {text}"
                )
            })?);
        }

        let mail = match get("SMTP_HOST") {
            Some(host) => Some(MailSettings {
                host,
                port: number("SMTP_PORT", get("SMTP_PORT"), 587)?,
                login: match (get("SMTP_USER"), get("SMTP_PASSWORD")) {
                    (Some(user), Some(password)) => Some((user, password)),
                    (None, None) => None,
                    _ => return Err("SMTP_USER and SMTP_PASSWORD belong together: set both or neither.".into()),
                },
                from: need("MAIL_FROM", "the sender of the mails, for example ECHOLOT <echolot@example.com>")?
                    .parse()
                    .map_err(|_| "MAIL_FROM must be an e-mail address, for example ECHOLOT <echolot@example.com>")?,
            }),
            None if here => None,
            None => {
                return Err("SMTP_HOST is missing: without a mail server nobody can sign up. \
                            Only with PUBLIC_URL on 127.0.0.1 or localhost it works without."
                    .into());
            }
        };

        let pass_secret = need("PASS_SECRET", "at least 32 random characters, the same as for the relay")?;
        if pass_secret.chars().count() < 32 {
            return Err("PASS_SECRET must have at least 32 characters.".into());
        }
        let ip = get("LISTEN").unwrap_or("127.0.0.1".into());
        let ip =
            IpAddr::from_str(&ip).map_err(|_| "LISTEN must be an address of this computer, for example 127.0.0.1 or 0.0.0.0.")?;
        let listen = SocketAddr::new(ip, number("PORT", get("PORT"), 8080)?);
        Ok(Self { public_url, web_url, app, owner, proxies, mail, pass_secret, listen })
    }

    pub fn https(&self) -> bool {
        self.public_url.starts_with("https:")
    }
}

/// A full address without a path. True = it is on this computer, and only there http is enough: elsewhere anybody on the way could read
/// the passwords.
fn site(name: &str, text: &str) -> Result<(String, bool), String> {
    let wrong = || format!("{name} must be a full address without a path, for example https://login.example.com, not: {text}");
    let url = Url::parse(text).map_err(|_| wrong())?;
    let here = matches!(url.host_str(), Some("127.0.0.1" | "localhost"));
    let bare = url.path() == "/" && url.query().is_none() && url.fragment().is_none();
    if !bare || !url.username().is_empty() || url.password().is_some() || !matches!(url.scheme(), "https" | "http") {
        return Err(wrong());
    }
    if url.scheme() == "http" && !here {
        return Err(format!("{name} must begin with https://, only 127.0.0.1 and localhost work without."));
    }
    Ok((url.origin().ascii_serialization(), here))
}

fn number(name: &str, text: Option<String>, otherwise: u16) -> Result<u16, String> {
    match text {
        None => Ok(otherwise),
        Some(t) => t.parse().ok().filter(|n| *n > 0).ok_or(format!("{name} must be a number from 1 to 65535.")),
    }
}

fn database(name: &str, text: &str) -> Result<PgConnectOptions, String> {
    // The text itself stays out of the message: it contains the password.
    let wrong = || format!("{name} must look like postgres://user:password@host:5432/database");
    if !text.starts_with("postgres://") && !text.starts_with("postgresql://") {
        return Err(wrong());
    }
    Ok(PgConnectOptions::from_str(text).map_err(|_| wrong())?.application_name("echolot-login"))
}

#[cfg(test)]
mod tests {
    use super::*;

    const GOOD: &[(&str, &str)] = &[
        ("PUBLIC_URL", "https://login.example.com"),
        ("WEB_URL", "https://game.example.com/"),
        ("DATABASE_URL", "postgres://echolot_app:x@db/echolot"),
        ("OWNER_DATABASE_URL", "postgres://echolot_owner:x@db/echolot"),
        ("SMTP_HOST", "mail.example.com"),
        ("MAIL_FROM", "ECHOLOT <echolot@example.com>"),
        ("PASS_SECRET", "0123456789012345678901234567890123456789"),
    ];

    fn with(changes: &[(&str, &str)]) -> Result<Settings, String> {
        Settings::read(|name| changes.iter().chain(GOOD).find(|(n, _)| *n == name).map(|(_, v)| v.to_string()))
    }

    #[test]
    fn good_settings() {
        let s = with(&[("TRUSTED_PROXY", "172.16.0.0/12, 10.0.0.1")]).unwrap_or_else(|e| panic!("{e}"));
        assert_eq!(s.public_url, "https://login.example.com");
        assert_eq!(s.web_url, "https://game.example.com");
        assert_eq!(s.listen.to_string(), "127.0.0.1:8080");
        assert_eq!(s.proxies.len(), 2);
        assert!(s.https());
        let mail = s.mail.expect("mail");
        assert_eq!((mail.port, mail.login), (587, None));
    }

    #[test]
    fn each_wrong_setting_says_its_name() {
        for (name, value) in [
            ("PUBLIC_URL", ""),
            ("PUBLIC_URL", "login.example.com"),
            ("PUBLIC_URL", "https://login.example.com/path"),
            ("PUBLIC_URL", "http://login.example.com"),
            ("PUBLIC_URL", "http://127.0.0.1.example.com"),
            ("WEB_URL", ""),
            ("WEB_URL", "http://game.example.com"),
            ("DATABASE_URL", ""),
            ("DATABASE_URL", "mysql://x"),
            ("OWNER_DATABASE_URL", ""),
            ("TRUSTED_PROXY", "everybody"),
            ("SMTP_HOST", ""),
            ("SMTP_PORT", "mail"),
            ("SMTP_USER", "only-half"),
            ("MAIL_FROM", ""),
            ("MAIL_FROM", "nobody"),
            ("PASS_SECRET", ""),
            ("PASS_SECRET", "too short"),
            ("LISTEN", "here"),
            ("PORT", "0"),
        ] {
            let text = with(&[(name, value)]).err().unwrap_or_else(|| panic!("{name}={value} was accepted"));
            assert!(text.contains(name), "{name}={value}: {text}");
        }
    }

    #[test]
    fn without_mail_only_on_this_computer() {
        for url in ["http://127.0.0.1:8080", "http://localhost:8080"] {
            let s = with(&[("PUBLIC_URL", url), ("SMTP_HOST", "")]).unwrap_or_else(|e| panic!("{e}"));
            assert!(s.mail.is_none() && !s.https());
        }
        assert!(with(&[("PUBLIC_URL", "https://login.example.com"), ("SMTP_HOST", "")]).is_err());
    }

    #[test]
    fn passwords_of_the_database_stay_out_of_the_message() {
        let text = with(&[("DATABASE_URL", "http://echolot_app:hidden@db/x")]).err().expect("wrong");
        assert!(!text.contains("hidden"));
    }
}
