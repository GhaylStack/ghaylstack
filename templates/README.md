# GhaylStack

Build enterprise applications in English and Arabic with .NET 11, React and PostgreSQL 18.7. Start with organization permissions, delegated approvals, tickets and service reports. Aspire 17 runs the local services. Stable v1.0.2 covers the server, web applications and template. The optional Expo mobile client is experimental. An earlier Android APK was tested on an x86_64 emulator. Those historical release checks ran 13 mobile tests, started Expo and exported Android and iOS bundles. At revision `e964163`, the [iOS Simulator check](https://github.com/GhaylStack/ghaylstack/actions/runs/48620265445/job/149441579681) reached the English sign-in screen. Authenticated iOS workflows and physical devices still need verification.

## Create an application

Install the .NET 11 SDK. For the default web application, also install Docker with Linux containers and a compatible Node.js LTS with npm.

```sh
dotnet new ghaylstack -n MyCompany -o MyCompany
cd MyCompany
```

For the pinned CLI route, use a fresh user profile. Run `dotnet new install GhaylStack.NET.StarterKit@1.0.2` and verify its version with `dotnet new uninstall`. The CLI can reuse a newer or local template in an existing profile. In a new project directory, install `dotnet tool install --global GhaylStack.CLI --version 1.0.2` and run `g new MyCompany`. On Windows, the generated application's `run-local.cmd` checks prerequisites and starts Aspire. Follow the generated README for database setup and the first sign-in. Use a new directory for each project. Run `dotnet new ghaylstack --help` to see options including `--mobile true`.

The CLI configures project-specific local development secrets. If you create an application directly with `dotnet new`, follow the generated README to configure its own development signing key before running it alongside other projects.

[Quick start](https://ghaylstack.github.io/?lang=en#quick) · [الدليل العربي](https://ghaylstack.github.io/?lang=ar#quick) · [Source](https://github.com/GhaylStack/ghaylstack) · [Platform limitations](https://github.com/GhaylStack/ghaylstack/blob/main/KNOWN-LIMITATIONS.md)

Review deployment settings, licensing notices and device requirements before production use.
