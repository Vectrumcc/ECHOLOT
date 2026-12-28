# Accounts and saves of ECHOLOT. Build it from the main folder of the repository:
#   docker build -f server/login/Dockerfile -t echolot-login .
FROM rust:1.100.1-alpine3.25 AS build
WORKDIR /src/server/login
COPY server/login/Cargo.toml server/login/Cargo.lock ./
# First only what others wrote: this layer stays as long as Cargo.lock does, and an update then builds only the service itself.
RUN mkdir src && echo 'fn main() {}' > src/main.rs && cargo build --release --locked
COPY apps/web/public/assets/fonts/ /src/apps/web/public/assets/fonts/
COPY server/login/ ./
# The empty program from above is newer than the real one.
RUN touch src/main.rs && cargo build --release --locked && cp target/release/echolot-login /echolot-login

# Nothing but the program: no shell, no tools, no certificates to keep up to date.
FROM scratch
COPY --from=build /echolot-login /echolot-login
COPY --from=build /src/apps/web/public/assets/fonts/LICENSE-*.txt /licenses/
# Only a port inside the container: outside, compose.yaml binds it to 127.0.0.1.
ENV LISTEN=0.0.0.0 PORT=8080
EXPOSE 8080
USER 10001:10001
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s CMD ["/echolot-login", "--health"]
ENTRYPOINT ["/echolot-login"]
