# GhaylStack Admin

Operator console built with React 19, TypeScript, Vite and Tailwind CSS. This application manages platform administration and authorized tenant operations.

## Start

For the complete stack, use the repository's [Windows quick start](../../docs/WINDOWS-LOCAL.md), or start Aspire after installing client dependencies:

```bash
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet run --project src/Host/GhaylStack.AppHost --launch-profile https
```

Admin is served at `http://localhost:5173` in the default development configuration. The API and supporting services are available from Aspire.

To start only the Admin frontend against a running API:

```bash
cd clients/admin
npm ci
npm run dev
```

Configure your API development proxy using `VITE_API_BASE_URL` and your environment settings. The app uses runtime `/config.json` in its container deployment.

## Development

| Command | Purpose |
| --- | --- |
| `npm run dev` | Start development server |
| `npm run build` | Type-check and build |
| `npm run lint` | Check code style |
| `npm run test:e2e` | Playwright browser tests |

Maintain backend authorization, tenant boundaries, Arabic RTL/English localization, keyboard accessibility and light/dark tenant themes when adding features. Use [Ghayl agent guidance](../../AGENTS.md) and [development documentation](../../DEVELOPMENT.md).

For container deployment, see [Docker](../../deploy/docker/README.md).
