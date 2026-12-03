<p align="center"><img width="100%" src="branding/showcase/cover.svg" alt="GhaylStack · Multi-tenant applications with .NET 10 · Built in Oman"></p>

<p align="center"><strong>Build enterprise apps with a workspace for every organization.</strong><br>
Manage access by department, route approvals and track service deadlines across web and mobile.</p>

<p align="center">
  <a href="#run-locally"><img height="40" src="branding/showcase/start.svg" alt="Quick start"></a>
  <a href="DEVELOPMENT.md"><img height="40" src="branding/showcase/guide.svg" alt="Developer guide"></a>
  <a href="#technology"><img height="40" src="branding/showcase/stack.svg" alt="Tech stack"></a>
</p>

<p align="center"><a href="#product">Product tour</a> &nbsp; · &nbsp; <a href="#local-architecture">Architecture</a> &nbsp; · &nbsp; <a href="branding/showcase/modules.md">Modules</a> &nbsp; · &nbsp; <a href="KNOWN-LIMITATIONS.md">Preview limitations</a></p>

## Product

Use **Admin** to manage tenants and platform access. Give each team a **Dashboard** with its own logo, colors and permissions. Both web apps support English, Portuguese and Arabic with right-to-left layouts.

<table>
<tr><td width="73%" valign="top"><strong>Dashboard</strong> · Tenant branding</td><td width="27%" valign="top"><strong>Android</strong> · Tickets</td></tr>
<tr>
<td valign="top"><picture><source media="(prefers-color-scheme: dark)" srcset="branding/showcase/brand-dark.webp"><img width="100%" src="branding/showcase/brand-light.webp" alt="Configure the tenant logo and light and dark colors"></picture></td>
<td valign="top"><picture><source media="(prefers-reduced-motion: reduce)" srcset="branding/showcase/android-poster.webp"><img width="100%" src="branding/showcase/android.gif" alt="Android recording from Home to Tickets and back"></picture></td>
</tr>
</table>

<p align="center"><a href="branding/showcase/brand-light.webp">Light theme</a> · <a href="branding/showcase/brand-dark.webp">Dark theme</a> · <a href="branding/showcase/dash-en.webp">Personal settings</a> · <a href="clients/mobile/README.md">Mobile setup</a></p>

### From request to resolution

A new employee in Muscat needs a workspace. An acting manager approves the request while the department head is away. The service desk opens a ticket, misses its target and resolves it after escalation.

![Example timeline from submission at 08:45 to resolution at 11:30](branding/showcase/request.svg)

Your application defines how an approval becomes a ticket. The deadlines in this example are configurable.

- **[Organizational access](branding/showcase/modules.md#scope)** limits each supervisor’s permissions to the departments they manage.
- **[Approvals and delegation](branding/showcase/modules.md#approve)** let a colleague act for an approver during a defined period.
- **[Service levels](branding/showcase/modules.md#service)** set ticket deadlines and escalation rules.
- **[Reports](branding/showcase/modules.md#reports)** help teams review missed targets and export records.

## Run locally

**Developer preview.** Start from a source checkout. Review the [known limitations](KNOWN-LIMITATIONS.md) before deployment.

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

## Technology

| Layer | Languages and tools | Explore |
| --- | --- | --- |
| API and business rules | **C#** · .NET 10 · ASP.NET Core | [Domain modules](src/Modules) |
| Web applications | **TypeScript** · React · CSS | [Admin](clients/admin) · [Dashboard](clients/dashboard) |
| Mobile application | **TypeScript** · React Native · Expo | [Mobile client](clients/mobile) |
| Local development | **C#** · Aspire | [AppHost](src/Host/GhaylStack.AppHost) |
| Infrastructure | **HCL** · Terraform · PowerShell | [Deployment](deploy/terraform) |

## Local architecture

![Web and mobile clients, API, database, cache and file storage](branding/showcase/system.svg)

Aspire coordinates local startup. DbMigrator owns schema changes and seeding. The API checks tenant membership and permissions separately. Keep module dependencies behind contracts.

## Next steps

- [Generate a project or run the test suites](DEVELOPMENT.md). Include mobile with `--mobile`.
- [Configure an emulator and optional push delivery](clients/mobile/README.md). Validate iOS separately on Apple tooling.
- **PDF on Linux** requires sandboxed Chromium under an unprivileged account. Use the installer above with `install --with-deps chromium` in place of `install chromium`. Compose supplies a seccomp profile. PDF generation on AWS Fargate is currently unsupported.
- [Contribute a change](CONTRIBUTING.md) or [report a security concern privately](SECURITY.md).



---

<p align="center">Built in Oman · <a href="LICENSE">MIT license</a> · <a href="THIRD-PARTY-NOTICES.md">Third-party terms</a> · <a href="https://github.com/GhaylStack">GhaylStack on GitHub</a></p>
