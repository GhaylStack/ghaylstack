# Development and project generation

Aspire builds PostgreSQL locally. Read the [migration guide](deploy/docker/postgres/README.md) before switching volumes.


Start with the commands in the README. The web and .NET Playwright versions match. Follow the [test setup](#checks) below for a source checkout. The application targets .NET 11, EF Core 11, Aspire 17.0.1 and Finbuckle 10.2.0. Keep NuGet and npm versions aligned with the project files and the checked-in npm locks. Install the platform's ASP.NET development certificate using `dotnet dev-certs https --trust` where supported. Keep local keys in user secrets, environment variables, or the ignored development override in the API project.

## Windows startup and production HTTPS

Run `run-local.cmd` or `.\\run-local.ps1` from the repository root to inspect prerequisites, locate Docker Desktop on PATH, verify its daemon, conditionally `npm ci` both web apps and launch the actual `GhaylStack.AppHost` HTTPS profile. `-CheckOnly` validates without starting, `-TrustDevCertificate` opts in to trusting local certificates, and `-WebHttps` enables the optional encrypted-PFX Vite HTTPS endpoints. Local RustFS signed HTTP uploads may be blocked as mixed content in this mode. See [Windows onboarding](docs/WINDOWS-LOCAL.md).

For real domains use [Caddy production HTTPS](docs/DEPLOY-HTTPS.md) and the Compose overlay `deploy/docker/docker-compose.https.yml`; the API already supports trusted forwarded headers. Production app/S3 host ports are loopback-only by default to prevent bypassing Caddy.

## The g command

Install the .NET 11 SDK, Git, Node.js with npm and Docker. Check for a shell alias named `g` before installing. The CLI does not modify shell profiles.

```sh
dotnet tool install --global GhaylStack.CLI
g doctor
g new MyCompany
```

Use `g new` for interactive choices. A named project uses both React clients and Aspire by default. The optional `--mobile` client is experimental. Use `--skip-install` to defer npm installation and `--git false` to skip repository initialization. Follow the generated README to start the application.

To test local packages, pack both projects into one directory and run `bash src/Tools/CLI/smoke.sh /absolute/path/to/packages`.

## Local CLI

These CLI and packaging commands apply to the starter kit repository. Generated applications omit the CLI and package project. Build the kit source and install the template from your own local package. The CLI accepts an output directory and can add the mobile app. Use a new directory for each run.

```sh
dotnet build src/GhaylStack.slnx -c Release
dotnet pack templates/GhaylStack.NET.StarterKit.csproj -c Release -o ./nupkgs
dotnet new install ./nupkgs/GhaylStack.NET.StarterKit.1.0.2.nupkg
dotnet src/Tools/CLI/bin/Release/net11.0/GhaylStack.CLI.dll new SampleDesk --output ../SampleDesk --mobile --non-interactive --skip-install --git false
```

Omit `--mobile` for the web and backend project. From the output directory use its README with its own solution and AppHost names. Install both web apps with npm ci. Mobile development requires the Expo-compatible Android SDK and emulator or Apple's supported Mac toolchain. See the mobile README.

The CLI portable PDB includes its C# sources, so it can be debugged from a local checkout without a Git remote. The .NET SDK supplies Source Link for supported Git hosts.

## Checks

Start Docker in Linux container mode. From the repository root, use Node.js 22.13+ and the .NET SDK selected by `global.json`.

```sh
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
node src/Tools/check-dev.mjs --install-chromium
dotnet test src/GhaylStack.slnx -c Release
```

The check verifies .NET, Node.js, Docker and the two web toolchains. It launches the headless shell for UI tests and creates an in-memory PDF in the full sandboxed Chromium browser used for reports. The shell alone cannot run invoice tests. Repeat `node src/Tools/check-dev.mjs` for a check without downloads. Use `--skip-docker` only for checks that exclude integration tests. A failed check exits with status 1.

For backend-only development, install the browser directly from the built API instead of installing the web dependencies.

```sh
dotnet build src/Host/GhaylStack.Api -c Release
pwsh src/Host/GhaylStack.Api/bin/Release/net11.0/playwright.ps1 install chromium
dotnet test src/Tests/Billing.Tests -c Release
```

On Linux, see [PDF deployment](docs/PDF-DEPLOYMENT.md) for OS dependencies and Chromium sandbox requirements. If Windows cannot find `tsc` or `eslint` after a successful install, check whether the terminal PATH exceeds the 8,191-character limit of `cmd.exe`. Try a fresh terminal with a shorter PATH.

In each web app run `npm run build`, `npm run lint` and `npm run test:e2e`. In the mobile app run `npm ci`, `npm test`, `npm run typecheck` and `npm run lint`.

The API uses independent tenant and permission checks. DbMigrator owns migrations and seeding. Keep module references behind Contracts. Use synthetic data when reproducing issues and check tenant boundaries before submitting a change.

AppHost uses the HTTPS launch profile for both React API proxies. Read the allocated RustFS and Mailpit endpoints in Aspire. To enable pgAdmin on port 5050 for a local Development run, set `DevelopmentTools__PgAdmin=true`. Valkey runs by default. Both administration tools are off by default and excluded in Production and publish mode. To start the optional RedisInsight UI on port 5540, set the AppHost environment variable `DevelopmentTools__RedisInsight=true` after reviewing its terms. If those ports are occupied, map just the host ports in your local AppHost, leaving the resource target ports unchanged.

## Mobile development

Generate with the mobile option to include the Expo app. From clients/mobile run npm ci, set EXPO_PUBLIC_API_URL to the development API origin and run npm start. The included mobile README describes emulator networking, native builds and device prerequisites.

## Testing the delivered database image

Set `GN_TEST_POSTGRES_IMAGE` as described in the database guide to test the local build. The default test image is postgres:18.7-alpine.

For native PDF rendering, install the matching Chromium locally with the Playwright script in the built API output. To isolate the browser, set `PLAYWRIGHT_BROWSERS_PATH` to the same dedicated absolute directory when installing it and when running the API or tests. Use `PLAYWRIGHT_SKIP_BROWSER_GC=1` if your machine also has Playwright browsers for other projects.

## AI agent development kit (source and generated projects)

The source repository has a canonical agent guide in AGENTS.md, with dedicated .agents/rules/, .agents/skills/ and .agents/workflows/. CLAUDE.md and GEMINI.md point to the same instructions. These playbooks organize work; they do not automatically run multiple AI agents.

For **the next package release**, the .NET project template defaults to including these guidance files. To opt out with a locally packed template, pass --agents false to dotnet new ghaylstack. The existing NuGet.org v1.0.2 artifact remains unchanged; do not claim that it includes this new kit.

Any edit to the agent guidance that is intended for future generated users must be reviewed for outdated source paths and reflected in templates/content-files.txt via python templates/manifest.py. Keep sensitive or maintainer-only .github settings out of generated outputs.

## Create an independent application

Run these commands from a clean checkout or extracted source archive. Use an empty output directory. The short name ghayl remains an alias.

```sh
dotnet pack templates/GhaylStack.NET.StarterKit.csproj -o ./nupkgs
dotnet new install ./nupkgs/GhaylStack.NET.StarterKit.1.0.2.nupkg
dotnet new ghaylstack -n MyCompany -o ../MyCompany
```

Follow the generated README. Use --mobile true to include Expo or --frontend false --aspire false for a backend-only solution. Review application IDs, signing, contact details and branding before shipping. Retain third-party notices. Maintainers should stage intended source changes, run `python templates/manifest.py` and review the allowlist before packing.

## Troubleshooting

Check Docker Linux mode, registry access and available disk space if a container fails. Inspect the migrator and seed logs in Aspire before diagnosing a waiting API. Use a distinct LocalResources__Prefix for a separate dataset. Stop competing development servers on ports 5173 and 5174. Trust the local development certificate if the browser rejects HTTPS. Install Chromium with the Playwright script from the same Release build when PDF rendering fails. Mailpit captures development mail locally.

## إنشاء مشروع مستقل

نفّذ أوامر الحزمة أعلاه ثم اتبع ملف README في المشروع الناتج. لإضافة الهاتف استخدم الخيار `--mobile true`. عند تعذّر الإقلاع، راجع سجلات الترحيل وتهيئة البيانات في Aspire وتأكد من تشغيل Docker وتوفر منافذ الواجهات. تظهر منافذ التخزين والبريد المحلي في لوحة Aspire. استخدم بادئة مستقلة لكل مجموعة بيانات واحتفظ بنسخة احتياطية قبل النقل.

Publication jobs require explicit repository variables ENABLE_DEV_CONTAINER_PUBLISH or ENABLE_RELEASE_PUBLISH set to true. Leave both unset during validation. Normal build and test jobs remain enabled.
