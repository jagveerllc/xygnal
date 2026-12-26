# syntax=docker/dockerfile:1
#
# Xygnal backend: ASP.NET Core API and background worker in one image.
#
#   docker build -f docker/backend.Dockerfile -t xygnal-backend .
#
# Build from the repository root. The process role is chosen at runtime with
# App__Role=api (default), worker or all.
# All roles listen on 8080 for health checks.


# Use the same locked portable framework-dependent build for every runtime image.
# The target runtime selects the appropriate native assets.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /src

# Restore in its own layer, so it is reused until a project file changes.
# The wildcards make solution-level files optional.
COPY backend/*.slnx backend/*.props backend/*.targets backend/global.jso[n] ./
COPY backend/NuGet.Config ./
COPY backend/vendor/ vendor/
COPY backend/Xygnal.Domain/*.csproj backend/Xygnal.Domain/packages.lock.json Xygnal.Domain/
COPY backend/Xygnal.Application/*.csproj backend/Xygnal.Application/packages.lock.json Xygnal.Application/
COPY backend/Xygnal.Infrastructure/*.csproj backend/Xygnal.Infrastructure/packages.lock.json Xygnal.Infrastructure/
COPY backend/Xygnal.Api/*.csproj backend/Xygnal.Api/packages.lock.json Xygnal.Api/
RUN dotnet restore Xygnal.Api/Xygnal.Api.csproj --locked-mode

COPY backend/ ./
COPY catalog/ /catalog/
# The Docker SDK stage flattens backend/ into /src, so the project's embedded
# ../../catalog resources resolve to /catalog in this layout.
# Declared here, not earlier: every RUN after an ARG depends on its value, so
# a new version would otherwise invalidate the cached restore.
ARG VERSION=0.0.0-dev
RUN dotnet publish Xygnal.Api/Xygnal.Api.csproj \
      --configuration Release \
      --self-contained false \
      --no-restore \
      --output /app \
      -p:UseAppHost=false \
      -p:Version="$VERSION" \
      -p:InformationalVersion="$VERSION" \
      -p:IncludeSourceRevisionInInformationalVersion=false


# The portable SkiaSharp package also carries Windows symbols and other
# operating systems. Keep only the target glibc library in the runtime layer.
ARG TARGETARCH
RUN set -eu; \
    case "$TARGETARCH" in amd64) rid=linux-x64 ;; arm64) rid=linux-arm64 ;; *) exit 1 ;; esac; \
    test -s /app/runtimes/$rid/native/libSkiaSharp.so; \
    find /app/runtimes -type f -name 'libSkiaSharp.*' ! -path "/app/runtimes/$rid/native/*" -delete

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:48d998547a4ababd526e52f9d11420393ca8671648025978813ec7f46feae8b4 AS runtime

ARG VERSION=0.0.0-dev
ARG REVISION=""
LABEL org.opencontainers.image.title="xygnal-backend" \
      org.opencontainers.image.description="Xygnal API and background worker" \
      org.opencontainers.image.source="https://github.com/jagveerllc/xygnal" \
      org.opencontainers.image.url="https://github.com/jagveerllc/xygnal" \
      org.opencontainers.image.documentation="https://github.com/jagveerllc/xygnal/tree/main/docs" \
      org.opencontainers.image.licenses="AGPL-3.0-only" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.revision="${REVISION}"

WORKDIR /app
COPY --from=build --link /app ./

# ASPNETCORE_HTTP_PORTS=8080 comes from the base image. Optional settings are
# read from /app/config/appsettings.extra.json (the Helm chart mounts it).
ENV App__Role=api

# Non-root user provided by the base image (uid 1654).
RUN chmod -R a+rX /app
USER $APP_UID
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --start-interval=2s --retries=3 \
  CMD ["dotnet", "Xygnal.Api.dll", "--healthcheck"]

ENTRYPOINT ["dotnet", "Xygnal.Api.dll"]
