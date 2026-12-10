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

<p align="center"><strong>English</strong> · <a href="README.ar.md">العربية</a> · <a href="https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2">Release v1.0.2</a> · <a href="https://ghaylstack.github.io/start/?lang=en">Watch the illustrated setup guide</a></p>

## Explore GhaylStack

[![GhaylStack organization dashboard in English](branding/showcase/dash-en.webp)](branding/showcase/dash-en.webp)

<p align="center"><a href="branding/showcase/brand-light.webp">Light theme</a> · <a href="branding/showcase/brand-dark.webp">Dark theme</a> · <a href="branding/showcase/operator-ar.webp">Arabic admin preview</a> · <a href="branding/showcase/android.gif">Android emulator recording</a></p>

**Admin** manages the platform and tenants; **Dashboard** is each organization's workspace. The optional React Native / Expo mobile client is **experimental**. The Android recording is from an earlier emulator build. At revision `e964163`, the iOS Simulator reached the English sign-in screen. Physical devices and authenticated iOS workflows still need verification. [Mobile setup and limitations](clients/mobile/README.md).

## What you can build

| Capability | Included foundation |
| --- | --- |
| Organizations and access | Tenant isolation, organizational scope, roles, permissions, logos and themes |
| Service delivery | Approval workflows, dated delegation, tickets, SLA targets, escalation and reports |
| Collaboration | Chat, notifications and file management |
| Business and integrations | Catalog, billing, webhooks and audit history |
| Developer experience | `g` project creation, Aspire, Docker, caching, background jobs and automated tests |

For a preview with sample data, open the [interactive demo](https://ghaylstack.github.io/demo/?lang=en).

Explore the [platform modules](https://ghaylstack.github.io/?lang=en#modules) and [real workflows](https://ghaylstack.github.io/?lang=en#tour).

### From request to resolution

Start with a service request, route it for approval, assign work, monitor service levels and close with an audit trail. The steps are an example—not a prescribed workflow.

![Illustrative five-stage GhaylStack workflow: request, approval, delivery, SLA tracking, resolution](branding/showcase/request.svg)

## Architecture

![Admin, Dashboard and optional Mobile clients connect through the API to PostgreSQL, Valkey and RustFS](branding/showcase/system.svg)

Admin and Dashboard use the shared ASP.NET Core 11 API with tenant isolation and permission checks. PostgreSQL, Valkey and RustFS support data, caching and files. The optional mobile client is experimental; Aspire coordinates local development. [Explore the architecture](https://ghaylstack.github.io/docs/en/architecture/).


## Get started · v1.0.2

The Windows quick start uses the .NET 11 SDK, Node.js 22.13+ with npm and Docker Desktop in Linux-container mode where its license permits use. Create a project with the [published Ghayl CLI](https://www.nuget.org/packages/GhaylStack.CLI/1.0.2).

**Build advisory for 1.0.2.** The published template generates the project, but a clean restore currently fails with NU1902 and NU1903 for Identity and cryptography packages. Keep NuGet auditing enabled. Review the affected dependencies before running a generated project. [Identity advisory](https://github.com/advisories/GHSA-47j5-f64q-w7xc) · [Cryptography advisory](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)

Use a fresh user profile for this pinned installation. The public CLI can reuse a newer or local template already installed in an existing profile. Confirm that the inventory lists only GhaylStack.NET.StarterKit 1.0.2 for GhaylStack before creating the project.

~~~powershell
dotnet tool install --global GhaylStack.CLI --version 1.0.2
if ($LASTEXITCODE) { throw "GhaylStack.CLI 1.0.2" }
dotnet new install GhaylStack.NET.StarterKit@1.0.2
if ($LASTEXITCODE) { throw "GhaylStack.NET.StarterKit 1.0.2" }
dotnet new uninstall
~~~

~~~powershell
g new MyCompany
if ($LASTEXITCODE) { throw "MyCompany" }
cd MyCompany
.\run-local.cmd
~~~

Press **Ctrl+C** in the launcher terminal to stop Aspire. The Windows launcher checks prerequisites, installs missing web dependencies and starts Aspire. Follow the [Windows setup guide](docs/WINDOWS-LOCAL.md) for troubleshooting, or use the [online quick start](https://ghaylstack.github.io/docs/en/quickstart/).

<details>
<summary>Other installation options: template only, update, or offline</summary>

Install just the [StarterKit](https://www.nuget.org/packages/GhaylStack.NET.StarterKit/1.0.2):

~~~powershell
dotnet new install GhaylStack.NET.StarterKit@1.0.2
dotnet new ghaylstack -n MyCompany -o MyCompany
~~~

Update an existing CLI with `dotnet tool update --global GhaylStack.CLI --version 1.0.2`. For offline installation, download both `.nupkg` packages from the [v1.0.2 release](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2), then save the following as `NuGet.Config` in the download directory. This isolates tool and template installation from remote package sources. Building a generated project can still require other downloads.

~~~xml
<configuration>
  <packageSources>
    <clear />
    <add key="local-release" value="." />
  </packageSources>
</configuration>
~~~

Run these commands in the download directory.

~~~powershell
dotnet new install ./GhaylStack.NET.StarterKit.1.0.2.nupkg
dotnet tool install --global GhaylStack.CLI --version 1.0.2 --configfile ./NuGet.Config
~~~

Updating a template does not automatically update an already generated application.

</details>

For a source checkout, see the [startup guide](docs/WINDOWS-LOCAL.md) for Windows and native Linux Docker Engine.

## Release quality

**Current stable release: [v1.0.2](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2)** — backend, Admin, Dashboard, CLI and starter template. Mobile remains optional and **experimental**; device-level iOS acceptance has not been verified.

[GitHub Actions](https://github.com/GhaylStack/ghaylstack/actions) shows current checks on `main`. See [test evidence](docs/TEST-EVIDENCE.md) for historical results and their limitations. Production environments require HTTPS, secrets, backups and deployment-specific validation; review [known limitations](KNOWN-LIMITATIONS.md) and the [HTTPS deployment guide](docs/DEPLOY-HTTPS.md).

## Documentation and community

| I want to… | Go to |
| --- | --- |
| Start or troubleshoot | [Quick start](https://ghaylstack.github.io/docs/en/quickstart/) · [Windows guide](docs/WINDOWS-LOCAL.md) |
| Understand or deploy the platform | [Developer handbook](https://ghaylstack.github.io/docs/en/) · [Deployment docs](docs/README.md) |
| Ask a question or propose a feature | [Discussions](https://github.com/GhaylStack/ghaylstack/discussions) · [Issues](https://github.com/GhaylStack/ghaylstack/issues) |
| Contribute or report a vulnerability | [Contributing](.github/CONTRIBUTING.md) · [Security](SECURITY.md) |

**License:** [MIT](LICENSE). Required third-party credits are preserved in [NOTICE](NOTICE) and [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).
