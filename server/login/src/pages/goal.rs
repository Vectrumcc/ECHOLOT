//! Where the browser goes back to once somebody is signed in. It travels along in the address of every page and is checked each time.

use std::collections::HashMap;

use url::{Url, form_urlencoded};

use crate::settings::Settings;

#[derive(Clone, Debug, PartialEq)]
pub struct Goal {
    pub client: &'static str,
    pub redirect_uri: String,
    pub state: String,
    pub challenge: String,
}

impl Goal {
    /// Ok(None) = nobody is waiting for us, for example on the account page. Err = something is wrong, and then the page leads nowhere.
    pub fn read(query: &HashMap<String, String>, settings: &Settings) -> Result<Option<Self>, ()> {
        let Some(client) = query.get("client") else { return Ok(None) };
        let client = ["godot", "web"].into_iter().find(|c| c == client).ok_or(())?;
        let get = |name: &str| query.get(name).cloned().unwrap_or_default();
        let url_safe = |t: &str| t.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_');
        let goal = Self { client, redirect_uri: get("redirect_uri"), state: get("state"), challenge: get("code_challenge") };
        let good = allowed(client, &goal.redirect_uri, &settings.web_url)
            && (16..=200).contains(&goal.state.len())
            && url_safe(&goal.state)
            && goal.challenge.len() == 43
            && url_safe(&goal.challenge)
            && get("code_challenge_method") == "S256";
        if good { Ok(Some(goal)) } else { Err(()) }
    }

    pub fn query(&self) -> String {
        form_urlencoded::Serializer::new(String::new())
            .append_pair("client", self.client)
            .append_pair("redirect_uri", &self.redirect_uri)
            .append_pair("state", &self.state)
            .append_pair("code_challenge", &self.challenge)
            .append_pair("code_challenge_method", "S256")
            .finish()
    }

    /// Back to the game, with the code or with the news that there is none.
    pub fn back(&self, name: &str, value: &str) -> String {
        let answer =
            form_urlencoded::Serializer::new(String::new()).append_pair(name, value).append_pair("state", &self.state).finish();
        format!("{}?{answer}", self.redirect_uri)
    }
}

fn allowed(client: &str, text: &str, web_url: &str) -> bool {
    let Ok(url) = Url::parse(text) else { return false };
    // Exactly as a parser writes it: no name and password in front, no second spelling of the address, nothing behind the path.
    if url.as_str() != text {
        return false;
    }
    let path = if client == "web" { "/auth/callback" } else { "/callback" };
    if client == "web" && text == format!("{web_url}{path}") {
        return true;
    }
    url.port().is_some_and(|port| port >= 1024 && text == format!("http://127.0.0.1:{port}{path}"))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ways_back() {
        let web = "https://game.example.com";
        for (client, url) in [
            ("godot", "http://127.0.0.1:1024/callback"),
            ("godot", "http://127.0.0.1:65535/callback"),
            ("web", "https://game.example.com/auth/callback"),
            ("web", "http://127.0.0.1:4280/auth/callback"),
        ] {
            assert!(allowed(client, url, web), "{client} {url}");
        }
        for (client, url) in [
            ("godot", ""),
            ("godot", "http://127.0.0.1/callback"),
            ("godot", "http://127.0.0.1:80/callback"),
            ("godot", "http://127.0.0.1:1023/callback"),
            ("godot", "http://127.0.0.1:65536/callback"),
            ("godot", "http://127.0.0.1:05000/callback"),
            ("godot", "https://127.0.0.1:5000/callback"),
            ("godot", "http://localhost:5000/callback"),
            ("godot", "http://127.1:5000/callback"),
            ("godot", "http://2130706433:5000/callback"),
            ("godot", "http://127.0.0.1.evil.example:5000/callback"),
            ("godot", "http://127.0.0.1:5000@evil.example/callback"),
            ("godot", "http://x@127.0.0.1:5000/callback"),
            ("godot", "http://127.0.0.1:5000/callback?x=1"),
            ("godot", "http://127.0.0.1:5000/callback#x"),
            ("godot", "http://127.0.0.1:5000/callback/"),
            ("godot", "http://127.0.0.1:5000/x/../callback"),
            ("godot", "http://127.0.0.1:5000\\callback"),
            ("godot", " http://127.0.0.1:5000/callback"),
            ("godot", "HTTP://127.0.0.1:5000/callback"),
            ("godot", "http://127.0.0.1:5000/auth/callback"),
            ("godot", "https://game.example.com/auth/callback"),
            ("godot", "javascript:alert(1)"),
            ("web", "http://127.0.0.1:5000/callback"),
            ("web", "https://game.example.com/callback"),
            ("web", "https://game.example.com:8443/auth/callback"),
            ("web", "http://game.example.com/auth/callback"),
            ("web", "https://game.example.com.evil.example/auth/callback"),
            ("web", "https://game.example.com@evil.example/auth/callback"),
            ("web", "https://evil.example/auth/callback"),
            ("web", "//game.example.com/auth/callback"),
        ] {
            assert!(!allowed(client, url, web), "{client} {url}");
        }
    }
}
