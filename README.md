<p align="center">
  <a href="https://ghaylstack.github.io/?lang=en"><img src="branding/showcase/wadi-en.jpg" width="100%" alt="GhaylStack — Open source. Built for enterprise."></a>
</p>

<p align="center"><strong>Build enterprise applications without rebuilding the foundation.</strong><br>
GhaylStack is a free, open-source .NET 11 platform with modular services, organization-specific workspaces, approvals, tickets and service levels. Web interfaces support English, Arabic and right-to-left layouts.</p>

<p align="center">
  <a href="https://ghaylstack.github.io/demo/?lang=en"><strong>Try the interactive demo</strong></a> ·
  <a href="https://ghaylstack.github.io/docs/en/quickstart/"><strong>Quick start</strong></a> ·
  <a href="https://ghaylstack.github.io/docs/en/"><strong>Developer handbook</strong></a>
</p>

<p align="center">
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml"><img alt="Backend CI" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml"><img alt="Frontend CI" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml"><img alt="Template Smoke Test" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml/badge.svg?branch=main"></a>
</p>

<p align="center"><strong>English</strong> · <a href="README.ar.md">العربية</a> · <a href="https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2">Release v1.0.2</a> · <a href="https://ghaylstack.github.io/start/?lang=en">Watch the one-minute setup guide</a></p>

## Get started · v1.0.2

**Prerequisites:** .NET 11 SDK, Node.js 22.13+ with npm, and Docker Desktop running Linux containers. On Windows, create a new application using the published [Ghayl CLI](https://www.nuget.org/packages/GhaylStack.CLI/1.0.2):

~~~powershell
dotnet tool install --global GhaylStack.CLI --version 1.0.2
g new MyCompany
cd MyCompany
.\run-local.cmd
~~~

The `g` command installs the matching starter template if needed. The Windows launcher checks prerequisites, installs missing web dependencies and starts Aspire. Follow the [Windows setup guide](docs/WINDOWS-LOCAL.md) for troubleshooting, or use the [online quick start](https://ghaylstack.github.io/docs/en/quickstart/).

<details>
<summary>Other installation options: template only, update, or offline</summary>

Install just the [StarterKit](https://www.nuget.org/packages/GhaylStack.NET.StarterKit/1.0.2):

~~~powershell
dotnet new install GhaylStack.NET.StarterKit@1.0.2
dotnet new ghaylstack -n MyCompany -o MyCompany
~~~

Update an existing CLI with `dotnet tool update --global GhaylStack.CLI --version 1.0.2`. For offline installation, download both `.nupkg` packages from the [v1.0.2 release](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2), then install them from the downloaded directory:

~~~powershell
dotnet new install ./GhaylStack.NET.StarterKit.1.0.2.nupkg
dotnet tool install --global GhaylStack.CLI --version 1.0.2 --add-source .
~~~

Updating a template does not automatically update an already generated application.

</details>

## Explore GhaylStack

[![GhaylStack organization dashboard in English](branding/showcase/dash-en.webp)](branding/showcase/dash-en.webp)

<p align="center"><a href="branding/showcase/brand-light.webp">Light theme</a> · <a href="branding/showcase/brand-dark.webp">Dark theme</a> · <a href="branding/showcase/operator-ar.webp">Arabic admin preview</a> · <a href="branding/showcase/android.gif">Android emulator recording</a></p>

**Admin** manages the platform and tenants; **Dashboard** is each organization's workspace. The optional React Native / Expo mobile client is **experimental**. The Android recording is from an earlier emulator build; iOS device and simulator acceptance has not been verified. [Mobile setup and limitations](clients/mobile/README.md).

## What you can build

| Capability | Included foundation |
| --- | --- |
| Organizations and access | Tenant isolation, organizational scope, roles, permissions, logos and themes |
| Service delivery | Approval workflows, dated delegation, tickets, SLA targets, escalation and reports |
| Collaboration | Chat, notifications and file management |
| Business and integrations | Catalog, billing, webhooks and audit history |
| Developer experience | `g` project creation, Aspire, Docker, caching, background jobs and automated tests |

Explore the [platform modules](https://ghaylstack.github.io/?lang=en#modules) and [real workflows](https://ghaylstack.github.io/?lang=en#tour).

### From request to resolution

This *illustrative* journey follows a delegated approval, a ticket that misses its target and the final resolution. Your project defines the business rules and deadlines.

![Illustrative workflow timeline: submitted, approved, ticket opened, escalated, resolved](branding/showcase/request.svg)

## Architecture

![Admin, Dashboard and optional Mobile clients connect through the API to PostgreSQL, Valkey and RustFS](branding/showcase/system.svg)

The API enforces organization membership and permissions; DbMigrator owns schema changes and development seeding. Aspire coordinates local services. Read the [architecture guide](https://ghaylstack.github.io/docs/en/architecture/) and [development instructions](DEVELOPMENT.md).

## Release quality

**Stable v1.0.2** covers the backend, both web apps, CLI and project template. The badges above report checks on the `main` branch; see [all GitHub Actions](https://github.com/GhaylStack/ghaylstack/actions) for individual runs.

For traceable historical evidence, the **previous v1.0.1 run** recorded **3,118 passed tests**, including **641 Playwright browser checks**, and **89.27% backend line coverage**. Those figures are **not** a claim about the v1.0.2 run. The browser suites used mocked APIs; a separate archive test exercised real sign-in. [Test evidence and caveats](docs/TEST-EVIDENCE.md).

Review [supported configurations and known limitations](KNOWN-LIMITATIONS.md) before deploying. Production deployments require real secrets, HTTPS, backups and environment-specific verification; see the [Docker and Caddy HTTPS guide](docs/DEPLOY-HTTPS.md).

## Guides and community

| Goal | Resource |
| --- | --- |
| Start from source or create a project | [Developer guide](DEVELOPMENT.md) · [Windows launch](docs/WINDOWS-LOCAL.md) |
| Learn the platform | [English handbook](https://ghaylstack.github.io/docs/en/) · [Arabic handbook](https://ghaylstack.github.io/docs/ar/) |
| Get help or suggest an improvement | [Discussions](https://github.com/GhaylStack/ghaylstack/discussions) · [Issues](https://github.com/GhaylStack/ghaylstack/issues) |
| Deploy or operate | [Operations guides](docs/README.md) · [HTTPS setup](docs/DEPLOY-HTTPS.md) · [PDF printing](docs/PDF-DEPLOYMENT.md) |
| Contribute safely | [Contributing](.github/CONTRIBUTING.md) · [AI agent guide](AGENTS.md) · [Private security reporting](SECURITY.md) |

**License:** [MIT](LICENSE). Required third-party credits are preserved in [NOTICE](NOTICE) and [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).
