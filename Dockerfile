# The browser version with its relay for playing together. The relay of the Godot version has its own: server/relay/Dockerfile
FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
COPY apps/web/package.json apps/web/
RUN npm ci
COPY apps/web apps/web
RUN npm run build

FROM node:24-alpine
WORKDIR /app
COPY --from=build /app/apps/web/dist ./dist
COPY apps/web/start.mjs ./
ENV LISTEN=0.0.0.0 PORT=4280
EXPOSE 4280
USER node
HEALTHCHECK CMD wget -q -O /dev/null http://127.0.0.1:$PORT/healthz || exit 1
CMD ["node", "start.mjs", "--no-open"]
