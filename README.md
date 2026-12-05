<p align="center"><a href="https://ghaylstack.github.io/?lang=en"><img width="100%" src="branding/showcase/wadi-en.jpg" alt="GhaylStack · Open source · Built for enterprise · .NET 11 · PostgreSQL 18.7"></a></p>

<p align="center">GhaylStack is an open-source platform for building enterprise apps in English and Arabic. Give each organization its own branding, set access by department, delegate approvals and track service deadlines.</p>
<p align="center">
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml"><img alt="Backend CI" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml"><img alt="Frontend CI" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml"><img alt="Template Smoke Test" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/windows-consumer.yml"><img alt="Windows acceptance" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/windows-consumer.yml/badge.svg?branch=main"></a>
  <a href="https://www.nuget.org/packages/GhaylStack.CLI/"><img alt="NuGet CLI version" src="https://img.shields.io/nuget/v/GhaylStack.CLI?label=Ghayl%20CLI"></a>
  <a href="https://www.nuget.org/packages/GhaylStack.NET.StarterKit/"><img alt="NuGet StarterKit version" src="https://img.shields.io/nuget/v/GhaylStack.NET.StarterKit?label=StarterKit"></a>
</p>


<p align="center"><a href="https://ghaylstack.github.io/?lang=en#quick"><img height="42" src="branding/showcase/action-start-en.png" alt="Quick start"></a> &nbsp; <a href="https://ghaylstack.github.io/?lang=en#docs"><img height="42" src="branding/showcase/action-guide-en.png" alt="Developer guide"></a> &nbsp; <a href="https://ghaylstack.github.io/?lang=en#createProject"><img height="42" src="branding/showcase/action-stack-en.png" alt="Create a project"></a></p>

<p align="center"><a href="README.ar.md">العربية</a> · <a href="https://ghaylstack.github.io/?lang=en">Website</a> · <a href="https://ghaylstack.github.io/?lang=en#story">Product tour</a> · <a href="https://github.com/GhaylStack/ghaylstack/archive/refs/tags/v1.0.2.zip">Download v1.0.2</a></p>

<p align="center"><a href="#run-locally">Run locally</a>　·　<a href="https://ghaylstack.github.io/?lang=en#units">Explore 13 modules</a>　·　<a href="https://ghaylstack.github.io/?lang=en#architecture">Architecture</a>　·　<a href="CONTRIBUTING.md">Contribute</a>　·　<a href="AGENTS.md">AI agent guide</a>　·　<a href=".github/SUPPORT.md">Support</a>　·　<a href="https://github.com/GhaylStack/ghaylstack/discussions">Discussions</a></p>

[![Arabic workspace with right-to-left navigation](branding/showcase/dash-ar.webp)](README.ar.md)

## Create a project with g

