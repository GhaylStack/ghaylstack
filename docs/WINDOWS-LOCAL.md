# Windows one-command start | تشغيل غَيْل محليًا

**Development only / للتطوير فقط**. Never expose demo users or developer certificates publicly.

## Start | التشغيل

For a project created using `g new FMS`, the CLI's next release will support running it directly from its containing folder:

```powershell
cd "$HOME\Projects"
g run FMS
```

Until that version is published, use the current generated project's existing Windows launcher:

```powershell
cd "$HOME\Projects\FMS"
.\run-local.cmd
```

Open PowerShell at the source checkout or generated application's root:

```powershell
.\run-local.ps1
.\run-local.ps1 -CheckOnly
.\run-local.ps1 -TrustDevCertificate
.\run-local.ps1 -ForceNpmInstall
.\run-local.ps1 -WebHttps -TrustDevCertificate
```

From CMD use `run-local.cmd` or `run-local.cmd -WebHttps -TrustDevCertificate`.

Install **.NET 11 SDK**, Node.js (22.13+ LTS recommended, or 20.19+) with npm, Docker Desktop running **Linux containers**, and PowerShell 5.1+. Allow first-time downloads of npm, NuGet and Docker images.

The launcher checks tool versions, fixes the Docker CLI PATH for **this process only**, verifies the Docker daemon with `docker info`, and calls `npm ci` only when a frontend's installed dependency lock hash differs or its install is missing. It then runs:

```powershell
dotnet run --project src/Host/GhaylStack.AppHost --launch-profile https
```

يفحص المشغّل المتطلبات ومسار Docker والمحرك، ويثبّت التبعيات عند الحاجة، ثم يشغّل Aspire. خيار `-CheckOnly` لا يشغّل التطبيق أو يثبت شيئًا.

The certificate trust prompt is **opt-in**, using `-TrustDevCertificate` (equivalent to `dotnet dev-certs https --trust`). HTTPS web mode stores an **encrypted** developer PFX under `%LOCALAPPDATA%\GhaylStack\dev-certs`; its random encryption password exists only in the child process environment, never in Git. Note: development RustFS presigned URLs may still be HTTP; browsers can block file uploads as mixed content in `-WebHttps` mode. For complete HTTPS including S3, use the production Caddy overlay.

## Default URLs | روابط الدخول

| Surface | URL | Purpose |
| --- | --- | --- |
| Aspire | https://localhost:15888 | Resource logs and actual API endpoints |
| Admin | http://localhost:5173 | Platform operators and tenant management |
| Dashboard | http://localhost:5174 | Organization workspace and workflows |
| API | Usually https://localhost:7030 | Check the actual URL in Aspire |
| Aspire HTTP profile | http://localhost:15036 | Alternate profile only |

The `-WebHttps` switch changes the two Vite URLs to `https://localhost:5173` and `https://localhost:5174`. Aspire may ask for the local dashboard token shown in its terminal. RustFS and Mailpit receive dynamic local URLs shown in Aspire.

**Demo credentials are for isolated development only.** The root Admin account is `admin@root.com` with seed password `123Pa$$word!`. The development account picker provides Acme and Globex examples. Production uses a distinct `SEED_ADMIN_PASSWORD` and must not retain demo credentials.

## Troubleshooting | حل المشكلات

| Error / المشكلة | Fix / الحل |
| --- | --- |
| `docker executable file not found in %PATH%` | Run `run-local.ps1`; it searches standard Docker Desktop Program Files and user-local CLI paths. Install Docker Desktop if absent. |
| `failed to start Docker command 'Version'` | Docker may be installed but its daemon stopped. Start Docker Desktop, select Linux containers, verify `docker info`. |
| `npm ci` failure | Check npm/network/Node and retry `.\run-local.ps1 -ForceNpmInstall`. |
| Certificate warning | `dotnet dev-certs https --check --trust`, then `.\run-local.ps1 -TrustDevCertificate`. Restart browser if required. |
| Aspire or Vite port already in use (e.g. 15888, 15036, 22203) | The Windows launcher checks the HTTPS AppHost profile's configured dashboard, OTLP, MCP, resource-service and web ports before starting. Inspect the reported PID with `Get-CimInstance Win32_Process -Filter "ProcessId = 1234" | Select-Object Name,CommandLine`. Stop only a confirmed conflicting application, then retry. |
| Page won't load | The default Vite pages are **HTTP**, Aspire/API **HTTPS**. `-WebHttps` makes Vite HTTPS. Check logs and real API link in Aspire. |
| API waits for dependencies | Inspect PostgreSQL, DbMigrator and demo-seeder resources and Docker storage/network. |
| Browser blocks file upload in HTTPS dev mode | RustFS URL may be HTTP (mixed content); run the full Caddy HTTPS deployment for end-to-end TLS. |

## Verification commands | أوامر الاختبار

```powershell
dotnet --list-sdks
node --version
npm.cmd --version
docker.exe info
dotnet dev-certs https --check --trust
dotnet build src/GhaylStack.slnx -c Release
npm.cmd run build --prefix clients/admin
npm.cmd run build --prefix clients/dashboard
dotnet test src/GhaylStack.slnx -c Release
```

For frontend browser tests, mobile and PDF dependencies see [DEVELOPMENT.md](../DEVELOPMENT.md). Stop the AppHost with Ctrl+C. Do not delete Docker volumes without a backup.
