![GhaylStack · غَيْل — Enterprise applications with .NET](branding/showcase/header.svg)

<p align="center"><a href="README.ar.md">الدليل العربي</a> · <a href="#run-locally">Quick start</a> · <a href="DEVELOPMENT.md">CLI and tests</a> · <a href="clients/mobile/README.md">Mobile</a> · <a href="KNOWN-LIMITATIONS.md">Limitations</a></p>

**GhaylStack** gives .NET teams a starting point for applications that serve multiple organizations. Model departments, route approvals and track service requests in English, Arabic and Portuguese.

![Tenant branding and English and Arabic appearance settings](branding/showcase/tour.svg)

[Dark branding](branding/showcase/brand-dark.webp) · [Light branding](branding/showcase/brand-light.webp) · [English](branding/showcase/dash-en.webp) · [العربية · RTL](branding/showcase/dash-ar.webp)

## Product

<table>
<tr><td width="50%" valign="top"><a href="branding/showcase/modules.md#scope"><img width="100%" src="branding/showcase/scope.svg" alt="Organizations and access"><br><strong>Organizations and access</strong></a><br>Scope each role to an organizational unit.</td><td width="50%" valign="top"><a href="branding/showcase/modules.md#approve"><img width="100%" src="branding/showcase/approve.svg" alt="Approvals and delegation"><br><strong>Approvals and delegation</strong></a><br>Keep decisions moving during an absence.</td></tr>
<tr><td width="50%" valign="top"><a href="branding/showcase/modules.md#service"><img width="100%" src="branding/showcase/service.svg" alt="Tickets and service levels"><br><strong>Tickets and service levels</strong></a><br>Track deadlines and escalate overdue work.</td><td width="50%" valign="top"><a href="branding/showcase/modules.md#reports"><img width="100%" src="branding/showcase/reports.svg" alt="Reports and export"><br><strong>Reports and export</strong></a><br>Review outcomes and export operational records.</td></tr>
<tr><td width="50%" valign="top"><a href="branding/showcase/modules.md#identity"><img width="100%" src="branding/showcase/identity.svg" alt="Tenant branding"><br><strong>Tenant branding</strong></a><br>Give each workspace its own visual identity.</td><td width="50%" valign="top"><a href="branding/showcase/modules.md#locale"><img width="100%" src="branding/showcase/locale.svg" alt="Languages and layout"><br><strong>Languages and layout</strong></a><br>Support English, Arabic RTL and Portuguese.</td></tr>
</table>

Reuse these modules and budget for your own routing rules, integrations and testing. [Plan the work →](branding/showcase/modules.md)

### Follow a service request

![Example approval and escalation timeline](branding/showcase/request.svg)

In this illustrated example, a delegate approves a workspace request. The service desk opens a ticket, misses its target and resolves it after escalation. Your application defines the handoff and deadlines. The Android recording below shows the actual ticket list navigation.

<table>
<tr><td width="73%" valign="top"><strong>Operator console</strong><br>Review tenants, users and roles in the Arabic admin interface.</td><td width="27%" valign="top"><strong>Android</strong><br>Tickets, files and inbox.</td></tr>
<tr><td valign="top"><a href="branding/showcase/operator-ar.webp"><img width="100%" src="branding/showcase/operator-ar.webp" alt="Arabic operator overview"></a></td><td valign="top"><a href="branding/showcase/android-poster.webp"><picture><source media="(prefers-reduced-motion: reduce)" srcset="branding/showcase/android-poster.webp"><img width="100%" src="branding/showcase/android.gif" alt="Android recording · Home to Tickets and back"></picture></a></td></tr>
</table>

**Preview.** The first public release is in preparation. This guide runs a source checkout. See the [MIT license](LICENSE) and [third-party terms](THIRD-PARTY-NOTICES.md) before redistribution.

## Workspaces and services

| Workspace | What you can do |
| --- | --- |
| Admin | Manage tenants, platform access and configuration. |
| Dashboard | Model departments, assign permissions, route approvals, delegate decisions and track service deadlines. |
| Shared services | Use files, chat, notifications, audit records, billing, catalog and reports across workflows. |
| Optional mobile app | Connect to a tenant from a device. See [native build and signing requirements](clients/mobile/README.md). |

Both web clients support English, Arabic and Portuguese. Arabic uses a right-to-left layout. Each tenant can apply its own visual identity.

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
