<p align="center">
  <a href="https://ghaylstack.github.io/?lang=en"><img src="branding/showcase/cover.svg" width="100%" alt="GhaylStack — Open source. Built for enterprise."></a>
</p>

<p align="center"><strong>Build enterprise apps on .NET 11.</strong><br>
Give each organization its own workspace. Route requests by department, delegate approvals and track service deadlines in English and Arabic. GhaylStack is free and open source.</p>

<p align="center">
  <a href="https://ghaylstack.github.io/demo/?lang=en"><strong>Try the interactive demo →</strong></a> ·
  <a href="https://github.com/GhaylStack/ghaylstack/releases/download/v1.1.0/ghaylstack-1.1.0-source.zip"><strong>Download source ZIP · v1.1.0</strong></a> ·
  <a href="#run-locally"><strong>Run locally →</strong></a>
</p>

<p align="center">
  <a href="https://ghaylstack.github.io/start/?lang=en">Watch setup in one minute</a> ·
  <a href="https://ghaylstack.github.io/?lang=en#tour">Product tour</a> ·
  <a href="https://ghaylstack.github.io/docs/en/">Developer handbook</a> ·
  <a href="https://ghaylstack.github.io/downloads/">Download packages</a>
</p>

<p align="center">
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml"><img alt="Backend CI" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml"><img alt="Frontend CI" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml"><img alt="Template Smoke Test" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml/badge.svg?branch=main"></a>
</p>

<p align="center"><strong>English</strong> · <a href="README.ar.md">العربية</a> · <a href="https://github.com/GhaylStack/ghaylstack/releases/tag/v1.1.0">Release v1.1.0</a></p>

## Explore GhaylStack

<p align="center">
  <a href="https://ghaylstack.github.io/?lang=en#tour">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="branding/showcase/dashboard-en-dark.png">
      <img src="branding/showcase/dashboard-en-light.png" width="100%" alt="GhaylStack organization dashboard in English">
    </picture>
  </a>
</p>

Dashboard capture with sample records. [Light theme](branding/showcase/dashboard-en-light.png) · [Dark theme](branding/showcase/dashboard-en-dark.png)

<p align="center"><a href="branding/showcase/brand-light.webp">Light theme</a> · <a href="branding/showcase/brand-dark.webp">Dark theme</a> · <a href="branding/showcase/operator-ar.webp">Arabic admin preview</a> · <a href="branding/showcase/android.gif">Android emulator recording</a></p>

Use **Admin** to manage tenants and **Dashboard** for each organization’s daily work. The optional Expo client was built and launched on an Android emulator and an iOS simulator. [Mobile setup and device coverage](clients/mobile/README.md).

### Try it in your browser

