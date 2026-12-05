# GhaylStack Dashboard

Organization-facing portal built with React 19, TypeScript, Vite and Tailwind CSS. It includes tenant-scoped workflows, tickets, collaboration and reporting.

## Start

To start the complete local platform:

```bash
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet run --project src/Host/GhaylStack.AppHost --launch-profile https
```

The default development URL for the Dashboard is `http://localhost:5174`. Aspire provides API and supporting services.

To work on the Dashboard separately:

```bash
cd clients/dashboard
npm ci
npm run dev
```

Use `VITE_API_BASE_URL` for the local API proxy, or runtime `/config.json` when deployed as a container.

## Development

| Command | Purpose |
| --- | --- |
| `npm run dev` | Start development server |
| `npm run build` | Type-check and build |
| `npm run lint` | Check code style |
| `npm run test:e2e` | Run browser tests |

Keep permissions and data queries scoped to the authenticated tenant and organization. Check Arabic RTL, English, tenant theming, realtime reconnection, accessibility and mobile-width layouts. See [agent guidance](../../AGENTS.md), [local development](../../DEVELOPMENT.md) and [Docker deployment](../../deploy/docker/README.md).
