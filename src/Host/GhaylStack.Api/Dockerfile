# syntax=docker/dockerfile:1.7

# ── Build stage ─────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy the entire src/ tree so dotnet restore + publish have everything
# they need (Directory.Build.props / Directory.Packages.props / global.json
# centralize versions, so we can't easily prune to just one project).
# Note: src/Tests/ is excluded via .dockerignore — restore targets the API
# project directly (not the solution) to avoid referencing missing test projects.
COPY src/ ./src/

RUN dotnet restore src/Host/GhaylStack.Api/GhaylStack.Api.csproj
RUN dotnet publish src/Host/GhaylStack.Api/GhaylStack.Api.csproj \
    -c Release \
    --no-restore \
    -p:PlaywrightPlatform=linux \
    -o /publish

# ── Runtime stage ──────────────────────────────────────────────────
# Chromium prints reports and invoices under the non-root API identity.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS runtime
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright
WORKDIR /app
COPY --from=build /publish .
RUN set -eu; case "$(dpkg --print-architecture)" in amd64) nodearch=linux-x64;; arm64) nodearch=linux-arm64;; *) exit 1;; esac; \
    ".playwright/node/$nodearch/node" .playwright/package/cli.js install --with-deps chromium; \
    chmod -R a+rX "$PLAYWRIGHT_BROWSERS_PATH"; \
    rm -rf /var/lib/apt/lists/*

USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "GhaylStack.Api.dll"]
