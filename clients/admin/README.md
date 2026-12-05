# GhaylStack Admin

The operator console for platform administration, user management and tenant management. Built with React, TypeScript, Vite and Tailwind CSS. Supports Arabic and English, RTL navigation and theme customization.

## Start locally

Install Node.js and npm, and start the GhaylStack API. From the repository root:

```bash
npm ci --prefix clients/admin
npm run dev --prefix clients/admin
```

Admin opens at `http://localhost:5173`. To run the entire local platform with PostgreSQL, Valkey and RustFS, use the [Windows launcher](../../docs/WINDOWS-LOCAL.md) or Aspire:

```bash
dotnet run --project src/Host/GhaylStack.AppHost --launch-profile https
```

## Useful commands

```bash
npm run build --prefix clients/admin
npm run lint --prefix clients/admin
npm run test:e2e --prefix clients/admin
```

Playwright tests use mocked API responses for browser interactions. Full backend integration is verified by separate CI suites.

## Configuration

Use the runtime API address supplied by your local deployment, or configure the production `GHAYL_API_URL` with the [Docker deployment guide](../../deploy/docker/README.md). Protect user sessions and enforce permissions in the API; UI route guards are additional navigation controls.

[Documentation](https://ghaylstack.github.io/?lang=en#docs) · [الدليل العربي](https://ghaylstack.github.io/?lang=ar#docs)
