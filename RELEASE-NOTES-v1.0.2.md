# GhaylStack v1.0.2 — Windows start and HTTPS deployment

**Stable scope:** ASP.NET Core 11 API, Admin, Dashboard and .NET template. Mobile remains **experimental** and is not declared physically tested on iOS or Android.

## Highlights
- Start from a Windows source checkout or generated Aspire project with `run-local.cmd` or `.\run-local.ps1`. Detect .NET 11, Node/npm, Docker Desktop path and a running Docker Linux engine; install locked npm dependencies when missing or out-of-date.
- Opt into local Vite HTTPS for both web workspaces using an encrypted developer certificate (`-WebHttps -TrustDevCertificate`). Normal development keeps HTTP Vite, HTTPS Aspire/API.
- Deploy on real domains using `deploy/docker/docker-compose.https.yml` and `Caddyfile`: HTTPS for API, Admin, Dashboard and RustFS S3, automatic public certificates and HTTP redirects.
- Harden Docker Compose defaults by restricting application and object-store host ports to loopback and trusting only the specified Caddy proxy address for ASP.NET forwarded headers.
- Publish bilingual Windows and production TLS guides in the generated starter template. Keep the existing MIT notices, Arabic/English support, dark/light themes and approved identity.

## Compatibility and constraints
- **.NET 11** SDK, **Docker Desktop with Linux containers** for development, Node.js 22.13+ LTS recommended.
- Existing applications **are not automatically upgraded** by installing the new template. Compare and merge changes as needed.
- The Vite HTTPS development option may cause mixed-content blocking of browser uploads to local HTTP RustFS presigned URLs. Complete HTTPS file workflows use the Caddy proxy.
- Real DNS A/AAAA records, open 80/443, strong secrets, trusted origin configuration and certificate validation are required for production.
- Do not deploy development seed accounts/passwords or `dotnet dev-certs` certificates to production.
- The mobile client remains experimental; device-level acceptance is out of scope for this release.

## Install
```sh
dotnet tool install --global GhaylStack.CLI --version 1.0.2
g new MyCompany
```

Or install the template directly:
```sh
dotnet new install GhaylStack.NET.StarterKit@1.0.2
dotnet new ghaylstack -n MyCompany -o MyCompany
```

On Windows, open the generated folder and run `run-local.cmd` or `run-local.ps1`.

The `GhaylStack.CLI` and `GhaylStack.NET.StarterKit` NuGet commands require those versions to be published to nuget.org. If NuGet availability is not yet confirmed, install the `.nupkg` assets attached to this GitHub release from a local folder instead, using `dotnet tool install --global GhaylStack.CLI --add-source . --version 1.0.2` and `dotnet new install ./GhaylStack.NET.StarterKit.1.0.2.nupkg`.

**Release acceptance:** The automated publish workflow requires the actual CodeQL `analyze` job and the backend, frontend, template and Windows checks to succeed on the exact release commit. It does not depend on a PR-only GitHub Advanced Security status name.

**Evidence:** [GitHub Actions](https://github.com/GhaylStack/ghaylstack/actions), [changes](https://github.com/GhaylStack/ghaylstack/pull/7), [Windows guide](https://github.com/GhaylStack/ghaylstack/blob/main/docs/WINDOWS-LOCAL.md), [HTTPS guide](https://github.com/GhaylStack/ghaylstack/blob/main/docs/DEPLOY-HTTPS.md).

## غَيْل 1.0.2

يضيف الإصدار تشغيل Windows بأمر واحد، وفحص Docker تلقائيًا، وخيار HTTPS للواجهتين محليًا، وملفات Caddy لنشر غَيْل على نطاقات حقيقية مع شهادات TLS تُجدَّد تلقائيًا. يبقى تطبيق الهاتف تجريبيًا. يُنصح بمراجعة [دليل التشغيل](https://github.com/GhaylStack/ghaylstack/blob/main/docs/WINDOWS-LOCAL.md) و[دليل النشر الآمن](https://github.com/GhaylStack/ghaylstack/blob/main/docs/DEPLOY-HTTPS.md) قبل استخدام الإصدار.
