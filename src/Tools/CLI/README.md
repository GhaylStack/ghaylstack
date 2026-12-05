# GhaylStack CLI

Create an enterprise application with **g**. Install the .NET 11 SDK first. For the default web project, install Node.js with npm, Git and Docker.

```sh
dotnet tool install --global GhaylStack.CLI
g new MyCompany
```

The first run installs the project template from NuGet if needed. After `g new FMS`, launch it from the same directory with `g run FMS`. On Windows, this invokes the generated launcher, including Docker and port checks. Existing v1.0.2 installations do not yet have `g run`; use the generated `run-local.cmd` until a CLI update is published. The default project includes Aspire and both React web applications. Run `g new` without a name for interactive choices.

| Command | Purpose |
| --- | --- |
| `g run FMS` | Run an app from the directory containing FMS (or pass an absolute path) |
| `g run FMS --dry-run` | Resolve the path and show how it would start without launching anything |
| `g doctor` | Check local tools |
| `g info` | Show versions |
| `g new MyApi --no-frontend --no-aspire` | Generate a backend project |
| `g new MyApp --mobile` | Include the experimental mobile client |
| `g new MyApp --dry-run` | Preview the options |
| `g update` | Update the tool and template |

An earlier Android APK was tested on an x86_64 emulator. The release checks passed 13 mobile tests, started Expo and exported Android and iOS bundles. Physical devices and the iOS simulator remain unverified.

If your shell already assigns `g` to another command, invoke the installed executable by its full path. The installer does not change shell aliases.

[Documentation](https://ghaylstack.github.io/?lang=en#docs) · [دليل غَيْل بالعربية](https://ghaylstack.github.io/?lang=ar#docs)
