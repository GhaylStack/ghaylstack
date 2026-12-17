# GhaylStack CLI

Create an enterprise application with **g**. Install the .NET 11 SDK first. For the default web project, install Node.js with npm, Git and Docker.

```sh
dotnet tool install --global GhaylStack.CLI --version 1.1.0
dotnet new install GhaylStack.NET.StarterKit@1.1.0
g new MyCompany
```

The first run installs the project template from NuGet if needed. After `g new FMS`, launch it from the same directory with `g run FMS`. On Windows, this invokes the generated launcher, including Docker and port checks. Existing v1.0.2 installations do not yet have `g run`; use the generated `run-local.cmd` with that version. The default project includes Aspire and both React web applications. Run `g new` without a name for interactive choices.

| Command | Purpose |
| --- | --- |
| `g run FMS` | Run an app from the directory containing FMS (or pass an absolute path) |
| `g run FMS --dry-run` | Resolve the path and show how it would start without launching anything |
| `g doctor` | Check local tools |
| `g info` | Show versions |
| `g new MyApi --no-frontend --no-aspire` | Generate a backend project |
| `g new MyApp --mobile` | Include the optional mobile client |
| `g new MyApp --dry-run` | Preview the options |
| `g update` | Update the tool and template |

An earlier Android APK was tested on an x86_64 emulator. The release checks passed 13 mobile tests, started Expo and exported Android and iOS bundles. At revision `e964163`, the [iOS Simulator check](https://github.com/GhaylStack/ghaylstack/actions/runs/48620265445/job/149441579681) reached the English sign-in screen. Authenticated iOS workflows and physical devices still need verification.

Run only trusted projects. Quote paths with spaces. On Linux, install Docker Engine and prepare the web clients with npm before starting Aspire. Projects generated without Aspire require separately configured services and migrations. See `docs/WINDOWS-LOCAL.md` in the source for both launch paths.

Set `GHAYL_NO_UPDATE_CHECK=1` to skip the optional version lookup after creation. Template installation still uses configured NuGet sources when needed.

Each new project keeps its development signing key in the API's ignored `appsettings.Development.local.json`. Keep that file and `deploy/docker/.env` private. When cloning a generated repository, provision fresh development credentials locally. Rotate any real keys that entered an older repository's history.

يحفظ كل مشروع جديد مفتاح توقيع التطوير في ملف محلي تستثنيه Git. احمِ هذا الملف وملف `.env`، وأنشئ مفاتيح محلية عند استنساخ المشروع. استبدل أي مفتاح سبق إدراجه في سجل المستودع.

لتشغيل مشروع موثوق من المجلد الأب، استخدم `g run MyCompany`. أضف `--dry-run` لمعاينة أمر التشغيل. راجع دليل التشغيل في المشروع لإعداد المحرك المحلي وواجهات الويب.

If your shell already assigns `g` to another command, invoke the installed executable by its full path. The installer does not change shell aliases.

[Documentation](https://ghaylstack.github.io/?lang=en#docs) · [دليل غَيْل بالعربية](https://ghaylstack.github.io/?lang=ar#docs)
