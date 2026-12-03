# Development and project generation

For PostgreSQL, first load the reviewed Linux/amd64 image (or enable `DevelopmentTools__BuildPostgres=true` for a local source build). See [setup and migration](deploy/docker/postgres/README.md).


Start with the [local quickstart](docs/quickstart.md) or its [Arabic edition](docs/quickstart.ar.md). Install PowerShell 7 for the Playwright installer on Windows or Linux. The application targets .NET 10, EF Core 10.0.15, Aspire 13.6.5 and Finbuckle 10.1.6. Keep NuGet and npm versions aligned with the project files and the checked-in npm locks. Install the platform's ASP.NET development certificate using `dotnet dev-certs https --trust` where supported. Keep local keys in user secrets or environment variables.

## Local CLI

These CLI and packaging commands apply to the starter kit repository. Generated applications omit the CLI and package project. Build the kit source and install the template from your own local package. The CLI accepts an output directory and can add the mobile app. Use a new directory for each run.

```sh
dotnet build src/GhaylStack.slnx -c Release
dotnet pack templates/GhaylStack.NET.StarterKit.csproj -c Release -o ./nupkgs
dotnet new install ./nupkgs/GhaylStack.NET.StarterKit.10.0.0.nupkg
dotnet src/Tools/CLI/bin/Release/net10.0/GhaylStack.CLI.dll new SampleDesk --output ../SampleDesk --mobile --non-interactive --skip-install --git false
```

Omit `--mobile` for the web and backend project. From the output directory use its README with its own solution and AppHost names. Install both web apps with npm ci. Mobile development requires the Expo-compatible Android SDK and emulator or Apple's supported Mac toolchain. See the mobile README.

The CLI portable PDB includes its C# sources, so it can be debugged from a local checkout without a Git remote. The .NET SDK supplies Source Link for supported Git hosts.

## Checks

Run `dotnet test src/GhaylStack.slnx -c Release` with Docker running. Install Chromium for backend print tests as described in the README. In each web app run `npm run build`, `npm run lint`, `npx playwright install chromium` and `npx playwright test`. In the mobile app run `npm ci`, `npm test`, `npm run typecheck` and `npm run lint`.

The API uses independent tenant and permission checks. DbMigrator owns migrations and seeding. Keep module references behind Contracts. Use synthetic data when reproducing issues and check tenant boundaries before submitting a change.

AppHost uses the HTTPS launch profile for both React API proxies. Reserve ports 9000 and 9001 for RustFS. To enable pgAdmin on port 5050 for a local Development run, set `DevelopmentTools__PgAdmin=true`. Valkey runs by default. Both administration tools are off by default and excluded in Production and publish mode. To start the optional RedisInsight UI on port 5540, set the AppHost environment variable `DevelopmentTools__RedisInsight=true` after reviewing its terms. If those ports are occupied, map just the host ports in your local AppHost, leaving the resource target ports unchanged.

## Mobile development

Generate with the mobile option to include the Expo app. From clients/mobile run npm ci, set EXPO_PUBLIC_API_URL to the development API origin and run npm start. The included mobile README describes emulator networking, native builds and device prerequisites.
