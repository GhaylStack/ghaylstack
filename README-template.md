# GhaylStack

GhaylStack is a modular .NET platform with an operator console, a tenant dashboard and an optional experimental Android and iOS client. Modules cover identity, tenants, organizational scope, approvals and delegations, tickets and service levels, billing, catalog, files, chat, notifications, auditing and reports. The web clients support Arabic and English, right-to-left layouts and tenant branding.

<!--#if (agents) -->
## AI-assisted development / التطوير بمساعدة الوكلاء

This generated project includes the **AGENTS.md** guide and **.agents/** rules, skills and workflows. They help coding tools follow the project's source-owned architecture, tenant isolation, authorization and Arabic/English conventions. They do not run AI agents automatically and require no paid service.

ابدأ من AGENTS.md ثم اختر الملف المناسب في .agents/rules/ و .agents/skills/. لا تُعد هذه الإرشادات بديلاً عن الاختبارات والمراجعة.

To omit these guidance files when generating a project directly from the template, use the option: --agents false.

<!--#endif -->

## Local development

### Separate local projects, separate browser sessions

The generated app names its browser-storage keys after the project (for example, `FMS.admin.*` and `FMS.dashboard.*`). Switching between two generated projects on the same `localhost` ports must **not** reuse the other project's authentication tokens, preferences, or impersonation state. Credentials from older, non-project-scoped builds are intentionally **not** imported; sign in again after upgrading a generated client. Existing project files and database records are unaffected.


Run `g run` on Windows from the generated project root if your installed CLI lists the command in `g --help`.

On Windows, use the included `run-local.cmd` or `.\\run-local.ps1` from the project root to check .NET 11/Node/npm/Docker Desktop, install dependencies when needed and start Aspire. Use `-TrustDevCertificate` to explicitly trust the development cert, `-CheckOnly` for a preflight check, or `-WebHttps` for optional Vite HTTPS. See [Windows quick start](docs/WINDOWS-LOCAL.md) and [Caddy production HTTPS](docs/DEPLOY-HTTPS.md). Do not use dev credentials/certificates in production.


Docker builds the [included PostgreSQL recipe](deploy/docker/postgres/README.md). The following commands assume the default options. Omit client commands when frontend is disabled. Without Aspire, provide your own services and run DbMigrator before the API.

Install Git, a .NET 11 SDK that satisfies global.json, Docker with Linux containers, and Node.js with npm. Use a current Node LTS compatible with the engines declared in each client. Run these commands from the repository root.

```sh
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet build src/GhaylStack.slnx -c Release
npm exec --prefix clients/admin -- playwright install chromium
dotnet run --project src/Host/GhaylStack.AppHost --launch-profile https
```

Trust your local ASP.NET development certificate where required. Docker supplies PostgreSQL, Valkey and RustFS. The AppHost runs the migrator and development seeder before starting the API. Use the development account picker to enter the operator console or a demonstration tenant. Admin uses port 5173 and Dashboard uses 5174. Use separate browser profiles to compare tenant branding. Demo accounts belong in isolated development environments.

For Linux PDF support install the pinned browser and its OS dependencies using `pwsh .../playwright.ps1 install --with-deps chromium`. Run as an unprivileged user with Chromium sandbox support. Docker Compose uses the supplied seccomp profile. For restricted hosts, try the [private PDF worker](docs/PDF-DEPLOYMENT.md). Local rendering on Fargate remains unsupported. The external worker has not been validated on AWS.

[Project guides](docs/README.md) · [English and Arabic quick starts](START-HERE.md) · [Licenses and attribution](THIRD-PARTY-NOTICES.md)
