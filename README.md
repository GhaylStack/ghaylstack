# GhaylStack

GhaylStack is a modular .NET platform with an operator console, a tenant dashboard and an optional Android and iOS client. Modules cover identity, tenants, organizational scope, approvals and delegations, tickets and service levels, billing, catalog, files, chat, notifications, auditing and reports. The web clients support Arabic, English and Portuguese, right-to-left layouts and tenant branding.


For PostgreSQL, first load the reviewed Linux/amd64 image (or enable `DevelopmentTools__BuildPostgres=true` for a local source build). See [setup and migration](deploy/docker/postgres/README.md).

## Local development

Install Git, a .NET 10 SDK that satisfies global.json, Docker with Linux containers, and Node.js with npm. Use a current Node LTS compatible with the engines declared in each client. Run these commands from the repository root.

```sh
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet build src/GhaylStack.slnx -c Release
pwsh src/Host/GhaylStack.Api/bin/Release/net10.0/playwright.ps1 install chromium
dotnet run --project src/Host/GhaylStack.AppHost -c Release --launch-profile https
```

Trust your local ASP.NET development certificate where required. Docker supplies PostgreSQL, Valkey and RustFS. The AppHost runs the migrator and development seeder before starting the API. Use the development account picker to enter the operator console or a demonstration tenant. Admin uses port 5173 and Dashboard uses 5174. Use separate browser profiles to compare tenant branding. Demo accounts belong in isolated development environments.

For Linux PDF support install the pinned browser and its OS dependencies using `pwsh .../playwright.ps1 install --with-deps chromium`. Run as an unprivileged user with Chromium sandbox support. Docker Compose uses the supplied seccomp profile. PDF on AWS Fargate is currently unsupported.

[Arabic guide](README.ar.md) · [Developer setup, CLI and verification](DEVELOPMENT.md) · [Mobile setup](clients/mobile/README.md) · [Known limitations](KNOWN-LIMITATIONS.md) · [License](LICENSE) · [Dependency notices](THIRD-PARTY-NOTICES.md)
