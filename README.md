<p align="center">
  <a href="https://ghaylstack.github.io/?lang=en"><img src="branding/showcase/cover.svg" width="100%" alt="GhaylStack — Open source. Built for enterprise."></a>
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

<p align="center"><strong>English</strong> · <a href="README.ar.md">العربية</a> · <a href="https://github.com/GhaylStack/ghaylstack/releases/tag/v1.1.0">Release v1.1.0</a> · <a href="https://ghaylstack.github.io/start/?lang=en">Watch the illustrated setup guide</a></p>

## Explore GhaylStack

[![GhaylStack organization dashboard in English](branding/showcase/dash-en.webp)](branding/showcase/dash-en.webp)

<p align="center"><a href="branding/showcase/brand-light.webp">Light theme</a> · <a href="branding/showcase/brand-dark.webp">Dark theme</a> · <a href="branding/showcase/operator-ar.webp">Arabic admin preview</a> · <a href="branding/showcase/android.gif">Android emulator recording</a></p>

Admin manages the platform and tenants. Dashboard is each organization’s workspace. The optional Expo app built and launched on Android and iOS simulators. The Android recording shows an emulator. [Mobile verification](clients/mobile/README.md).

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

Both web applications use the ASP.NET Core 11 API with tenant isolation and permission checks. PostgreSQL stores application data, Valkey provides caching, and RustFS stores files. Aspire coordinates local development.


## Get started · v1.1.0

The Windows quick start uses the .NET 11 SDK, Node.js 22.13+ with npm and Docker Desktop in Linux-container mode where its license permits use. Create a project with the [Ghayl CLI](https://www.nuget.org/packages/GhaylStack.CLI).

For an existing project generated with the previous template, back up persistent data and keys and follow the [upgrade notes](RELEASE-NOTES-v1.1.0.md).

Use these public-feed commands once both package listings show 1.1.0. If the GitHub Release provides downloadable packages, you can use the local-feed instructions below. Start with a fresh user profile. The CLI can reuse a newer or local template in an existing profile. Confirm that the inventory lists only GhaylStack.NET.StarterKit 1.1.0 for GhaylStack before creating the project.

~~~powershell
dotnet tool install --global GhaylStack.CLI --version 1.1.0
if ($LASTEXITCODE) { throw "GhaylStack.CLI 1.1.0" }
dotnet new install GhaylStack.NET.StarterKit@1.1.0
if ($LASTEXITCODE) { throw "GhaylStack.NET.StarterKit 1.1.0" }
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

Install just the [StarterKit](https://www.nuget.org/packages/GhaylStack.NET.StarterKit) once 1.1.0 appears in the listing:

~~~powershell
dotnet new install GhaylStack.NET.StarterKit@1.1.0
dotnet new ghaylstack -n MyCompany -o MyCompany
~~~

Update an existing CLI with `dotnet tool update --global GhaylStack.CLI --version 1.1.0`. For offline installation, download both `.nupkg` packages from the [v1.1.0 release](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.1.0), then save the following as `NuGet.Config` in the download directory. This isolates tool and template installation from remote package sources. Building a generated project can still require other downloads.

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
dotnet new install ./GhaylStack.NET.StarterKit.1.1.0.nupkg
dotnet tool install --global GhaylStack.CLI --version 1.1.0 --configfile ./NuGet.Config
~~~

Updating a template does not automatically update an already generated application.

</details>

For a source checkout, see the [startup guide](docs/WINDOWS-LOCAL.md) for Windows and native Linux Docker Engine.

## Release quality

[Release notes and platform coverage](RELEASE-NOTES-v1.1.0.md)

[GitHub Actions](https://github.com/GhaylStack/ghaylstack/actions) shows current checks on `main`. See [test evidence](docs/TEST-EVIDENCE.md) for historical results and their limitations. Production environments require HTTPS, secrets, backups and deployment-specific validation; review [known limitations](KNOWN-LIMITATIONS.md) and the [HTTPS deployment guide](docs/DEPLOY-HTTPS.md).

## Documentation and community

| I want to… | Go to |
| --- | --- |
| Start or troubleshoot | [Quick start](https://ghaylstack.github.io/docs/en/quickstart/) · [Windows guide](docs/WINDOWS-LOCAL.md) |
| Understand or deploy the platform | [Developer handbook](https://ghaylstack.github.io/docs/en/) · [Deployment docs](docs/README.md) |
| Ask a question or propose a feature | [Discussions](https://github.com/GhaylStack/ghaylstack/discussions) · [Issues](https://github.com/GhaylStack/ghaylstack/issues) |
| Contribute or report a vulnerability | [Contributing](.github/CONTRIBUTING.md) · [Security](SECURITY.md) |

**License:** [MIT](LICENSE). Required third-party credits are preserved in [NOTICE](NOTICE) and [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).
