# Run GhaylStack locally

[العربية](quickstart.ar.md) · [Project overview](../README.md)

## 1. Prepare the tools

Install Git, PowerShell 7, Docker with Linux/amd64 containers and a .NET 10 SDK compatible with [global.json](../global.json). Use npm with a compatible Node LTS. The web client accepts Node 20.19 within the 20.x line or 22.13 and above. Run build commands from the repository root. Trust the local HTTPS development certificate where supported with `dotnet dev-certs https --trust`.

## 2. Choose the PostgreSQL image

**Reviewed preview:** obtain `postgres-verified-18.7-linux-amd64.tar` from the distributor of the accepted build. From the archive directory, compare its SHA-256 and load it. On Windows use `Get-FileHash -Algorithm SHA256` and compare the result with the value below before running Docker.

```
echo "146f38ea3c6ea62b4ba4c90a17a194ca2cf3293c3d57af5a3736676213356f35  postgres-verified-18.7-linux-amd64.tar" | sha256sum -c -
docker load --input postgres-verified-18.7-linux-amd64.tar
docker run --rm --pull never --entrypoint postgres local/postgres-verified@sha256:98dfcbe1fee2f797d93d7bdd67ed576f7fdaa26aca06aa1f926f9a5c59388e52 --version
```

**Source-only development:** enable a local PostgreSQL build before starting AppHost. In PowerShell use `$env:DevelopmentTools__BuildPostgres = 'true'`, or in Bash use `export DevelopmentTools__BuildPostgres=true`. The resulting digest can differ from the reviewed archive. Start with a new data volume. Follow the [migration guide](../deploy/docker/postgres/README.md) for an existing installation.

## 3. Build and start

```
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet build src/GhaylStack.slnx -c Release
pwsh src/Host/GhaylStack.Api/bin/Release/net10.0/playwright.ps1 install chromium
dotnet run --project src/Host/GhaylStack.AppHost -c Release --launch-profile https
```

For Linux PDF rendering, add `--with-deps` before `chromium` in the installer command to include system dependencies. Run as an unprivileged user with Chromium sandbox support. AppHost orchestrates PostgreSQL, Valkey and RustFS.

## 4. Check the first session

Wait for migration and development seeding to finish and the API to start. Open **Admin** on port `5173` or **Dashboard** on `5174` using the service endpoints displayed by AppHost. Use the development account picker. To compare tenant branding, open one demo tenant per browser profile. If the database fails to start, check the local image or the source-build option. If the UI loads but sign-in fails, first check that the migrator finished and the API is ready.

## 5. Stop the session

Press `Ctrl+C` in the terminal running AppHost. Retain your PostgreSQL volume to resume the same demo. pgAdmin and RedisInsight are local Development opt-ins. See [known limitations](../KNOWN-LIMITATIONS.md) for Fargate PDF rendering, iOS acceptance and closed-app mobile push.