Choose a sample service in the [catalog](https://ghaylstack.github.io/demo/?lang=en#catalog), create a [ticket](https://ghaylstack.github.io/demo/?lang=en#tickets) and change its status. You can also [review an approval](https://ghaylstack.github.io/demo/?lang=en#approvals) or [customize the workspace](https://ghaylstack.github.io/demo/?lang=en#branding). No sign-in or installation is required. The demo keeps sample changes in your browser. **Reset demo** restores the original data.

## What you can build

| Capability | Included foundation |
| --- | --- |
| Organizations and access | Tenant isolation, organizational scope, roles, permissions, logos and themes. [Review upcoming membership and grant expirations](docs/ASSIGNMENT-REVIEW.md). |
| Service delivery | Approval workflows, dated delegation, tickets, SLA targets, escalation and reports |
| Collaboration | Chat, notifications and file management |
| Business and integrations | Catalog, billing, webhooks and audit history |
| Developer experience | `g` project creation, Aspire, Docker, caching, background jobs and automated tests |

[Explore the modules](https://ghaylstack.github.io/?lang=en#modules) · [Compare web and mobile](https://ghaylstack.github.io/?lang=en#platforms) · [Browse the technologies](https://ghaylstack.github.io/?lang=en#technology)

### From request to resolution

In this example, a team routes a service request for approval, assigns the work, monitors its deadline and records the outcome in the audit trail.

![Illustrative five-stage GhaylStack workflow: request, approval, delivery, SLA tracking, resolution](branding/showcase/request.svg)

## Architecture

![Admin, Dashboard and optional Mobile clients connect through the API to PostgreSQL, Valkey and RustFS](branding/showcase/system.svg)

Both web applications use the ASP.NET Core 11 API with tenant isolation and permission checks. PostgreSQL stores application data, Valkey provides caching, and RustFS stores files. Aspire coordinates local development.

[Trace a request through the architecture](https://ghaylstack.github.io/?lang=en#architecture)

<a id="run-locally"></a>

## Get started · v1.1.0

### 1. Prepare your workspace

On Windows, install the .NET 11 SDK, PowerShell, Node.js 22.13+ with npm and a Docker engine running Linux containers. Start Docker before launching the project. See [prerequisites](https://ghaylstack.github.io/docs/en/prerequisites/) for supported configurations and [upgrade notes](RELEASE-NOTES-v1.1.0.md) for existing projects. Back up persistent data and keys before upgrading.

**Already downloaded the ZIP?** Compare its SHA-256 with [the asset checksums](https://github.com/GhaylStack/ghaylstack/releases/download/v1.1.0/ASSET-SHA256SUMS.txt). Extract the source, open PowerShell in the folder containing `run-local.cmd` and run `.\run-local.cmd`. See the [Windows launcher guide](docs/WINDOWS-LOCAL.md). For a new project with your own name, continue with step 2.

### 2. Install the tools

Use a clean .NET profile. Install the [CLI](https://www.nuget.org/packages/GhaylStack.CLI/1.1.0) and [StarterKit](https://www.nuget.org/packages/GhaylStack.NET.StarterKit/1.1.0) from NuGet in PowerShell. For a local package feed, see the alternative installation steps below.

~~~powershell
dotnet tool install --global GhaylStack.CLI --version 1.1.0
if ($LASTEXITCODE) { throw "GhaylStack.CLI 1.1.0" }
dotnet new install GhaylStack.NET.StarterKit@1.1.0
if ($LASTEXITCODE) { throw "GhaylStack.NET.StarterKit 1.1.0" }
g --version
dotnet new uninstall
~~~

With no arguments, `dotnet new uninstall` lists installed templates. Check that both the CLI and the only installed GhaylStack template report version `1.1.0`.

### 3. Create and run the project

Run these commands from the parent directory. Use `g new MyCompany --dry-run` to preview creation without writing files. The separate `g run MyCompany --dry-run` checks which existing project will start.

When building the CLI from this branch, the creation preview also shows Expo, web dependency installation and Git initialization. Try `g new MyCompany --mobile --skip-install --dry-run` and check the output directory before removing `--dry-run`. Mobile dependencies need their own installation in `clients/mobile`. Choose a new or empty directory with `--output` if the destination is occupied.

~~~powershell
g new MyCompany
if ($LASTEXITCODE) { throw "MyCompany" }
g run MyCompany --dry-run
if ($LASTEXITCODE) { throw "MyCompany preflight" }
g run MyCompany
~~~

The launcher checks prerequisites, installs missing web dependencies and starts Aspire. Check the actual URLs in Aspire. By default, Admin opens at `http://localhost:5173` and Dashboard at `http://localhost:5174`. Stop the launcher with **Ctrl+C**.

You can also run `.\run-local.cmd` from inside the generated project. See the [Windows troubleshooting guide](docs/WINDOWS-LOCAL.md) or [full quick start](https://ghaylstack.github.io/docs/en/quickstart/).

<details>
<summary>Other installation options: template only, update, or offline</summary>

To create a project with only the [StarterKit](https://www.nuget.org/packages/GhaylStack.NET.StarterKit), run the following commands.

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

Check both files against [the release checksums](https://ghaylstack.github.io/downloads/), then run these commands in the download directory.

~~~powershell
dotnet new install ./GhaylStack.NET.StarterKit.1.1.0.nupkg
dotnet tool install --global GhaylStack.CLI --version 1.1.0 --configfile ./NuGet.Config
~~~

Before creating a project, check the installed versions and move to a workspace outside the download folder so the local feed settings do not block dependency downloads. Updating the template only affects new projects.

</details>

For a source checkout, see the [startup guide](docs/WINDOWS-LOCAL.md) for Windows and native Linux Docker Engine.

Before running [developer tests](DEVELOPMENT.md#checks), install both web clients’ dependencies. Run `node src/Tools/check-dev.mjs --install-chromium` to install and verify the browsers for UI tests and PDF reports.

## Release quality

[Release notes and platform coverage](RELEASE-NOTES-v1.1.0.md)

[GitHub Actions](https://github.com/GhaylStack/ghaylstack/actions) shows current checks on `main`. See [test evidence](docs/TEST-EVIDENCE.md) for historical results and their limitations. Production environments require HTTPS, secrets, backups and deployment-specific validation; review [known limitations](KNOWN-LIMITATIONS.md) and the [HTTPS deployment guide](docs/DEPLOY-HTTPS.md).

## Documentation and community

| I want to… | Go to |
| --- | --- |
| Start or troubleshoot | [Quick start](https://ghaylstack.github.io/docs/en/quickstart/) · [Windows guide](docs/WINDOWS-LOCAL.md) |
| Build my first feature | [Add a feature](https://ghaylstack.github.io/docs/en/add-feature/) · [Release guide](https://ghaylstack.github.io/docs/en/releases/) |
| Understand or deploy the platform | [Developer handbook](https://ghaylstack.github.io/docs/en/) · [Deployment docs](docs/README.md) |
| Ask a question or propose a feature | [Discussions](https://github.com/GhaylStack/ghaylstack/discussions) · [Issues](https://github.com/GhaylStack/ghaylstack/issues) |
| Contribute or report a vulnerability | [Contributing](.github/CONTRIBUTING.md) · [Security](SECURITY.md) |

**License:** [MIT](LICENSE). Required third-party credits are preserved in [NOTICE](NOTICE) and [THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).
