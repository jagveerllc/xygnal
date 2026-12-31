# syntax=docker/dockerfile:1
#
# Xygnal frontend: the Angular SPA served by unprivileged nginx on port 8080.
#
#   docker build -f docker/frontend.Dockerfile -t xygnal-frontend .
#
# Build from the repository root. The SPA has no build-time configuration; it
# reads GET /api/config at startup. Runtime settings (environment variables):
#
#   API_UPSTREAM     Backend base URL (scheme://host:port). When set, nginx
#                    proxies /api/, /mcp and
#                    /.well-known/oauth-protected-resource to it. Leave empty
#                    when an Ingress or HTTPRoute routes those paths to the
#                    backend.
#   CSP_CONNECT_SRC  Extra sources for the Content-Security-Policy, separated
#   CSP_FRAME_SRC    by spaces (for example the OIDC provider's origin in
#   CSP_IMG_SRC      CSP_CONNECT_SRC).
#   CSP_SCRIPT_SRC

# The SPA build output is platform independent, so build it natively.
FROM --platform=$BUILDPLATFORM node:22-alpine@sha256:83d923b3c7447fd998cbada9d918d67f64efc7375a104f4ce681f0e8cd496400 AS build
WORKDIR /src

COPY spa/xygnal/package.json spa/xygnal/package-lock.json spa/xygnal/.npmrc ./
RUN --mount=type=cache,target=/root/.npm \
    npm ci --ignore-scripts --no-audit --no-fund

COPY spa/xygnal/ ./
RUN npm run build -- --configuration=production


FROM nginxinc/nginx-unprivileged:1.31.7-alpine@sha256:b5047b9b76845eac124358373c6852377c52e4b05834a47647e955dd91cb8f1e AS runtime
# The base image can be weeks old: Alpine's fixes since then are installed here.
USER root
RUN apk upgrade --no-cache
USER 101

# The stock server block is replaced by templates/default.conf.template, which
# the image entrypoint renders into /etc/nginx/conf.d/ at startup.
RUN rm -f /etc/nginx/conf.d/default.conf

ARG VERSION=0.0.0-dev
ARG REVISION=""
LABEL org.opencontainers.image.title="xygnal-frontend" \
      org.opencontainers.image.description="Xygnal web app (Angular SPA served by nginx)" \
      org.opencontainers.image.source="https://github.com/jagveerllc/xygnal" \
      org.opencontainers.image.url="https://github.com/jagveerllc/xygnal" \
      org.opencontainers.image.documentation="https://github.com/jagveerllc/xygnal/tree/main/docs" \
      org.opencontainers.image.licenses="AGPL-3.0-only" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.revision="${REVISION}"

COPY --link --chmod=0755 docker/nginx/templates/ /etc/nginx/templates/
COPY --link --chmod=0755 docker/nginx/snippets/ /etc/nginx/snippets/
COPY --link --chmod=0755 docker/nginx/entrypoint/ /docker-entrypoint.d/
COPY --link --chmod=0755 --from=build /src/dist/xygnal/browser/ /usr/share/nginx/html/
# The licenses of the web app's npm dependencies (NOTICE), which Angular writes next to browser/.
COPY --link --from=build /src/dist/xygnal/3rdpartylicenses.txt /usr/share/nginx/html/

# Defaults keep envsubst from leaving literal ${...} in the config when a
# variable is unset. The filter limits substitution to these variables, so
# nginx's own $variables are never touched. NGINX_LOCAL_RESOLVERS is exported
# by the entrypoint from /etc/resolv.conf for the proxies' resolver.
ENV API_UPSTREAM="" \
    CSP_CONNECT_SRC="" \
    CSP_FRAME_SRC="" \
    CSP_IMG_SRC="" \
    CSP_SCRIPT_SRC="" \
    NGINX_ENTRYPOINT_LOCAL_RESOLVERS="1" \
    NGINX_ENVSUBST_FILTER="^(API_UPSTREAM|CSP_[A-Z_]+|NGINX_LOCAL_RESOLVERS)$"

# The base image already runs as the unprivileged nginx user (uid 101).
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
  CMD ["wget", "-Y", "off", "-q", "-O", "/dev/null", "http://127.0.0.1:8080/health"]
