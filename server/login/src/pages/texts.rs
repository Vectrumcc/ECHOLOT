//! Language, and small pieces of text. The longer texts stand where they are used, German first, as in the game.

use axum::http::HeaderMap;
use axum::http::header::ACCEPT_LANGUAGE;
use url::form_urlencoded;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Lang {
    De,
    En,
}

impl Lang {
    pub fn t<'a>(self, de: &'a str, en: &'a str) -> &'a str {
        if self == Self::De { de } else { en }
    }

    pub fn code(self) -> &'static str {
        self.t("de", "en")
    }

    /// What somebody has chosen is in the address, otherwise the first language of the browser counts, as in the game.
    pub fn of(query: Option<&str>, headers: &HeaderMap) -> Self {
        let chosen = form_urlencoded::parse(query.unwrap_or_default().as_bytes()).find(|(name, _)| name == "lang");
        match chosen.as_ref().map(|(_, value)| value.as_ref()) {
            Some("de") => Self::De,
            Some("en") => Self::En,
            _ => {
                let first = headers.get(ACCEPT_LANGUAGE).and_then(|v| v.to_str().ok()).unwrap_or_default();
                let first = first.split([',', ';', '-']).next().unwrap_or_default().trim();
                if first.eq_ignore_ascii_case("de") { Self::De } else { Self::En }
            }
        }
    }
}

impl From<&str> for Lang {
    fn from(code: &str) -> Self {
        if code == "de" { Self::De } else { Self::En }
    }
}

/// j…@example.com: enough to recognise one's own address, too little for somebody who looks over the shoulder.
pub fn masked(email: &str) -> String {
    let (name, domain) = email.rsplit_once('@').unwrap_or((email, ""));
    format!("{}…@{domain}", name.chars().next().unwrap_or_default())
}

/// The address as it is written to, and in small letters as it is looked up. None = this is no address.
pub fn email(text: &str) -> Option<(String, String)> {
    let text = text.trim();
    let (name, domain) = text.rsplit_once('@')?;
    // Domains with umlauts have a second spelling: they must not become two accounts.
    let domain = url::Host::parse(domain).ok().filter(|h| matches!(h, url::Host::Domain(_)))?.to_string();
    let whole = format!("{name}@{domain}");
    let fits = domain.contains('.') && whole.len() <= 254 && name.is_ascii() && whole.parse::<lettre::Address>().is_ok();
    // Quoted names may contain almost anything; nobody has one.
    let plain = !name.contains(|c: char| c == '"' || c.is_ascii_whitespace() || c.is_ascii_control());
    (fits && plain).then(|| (whole.clone(), whole.to_lowercase()))
}

/// The service does not know the time zone of the player, so it says how long ago something was.
pub fn ago(l: Lang, milliseconds: i64) -> String {
    let minutes = milliseconds.max(0) / 60_000;
    let (n, one, many) = match minutes {
        0 => return l.t("gerade eben", "just now").into(),
        1..60 => (minutes, l.t("Minute", "minute"), l.t("Minuten", "minutes")),
        60..1440 => (minutes / 60, l.t("Stunde", "hour"), l.t("Stunden", "hours")),
        _ => (minutes / 1440, l.t("Tag", "day"), l.t("Tagen", "days")),
    };
    let unit = if n == 1 { one } else { many };
    if l == Lang::De { format!("vor {n} {unit}") } else { format!("{n} {unit} ago") }
}

/// "in 5 minutes", for a limit.
pub fn soon(l: Lang, seconds: u64) -> String {
    let minutes = seconds.div_ceil(60).max(1);
    let (n, unit) = match minutes {
        1 => return l.t("in einer Minute", "in a minute").into(),
        2..=90 => (minutes, l.t("Minuten", "minutes")),
        _ => (minutes.div_ceil(60), l.t("Stunden", "hours")),
    };
    format!("in {n} {unit}")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn addresses() {
        let good = |t: &str| email(t).map(|(_, key)| key);
        assert_eq!(good(" Jo.Han+x@Example.COM "), Some("jo.han+x@example.com".into()));
        assert_eq!(good("a@bücher.de"), good("a@xn--bcher-kva.de"));
        for bad in [
            "",
            "a",
            "a@",
            "@b.de",
            "a@b",
            "a b@c.de",
            "a@b.de\r\nBcc: x@y.de",
            "a@[127.0.0.1]",
            "a@127.0.0.1",
            "\"a b\"@c.de",
            "a,b@c.de",
            "ä@b.de",
            "a@b@c.de",
        ] {
            assert_eq!(good(bad), None, "{bad}");
        }
        assert_eq!(good(&format!("{}@example.com", "a".repeat(250))), None);
    }

    #[test]
    fn masks() {
        assert_eq!(masked("johanna@example.com"), "j…@example.com");
        assert_eq!(masked("j@example.com"), "j…@example.com");
    }

    #[test]
    fn languages() {
        let of = |query: Option<&str>, header: &'static str| {
            let mut headers = HeaderMap::new();
            headers.insert(ACCEPT_LANGUAGE, header.parse().expect("header"));
            Lang::of(query, &headers)
        };
        assert_eq!(of(None, "de-DE,de;q=0.9,en;q=0.8"), Lang::De);
        assert_eq!(of(None, "en-GB,de;q=0.9"), Lang::En);
        assert_eq!(of(None, "fr"), Lang::En);
        assert_eq!(of(Some("client=web&lang=en"), "de"), Lang::En);
        assert_eq!(of(Some("lang=xx"), "de"), Lang::De);
    }

    #[test]
    fn times() {
        assert_eq!(ago(Lang::De, 59_000), "gerade eben");
        assert_eq!(ago(Lang::De, 60 * 60_000), "vor 1 Stunde");
        assert_eq!(ago(Lang::En, 49 * 3_600_000), "2 days ago");
        assert_eq!(soon(Lang::En, 61), "in 2 minutes");
        assert_eq!(soon(Lang::De, 86_400), "in 24 Stunden");
    }
}
