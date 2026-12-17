# ---------- Stage 1: build the dashboard ----------
FROM node:25-slim AS build
WORKDIR /web

# Dependencies first: these two files decide what npm installs
COPY web/package.json web/package-lock.json ./
RUN npm ci

# Then the source, compiled into plain static files in /web/dist
COPY web/ ./
RUN npm run build

# ---------- Stage 2: serve the files ----------
FROM nginxinc/nginx-unprivileged:mainline-alpine
USER root
RUN apk upgrade --no-cache
USER 101
COPY web/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /web/dist /usr/share/nginx/html
EXPOSE 8080
