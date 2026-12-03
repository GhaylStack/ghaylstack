<p align="center"><img width="100%" src="branding/showcase/platform.svg" alt="GhaylStack on the web and Android"></p>

<h1 align="center">Build multi-tenant apps with .NET 10</h1>

<p align="center">Give each organization its own workspace, route approvals across departments, and track service deadlines in one application.</p>

<p align="center"><a href="#run-locally"><strong>Quick start</strong></a> · <a href="#product">Product tour</a> · <a href="branding/showcase/modules.md">Module guide</a> · <a href="#technology">Tech stack</a> · <a href="#local-architecture">Architecture</a> · <a href="DEVELOPMENT.md">Developer guide</a></p>

**Developer preview** · Review the [known limitations](KNOWN-LIMITATIONS.md), [MIT license](LICENSE) and [third-party notices](THIRD-PARTY-NOTICES.md) before redistribution.

## Product

### Route a request across departments

Imagine a new employee in Muscat needs a workspace. Their manager is away, so a delegate approves the request. The service desk opens a ticket with an 11 AM deadline. When the team misses the deadline, the ticket escalates.

![Example request from submission at 08:45 to resolution at 11:30](branding/showcase/request.svg)

Your team defines the handoff from approval to ticket creation. The times above illustrate one service policy.

| What your team decides | What GhaylStack provides |
| --- | --- |
| Which departments can a supervisor manage? | [Roles scoped to organizational units](branding/showcase/modules.md#scope) |
| Who can approve during an absence? | [Approval routing and time-limited delegation](branding/showcase/modules.md#approve) |
| When should someone follow up? | [Ticket deadlines and escalation](branding/showcase/modules.md#service) |
| Where did the team miss its targets? | [Service reports and exports](branding/showcase/modules.md#reports) |

### Give each tenant its own workspace

Operators manage tenants and platform access in **Admin**. Teams work in **Dashboard**, where each tenant can set its logo and colors. Both web apps support English, Portuguese and Arabic, including right-to-left layouts.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="branding/showcase/brand-dark.webp">
  <img width="100%" src="branding/showcase/brand-light.webp" alt="Tenant branding settings with separate light and dark palettes">
</picture>

[Light theme](branding/showcase/brand-light.webp) · [Dark theme](branding/showcase/brand-dark.webp) · [Personal appearance settings](branding/showcase/dash-en.webp)

### Check tickets on Android

The optional mobile app brings tickets, files, conversations and notifications into the tenant workspace. This recording shows how to open the ticket list and return home.

<p align="center"><picture><source media="(prefers-reduced-motion: reduce)" srcset="branding/showcase/android-poster.webp"><img width="252" src="branding/showcase/android.gif" alt="Android recording showing navigation from Home to Tickets and back"></picture></p>

## Technology

| Layer | Languages and tools | Explore |
| --- | --- | --- |
| API and business rules | **C#** · .NET 10 · ASP.NET Core | [Domain modules](src/Modules) |
| Web applications | **TypeScript** · React · CSS | [Admin](clients/admin) · [Dashboard](clients/dashboard) |
| Mobile application | **TypeScript** · React Native · Expo | [Mobile client](clients/mobile) |
| Local development | **C#** · Aspire | [AppHost](src/Host/GhaylStack.AppHost) |
| Infrastructure | **HCL** · Terraform · PowerShell | [Deployment](deploy/terraform) |

PostgreSQL stores application data, Valkey provides caching, and RustFS stores files.

## Run locally

1. Install Git, a [.NET 10 SDK compatible with global.json](global.json), PowerShell 7, Docker with Linux containers, and a supported Node.js LTS with npm matching both client manifests (Node 22.13 or newer). Trust the local HTTPS development certificate where required.
2. **Prepare PostgreSQL first.** Follow the [database guide](deploy/docker/postgres/README.md) to verify and load the Linux/amd64 archive, or set `DevelopmentTools__BuildPostgres=true` in the AppHost environment for a local build. Existing installations need the migration instructions in that guide.
3. Start Docker and run the following from the repository root.

```sh
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet build src/GhaylStack.slnx -c Release
pwsh src/Host/GhaylStack.Api/bin/Release/net10.0/playwright.ps1 install chromium
dotnet run --project src/Host/GhaylStack.AppHost -c Release --launch-profile https
```

Wait for migration and development seeding to finish. Open the endpoints shown by Aspire. Admin defaults to port **5173** and Dashboard to **5174**. Use the demo account picker only in an isolated development environment.

**First walkthrough.** Open a demo tenant in Dashboard, switch to Arabic and inspect the navigation direction. Open another demo tenant in a separate browser profile and compare branding. Return to Admin to see the operator view.

## Local architecture

![Web and mobile clients, API, database, cache and file storage](branding/showcase/architecture.svg)

Aspire coordinates local startup. DbMigrator owns schema changes and seeding. The API checks tenant membership and permissions separately. Keep module dependencies behind contracts.

## Next steps

- [Generate a project or run the test suites](DEVELOPMENT.md). Include mobile with `--mobile`.
- [Configure an emulator and optional push delivery](clients/mobile/README.md). Validate iOS separately on Apple tooling.
- **PDF on Linux** requires sandboxed Chromium under an unprivileged account. Use the installer above with `install --with-deps chromium` in place of `install chromium`. Compose supplies a seccomp profile. PDF generation on AWS Fargate is currently unsupported.
- [Contribute a change](CONTRIBUTING.md) or [report a security concern privately](SECURITY.md).