**Stable v1.0.2:** [CLI on NuGet.org](https://www.nuget.org/packages/GhaylStack.CLI/1.0.2) · [StarterKit on NuGet.org](https://www.nuget.org/packages/GhaylStack.NET.StarterKit/1.0.2) · [GitHub release + SHA-256](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2).

Install the **.NET 11 SDK**, **Node.js with npm**, and **Docker Desktop** with Linux containers. On Windows, create and run your project without downloading package files manually:

```powershell
dotnet tool install --global GhaylStack.CLI --version 1.0.2
g new MyCompany
cd MyCompany
.\run-local.cmd
```

The `g` command installs the matching starter template when needed. For an existing CLI installation, use `dotnet tool update --global GhaylStack.CLI --version 1.0.2`. The Windows launcher verifies prerequisites, installs missing frontend dependencies and starts Aspire. [Windows guide](docs/WINDOWS-LOCAL.md) · [Production Caddy HTTPS](docs/DEPLOY-HTTPS.md).

**Using only the .NET project template:** run `dotnet new install GhaylStack.NET.StarterKit@1.0.2`, then `dotnet new ghaylstack -n MyCompany -o MyCompany`.

**Offline fallback:** download both `.nupkg` assets from the [GitHub release](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2) and install them from their download directory:

```powershell
dotnet new install ./GhaylStack.NET.StarterKit.1.0.2.nupkg
dotnet tool install --global GhaylStack.CLI --version 1.0.2 --add-source .
```

Installing a newer template **does not** automatically upgrade previously generated applications; review the changes before applying them.

## What ships in 1.0.2?

The release includes the backend, Admin, Dashboard, CLI and project template. The optional mobile client is experimental.

| Team need | Included in GhaylStack |
| --- | --- |
| Organizations | Tenant isolation, department permissions, logos and themes |
| Service delivery | Approvals, delegation, tickets, SLA escalation and reporting |
| Collaboration | Chat, files and notifications |
| Operations and integrations | Billing, catalog, audit history and webhooks |
| Development and runtime | Project template, local CLI, caching and background jobs |

[Modules](src/Modules) · [Local CLI](DEVELOPMENT.md) · [GitHub checks](https://github.com/GhaylStack/ghaylstack/actions)

## Test results on GitHub

**3,118 tests passed** in the previous v1.0.1 release run ([tested commit](https://github.com/GhaylStack/ghaylstack/commit/e2710247697f8425a13eaedbea7a0e473847f769)), including **641 Playwright web E2E tests**. Each link opens the corresponding job log.

| Suite | Passed |
| --- | ---: |
| [Backend · unit tests](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766186/job/144576988701) | 1,594 |
| [Backend · integration tests](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766186/job/144576988672) | 870 |
| [Admin · Playwright E2E](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258864) | 262 |
| [Dashboard · Playwright E2E](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258933) | 379 |
| [Mobile · automated tests](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258887) | 13 |

**[Backend line coverage reached 89.27%](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766186/job/144583513757)**. Unit and integration tests exercised 20,718 of the 23,209 measured backend lines. The required minimum is 80%. Web and mobile code are outside this measurement.

The five suites reported zero skipped tests in this release run. Playwright reported zero flaky tests.

The browser suites run in Chromium with mocked API responses. A [separate v1.0.1 archive test](https://github.com/GhaylStack/ghaylstack/actions/runs/47196803229/job/144577064249) downloaded the source, generated a project, started a fresh database and verified sign-in to both web applications against the running API. This check is separate from the 641 browser tests.

### Optional mobile client

Mobile development is available through Expo. See the [setup guide](clients/mobile/README.md), [Android demonstration](branding/showcase/android.gif) and [automated test record](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258887). Platform-specific signing and device checks are required before store distribution.


## One platform, separate workspaces

Use **Admin** to manage tenants and platform access. Give each team a **Dashboard** with its own logo, colors and permissions. Both web apps support English and Arabic with right-to-left layouts.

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

## From approval to reporting

<table><tr><td width="50%" valign="top"><strong>Approval workflow</strong><br><a href="branding/showcase/workflows_definitions.webp"><img width="100%" src="branding/showcase/workflows_definitions.webp" alt="Approval workflow"></a><br>Define the steps and who can approve a request.</td><td width="50%" valign="top"><strong>Service reports</strong><br><a href="branding/showcase/reports.webp"><img width="100%" src="branding/showcase/reports.webp" alt="Service reports"></a><br>Review outcomes and export records for your team.</td></tr></table>

## Run locally

**Windows — one command:** from the repository root, run `run-local.cmd` or `.\run-local.ps1` in PowerShell. The launcher checks .NET 11, Node/npm and Docker Desktop, repairs this session's Docker PATH, installs missing/stale frontend dependencies with `npm ci`, then starts Aspire. To trust the development certificate explicitly use `.\run-local.ps1 -TrustDevCertificate`; to check prerequisites without starting, add `-CheckOnly`.

| Local service | Default URL |
| --- | --- |
| Aspire dashboard | https://localhost:15888 |
| Admin (operator console) | http://localhost:5173 |
| Dashboard (organization workspace) | http://localhost:5174 |
| API | Open the actual HTTPS endpoint from Aspire (usually https://localhost:7030) |

For optional HTTPS web development, use `.\run-local.ps1 -WebHttps -TrustDevCertificate` and read the [Windows guide](docs/WINDOWS-LOCAL.md), including its S3 mixed-content limitation. Production uses [Caddy with real-domain automatic HTTPS](docs/DEPLOY-HTTPS.md), **not** development certificates.


For build commands, integration checks and troubleshooting, see [Development](DEVELOPMENT.md), [Windows startup](docs/WINDOWS-LOCAL.md) and [Docker/HTTPS deployment](docs/DEPLOY-HTTPS.md).


## Technology

The local database builds from [PostgreSQL 18.7](deploy/docker/postgres/Dockerfile) · [Official release notes](https://www.postgresql.org/docs/18/release-18-7.html)

| Layer | Languages and tools | Explore |
| --- | --- | --- |
| API and business rules | **C#** · .NET 11 · ASP.NET Core | [Domain modules](src/Modules) |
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
- [Set up PDF generation and its deployment requirements](PDF-DEPLOYMENT.md).
- [Contribute a change](CONTRIBUTING.md) or [report a security concern privately](SECURITY.md).



---

<p align="center"><a href="LICENSE">MIT license</a> · <a href="THIRD-PARTY-NOTICES.md">Third-party terms</a> · <a href="https://github.com/GhaylStack">GhaylStack on GitHub</a></p>

