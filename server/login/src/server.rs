//! Lines and answers: how many, how long, and what every answer carries.

use std::any::Any;
use std::net::{IpAddr, SocketAddr};
use std::sync::Arc;
use std::time::Duration;

use axum::extract::{Request, State};
use axum::http::header::{
    CACHE_CONTROL, CONTENT_SECURITY_POLICY, CONTENT_TYPE, HeaderName, HeaderValue, REFERRER_POLICY, RETRY_AFTER,
    STRICT_TRANSPORT_SECURITY, X_CONTENT_TYPE_OPTIONS, X_FRAME_OPTIONS,
};
use axum::http::{HeaderMap, StatusCode};
use axum::middleware::{Next, from_fn_with_state};
use axum::response::{IntoResponse, Response};
use axum::routing::get;
use axum::{Extension, Router};
use hyper_util::rt::{TokioIo, TokioTimer};
use hyper_util::server::graceful::GracefulShutdown;
use hyper_util::service::TowerToHyperService;
use tokio::net::TcpListener;
use tokio::signal::unix::{SignalKind, signal};
use tokio::sync::Semaphore;
use tower_http::catch_panic::CatchPanicLayer;
use tower_http::timeout::TimeoutLayer;

use crate::line::{Computers, Line};
use crate::{App, api, log, pages};

const MOST_LINES: usize = 1000;
/// From one computer. The proxy brings all players and is only held to the sum.
const MOST_FROM_ONE: usize = 100;

pub async fn serve(listener: TcpListener, app: App) {
    let router = routes(app.clone());
    let computers = Computers::default();
    let lines = Arc::new(Semaphore::new(MOST_LINES));
    let graceful = GracefulShutdown::new();
    let mut http = hyper::server::conn::http1::Builder::new();
    // Whoever only opens lines and says nothing loses them again. The time also counts between two requests on one line.
    http.timer(TokioTimer::new()).header_read_timeout(Duration::from_secs(20)).max_buf_size(32 * 1024);
    let mut end = signal(SignalKind::terminate()).expect("signals");
    loop {
        // Without a free place nobody is accepted; the operating system lets them wait.
        let next = async {
            let place = lines.clone().acquire_owned().await.expect("never closed");
            (place, listener.accept().await)
        };
        let (place, accepted) = tokio::select! {
            a = next => a,
            _ = end.recv() => break,
            _ = tokio::signal::ctrl_c() => break,
        };
        let Ok((line, peer)) = accepted else {
            // Mostly too many open files: a moment later there is room again.
            tokio::time::sleep(Duration::from_millis(100)).await;
            continue;
        };
        let from = peer.ip().to_canonical();
        let most = if trusted(&app, from) { MOST_LINES } else { MOST_FROM_ONE };
        // Too many: the line is closed without a word.
        let Some(own) = computers.enter(from, most) else { continue };
        let service = TowerToHyperService::new(router.clone().layer(Extension(Peer(peer))));
        let work = graceful.watch(http.serve_connection(TokioIo::new(Line::new(line)), service));
        tokio::spawn(async move {
            work.await.ok();
            drop((place, own));
        });
    }
    drop(listener);
    tokio::time::timeout(Duration::from_secs(8), graceful.shutdown()).await.ok();
}

fn routes(app: App) -> Router {
    Router::new()
        .route("/healthz", get(health))
        .merge(pages::routes())
        .nest("/api", api::routes())
        .fallback(|| async { StatusCode::NOT_FOUND })
        .layer(CatchPanicLayer::custom(broken))
        .layer(TimeoutLayer::with_status_code(StatusCode::SERVICE_UNAVAILABLE, Duration::from_secs(30)))
        .layer(from_fn_with_state(app.clone(), finish))
        .with_state(app)
}

async fn health(State(app): State<App>) -> Response {
    if app.db.alive().await { "ok".into_response() } else { (StatusCode::SERVICE_UNAVAILABLE, "no database").into_response() }
}

/// A fault ends this one request. What it was about stays out of the log.
fn broken(_: Box<dyn Any + Send>) -> Response {
    log("A request failed because of a fault in the service.");
    StatusCode::SERVICE_UNAVAILABLE.into_response()
}

/// The headers of every answer, and words for the errors that so far are only a number.
async fn finish(State(app): State<App>, request: Request, next: Next) -> Response {
    let api = request.uri().path().starts_with("/api/");
    let lang = pages::texts::Lang::of(request.uri().query(), request.headers());
    let mut answer = next.run(request).await;
    let status = answer.status();
    let kind = answer.headers().get(CONTENT_TYPE).map_or("", |v| v.to_str().unwrap_or_default());
    if (status.is_client_error() || status.is_server_error()) && (kind.is_empty() || api && kind != "application/json") {
        let wait = answer.headers_mut().remove(RETRY_AFTER);
        answer = if api { api::error(status) } else { pages::error(status, lang) };
        if let Some(wait) = wait {
            answer.headers_mut().insert(RETRY_AFTER, wait);
        }
    }
    let headers = answer.headers_mut();
    let mut set = |name: HeaderName, value: &'static str| {
        headers.entry(name).or_insert(HeaderValue::from_static(value));
    };
    set(CACHE_CONTROL, "no-store");
    // No scripts at all. form-action also counts for where a form is led on to, so the way back to the game is a page of its own.
    set(
        CONTENT_SECURITY_POLICY,
        "default-src 'none'; style-src 'self'; font-src 'self'; img-src data:; form-action 'self'; base-uri 'none'; frame-ancestors 'none'",
    );
    set(REFERRER_POLICY, "no-referrer");
    set(X_CONTENT_TYPE_OPTIONS, "nosniff");
    set(X_FRAME_OPTIONS, "DENY");
    if app.settings.https() {
        set(STRICT_TRANSPORT_SECURITY, "max-age=31536000");
    }
    answer
}

/// The other end of the line: the player, or the proxy.
#[derive(Clone, Copy)]
pub struct Peer(pub SocketAddr);

fn trusted(app: &App, ip: IpAddr) -> bool {
    app.settings.proxies.iter().any(|net| net.contains(&ip))
}

/// Address of the player. Behind a proxy we know, it is the last one the proxies did not write for themselves. From everybody else the
/// header is ignored, otherwise anybody could write a new address into it for every try.
pub fn sender(app: &App, peer: Peer, headers: &HeaderMap) -> IpAddr {
    let mut from = peer.0.ip().to_canonical();
    if !trusted(app, from) {
        return from;
    }
    let chain: Vec<&str> = headers.get_all("x-forwarded-for").iter().filter_map(|v| v.to_str().ok()).collect();
    for part in chain.join(",").rsplit(',') {
        let Ok(ip) = part.trim().parse::<IpAddr>() else { break };
        from = ip.to_canonical();
        if !trusted(app, from) {
            break;
        }
    }
    from
}
