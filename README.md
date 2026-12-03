<picture>
  <source media="(prefers-reduced-motion: reduce) and (prefers-color-scheme: dark)" srcset="docs/site/assets/v2/cover-dark.png">
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/site/assets/v2/cover-light.png">
  <source media="(prefers-color-scheme: dark)" srcset="docs/site/assets/v2/cover-dark.gif">
  <source media="(prefers-color-scheme: light)" srcset="docs/site/assets/v2/cover-light.gif">
  <img alt="GhaylStack · Open-source enterprise platform from Oman" src="docs/site/assets/v2/cover-light.gif" width="100%">
</picture>

[العربية](README.ar.md) · [Quickstart](docs/quickstart.md) · [Preview scope](KNOWN-LIMITATIONS.md) · [Discussions](https://github.com/GhaylStack/ghaylstack/discussions)

# GhaylStack

GhaylStack is a free, open-source .NET platform from Oman for enterprise applications. Operators administer tenants and services. Each organization gets a branded workspace for approvals, tickets and service deadlines.

![.NET 10 · React 19 · PostgreSQL 18.7 · Docker Linux/amd64](docs/site/assets/stack.png)

[![MIT license](docs/site/assets/v2/license-mit.svg)](LICENSE) [![0 GitHub stars on 3 December 2026](docs/site/assets/v2/stars-2026-12-03.svg)](https://github.com/GhaylStack/ghaylstack/stargazers)

## Interface tour

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/site/assets/v2/dash-en.webp">
  <img alt="Captured desktop views of tenant appearance and branding in Arabic and English" src="docs/site/assets/v2/walkthrough.gif" width="100%">
</picture>

The tour uses desktop captures from the December 2026 visual review. See the ACME appearance settings in English dark mode and Arabic light mode, followed by the organization branding settings in both themes.

[Play the desktop tour](docs/site/assets/v2/walkthrough.mp4) · [Watch ticket navigation on Android](docs/site/assets/v2/android.mp4)

<details>
<summary>Inspect the Arabic operator console</summary>

![Operator overview in Arabic, with tenant, user and billing controls.](docs/site/assets/v2/operator-ar.webp)

</details>

## Platform capabilities

![Four platform capabilities, covering organizational scope and identity, approvals and delegation, ticket deadlines and escalation, and reporting and exports.](docs/site/assets/v2/features-en.svg)

## Platform architecture

![The operator console, tenant dashboard and mobile client connect to the ASP.NET Core API. Local services include PostgreSQL, Valkey and RustFS, coordinated by Aspire AppHost.](docs/site/assets/v2/architecture-en.svg)

AppHost coordinates local services. DbMigrator applies migrations and seeds development data. PDF export on Linux requires a Chromium environment with sandbox support. [Supported configurations](KNOWN-LIMITATIONS.md)

## Run it locally

Start with the [five-step quickstart](docs/quickstart.md). It covers the PostgreSQL companion image, the two web clients, the first sign-in and shutdown. The reviewed database image targets **Docker Linux/amd64**. With only the source checkout, use the documented Development build option. Existing installations need the [database migration instructions](deploy/docker/postgres/README.md).

| Next | Resource |
| --- | --- |
| Build and generate a project | [Developer guide and local CLI](DEVELOPMENT.md) |
| Evaluate mobile | [Mobile setup](clients/mobile/README.md) · [Device and push limitations](KNOWN-LIMITATIONS.md) |
| Get help or contribute | [Discussions](https://github.com/GhaylStack/ghaylstack/discussions) · [Contribution guide](CONTRIBUTING.md) · [Security reporting](SECURITY.md) |
| Understand redistribution | [Project license](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md) · [Component licenses](licenses/) |
