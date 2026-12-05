# GhaylStack Dashboard

The organization-facing portal for tickets, workflows, collaboration, files and reports. Built with React, TypeScript, Vite and Tailwind CSS. Supports Arabic and English, RTL navigation and per-tenant light/dark themes.

## Start locally

Install Node.js and npm, and start the GhaylStack API. From the repository root:

```bash
npm ci --prefix clients/dashboard
npm run dev --prefix clients/dashboard
```

Dashboard opens at `http://localhost:5174`. To start the full stack with database, cache and object storage:

```bash
dotnet run --project src/Host/GhaylStack.AppHost --launch-profile https
```

## Useful commands

```bash
npm run build --prefix clients/dashboard
npm run lint --prefix clients/dashboard
npm run test:e2e --prefix clients/dashboard
```

Playwright browser tests use mocked API responses; see GitHub Actions for backend integration evidence.

## Configuration

The web app reads the configured API origin at runtime. For a published deployment set `GHAYL_API_URL`, `GHAYL_DASHBOARD_URL` and related options in the [Docker deployment guide](../../deploy/docker/README.md). Tenant scope and permissions must be enforced by the API.

[Documentation](https://ghaylstack.github.io/?lang=en#docs) · [الدليل العربي](https://ghaylstack.github.io/?lang=ar#docs)
