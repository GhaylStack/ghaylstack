![GhaylStack · غَيْل](docs/site/assets/cover.png)

[العربية](README.ar.md) · [Run locally](docs/quickstart.md) · [Preview scope](KNOWN-LIMITATIONS.md) · [Discussions](https://github.com/GhaylStack/ghaylstack/discussions)

# GhaylStack

GhaylStack is a free, open-source .NET platform from Oman for enterprise applications. An operator console administers tenants and services. Each tenant has a separate dashboard for its people, requests and day-to-day work.

![.NET 10 · React 19 · PostgreSQL 18.7 · Docker Linux/amd64](docs/site/assets/stack.png)

## Explore the preview

| Area | What you can do |
| --- | --- |
| Organizations and identity | Model organizational units and assign roles within their scope. Give each tenant its own dashboard branding. |
| Approvals and delegation | Route requests to the responsible role and delegate approval for a defined period. |
| Tickets and service levels | Track deadlines, see overdue work and follow its escalation. |
| Reporting and exports | Open operational reports and export results. PDF rendering requires a supported Chromium environment. |

## See the two workspaces

**Tenant dashboard** · A real ACME demo session showing the subscription, service status and recent audit events.

![ACME tenant dashboard with subscription details and recent audit events](docs/site/assets/dashboard-en.webp)

**Operator console** · The Arabic right-to-left overview brings tenant administration, users and billing into one workspace.

![Arabic operator console with tenant and user overview](docs/site/assets/admin-ar.webp)

The screenshots come from a development demonstration on 1 December 2026. Layout and branding can vary by tenant and revision.

## Run it locally

Start with the [five-step quickstart](docs/quickstart.md). It covers the PostgreSQL companion image, the two web clients, the first sign-in and shutdown. The reviewed database image targets **Docker Linux/amd64**. With only the source checkout, use the documented Development build option. Existing installations need the [database migration instructions](deploy/docker/postgres/README.md).

| Next | Resource |
| --- | --- |
| Build and generate a project | [Developer guide and local CLI](DEVELOPMENT.md) |
| Evaluate mobile | [Mobile setup](clients/mobile/README.md) · [Device and push limitations](KNOWN-LIMITATIONS.md) |
| Get help or contribute | [Discussions](https://github.com/GhaylStack/ghaylstack/discussions) · [Contribution guide](CONTRIBUTING.md) · [Security reporting](SECURITY.md) |
| Understand redistribution | [Project license](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md) · [Component licenses](licenses/) |
