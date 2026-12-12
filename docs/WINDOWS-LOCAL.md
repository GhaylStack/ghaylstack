# Windows one-command start | تشغيل غَيْل محليًا

**Development only / للتطوير فقط**. Never expose demo users or developer certificates publicly.

## First launch | التشغيل لأول مرة

من المجلد الذي يحتوي على `run-local.cmd`، افتح PowerShell وشغّل محرك Docker بوضع حاويات Linux. نفّذ الأمر التالي مرة واحدة. يفحص المشغّل الأدوات، وينتظر المحرّك حتى دقيقتين، ويثبّت تبعيات الواجهات عند الحاجة ثم يشغّل المشروع.

Start Docker in Linux container mode. Open PowerShell in the directory containing `run-local.cmd` and run this command from a trusted project with Aspire.

```powershell
.\run-local.cmd -Recover
```

1. انتظر اكتمال تهيئة قاعدة البيانات والبيانات التجريبية في Aspire. افتح [لوحة الإدارة](http://localhost:5173) لإدارة الجهات أو [لوحة المؤسسة](http://localhost:5174) لتجربة العمل اليومي.
2. من قائمة الحسابات التجريبية اختر `root` للإدارة أو `acme` للمؤسسة. أوقف التشغيل بالضغط على `Ctrl+C` في نافذة المشغّل.

Wait for database migration and demo seeding in Aspire. Open [Admin](http://localhost:5173) for the `root` operator or [Dashboard](http://localhost:5174) for the `acme` workspace and use the development account picker. Press `Ctrl+C` in the launcher to stop.

Use `.\run-local.cmd -Recover -CheckOnly` to check prerequisites without installing packages or starting services. The normal Docker probe times out after 15 seconds. Recovery retries for up to two minutes and leaves Docker startup and context selection to you. With web clients and a PATH of at least 7,500 characters, recovery uses a short tool search path for this launch. If you need custom tools, use a shorter shell PATH that includes them and omit `-Recover`.

للفحص فقط دون تثبيت أو تشغيل، أضف `-CheckOnly`. ينتظر الفحص العادي ١٥ ثانية، ويعيد وضع الاستعادة المحاولة حتى دقيقتين. لا يُشغّل Docker تلقائيًا ولا يغيّر إعداداته. عند طول مسار الأدوات يختصره مؤقتًا لهذا التشغيل دون تعديل إعدادات ويندوز. إذا احتجت أدوات إضافية فاستعمل مسارًا مختصرًا من اختيارك وشغّل المشروع دون `-Recover`.

## Start | التشغيل

If `g --help` lists `run`, preview and start a trusted project from its parent folder. Without Aspire this starts only the API. Configure its services and run DbMigrator first.

إذا ظهر أمر `run` في مساعدة الأداة، يمكنك معاينة مسار المشروع وتشغيله من المجلد الأب. إذا استبعدت Aspire فجهّز الخدمات وقاعدة البيانات أولًا.

```powershell
cd "$HOME\Projects"
g run "FMS" --dry-run
g run "FMS"
```

With CLI 1.0.2, use the generated Aspire project's Windows launcher:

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

Install the **.NET 11 SDK**, PowerShell 5.1+ and a Docker CLI connected to a local Linux container engine. Web clients also need Node.js (22.13+ LTS recommended, or 20.19+) and npm. Allow first-time downloads of npm, NuGet and Docker images. Docker Desktop in Linux mode is optional. Check its [license](https://docs.docker.com/subscription-billing/desktop-license/) for your organization. Government and qualifying large organizations need a subscription for Desktop.

يتطلب التشغيل على ويندوز ‎.NET 11 SDK وPowerShell ومحرك حاويات Linux محليًا. تحتاج واجهات الويب أيضًا إلى Node.js وnpm. تحقّق من ترخيص Docker Desktop لمؤسستك. يمكنك استخدام Docker Engine مباشرة على Linux دون اشتراك Desktop.

The launcher checks tool versions, searches for the Docker CLI, verifies the server OS with `docker version`, and calls `npm ci` when a frontend install is missing or its lock file changed. It then runs the AppHost.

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
| Aspire HTTP | http://localhost:15036 | Also bound by the default HTTPS profile |

The `-WebHttps` switch changes the two Vite URLs to `https://localhost:5173` and `https://localhost:5174`. Aspire may ask for the local dashboard token shown in its terminal. RustFS and Mailpit receive dynamic local URLs shown in Aspire.

**Demo credentials are for isolated development only.** Wait for the demo seeder to finish. In Admin, select tenant `root` and sign in as `admin@root.com`. In Dashboard, use tenant `acme` and `admin@acme.com`. Both use the development password assigned to `Seed__DemoPassword` in the generated `AppHost.cs`. The demo seeder replaces the initial root password from the migration step. You can also use the development account picker. Keep demo accounts and credentials out of production.

بعد اكتمال إعداد البيانات التجريبية، استخدم حساب الجهة `root` في لوحة الإدارة أو حساب الجهة `acme` في لوحة المؤسسة. يضبط مُهيّئ البيانات كلمة المرور التجريبية للحسابين وفق قيمة `Seed__DemoPassword` في ملف `AppHost.cs`، ويستبدل بذلك كلمة المرور الأولية لحساب الإدارة. هذه الحسابات مخصصة للتطوير المحلي المعزول فقط.

## Troubleshooting | حل المشكلات

| Error / المشكلة | Fix / الحل |
| --- | --- |
| `docker executable file not found in %PATH%` | Check your Docker CLI installation and PATH. The launcher also searches standard Docker Desktop installation paths. |
| `failed to start Docker command 'Version'` | Docker may be installed but its daemon stopped. Start Docker Desktop, select Linux containers, verify `docker info`. |
| `npm ci` failure | Check npm/network/Node and retry `.\run-local.ps1 -ForceNpmInstall`. |
| Certificate warning | `dotnet dev-certs https --check --trust`, then `.\run-local.ps1 -TrustDevCertificate`. Restart browser if required. |
| Port occupied | The launcher checks the API, AppHost and included web ports. Inspect the reported PID with `Get-Process -Id 1234`. Stop only a confirmed conflicting application, then retry. |
| Page won't load | The default Vite pages are **HTTP**, Aspire/API **HTTPS**. `-WebHttps` makes Vite HTTPS. Check logs and real API link in Aspire. |
| API waits for dependencies | Inspect PostgreSQL, DbMigrator and demo-seeder resources and Docker storage/network. |
| Browser blocks file upload in HTTPS dev mode | RustFS URL may be HTTP (mixed content); run the full Caddy HTTPS deployment for end-to-end TLS. |

### When both web clients fail to find Vite | تعذّر العثور على Vite

If both installs succeeded, compare `npm.cmd run dev -- --version` in each client before and after the change below. npm prepends tool directories. On Windows this can take a long inherited PATH beyond the 8,191-character command processor limit. In the observed case 8,024 characters became 8,261. A fresh PowerShell session with a short PATH resolved both clients. Keep any extra directories required by your own providers. Close the shell to restore the previous environment.

إذا نجح تثبيت التبعيات وتعذّر تشغيل الواجهتين، قارن نتيجة أمر التحقق أعلاه داخل مجلد كل واجهة قبل تقصير المسار وبعده. يضيف npm مجلدات قد تتجاوز حد مفسّر أوامر Windows. افتح جلسة PowerShell جديدة واحتفظ بمجلدات الأدوات الإضافية اللازمة لمشروعك. أغلق الجلسة لاستعادة البيئة السابقة.

```powershell
$tools = 'dotnet.exe','node.exe','npm.cmd','docker.exe','git.exe','powershell.exe'
$dirs = @($tools | ForEach-Object { Split-Path (Get-Command $_ -ErrorAction Stop).Source })
$aspire = Get-Command aspire -CommandType Application -ErrorAction SilentlyContinue
if ($aspire) { $dirs += Split-Path $aspire.Source }
$dirs += $env:SystemRoot,"$env:SystemRoot\System32","$env:SystemRoot\System32\Wbem"
$env:Path = ($dirs | Select-Object -Unique) -join ';'
```

If the DCP dependency check itself times out under load, verify Docker and available ports first. For the same shell, try the bounded settings below and repeat the normal start command from the project root. Check the migrator, seed, API and both web clients individually in Aspire. Keep TLS and dependency checks enabled.

إذا انتهت مهلة فحص تبعيات DCP تحت الحمل، تحقّق أولًا من Docker والمنافذ. جرّب الإعدادات المحدودة التالية في الجلسة نفسها وأعد التشغيل المعتاد من جذر المشروع. راجع الترحيل والبيانات الأولية والخادم والواجهتين في Aspire. أبقِ فحوص الشهادات والتبعيات مفعّلة.

```powershell
$env:DOTNET_PROCESSOR_COUNT = '2'
$env:MSBUILDDISABLENODEREUSE = '1'
$env:ASPIRE_CONTAINER_RUNTIME = 'docker'
$env:ASPIRE_DEPENDENCY_CHECK_TIMEOUT = '240'
$env:Dcp__DependencyCheckTimeout = '240'
```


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

Stop the AppHost with Ctrl+C. When using `g run`, allow up to 30 seconds for the launcher to exit. If it is still running, the CLI stops that launcher and its attached process tree. Check Aspire and Docker for persistent resources. Back up volumes before removing them.

للإيقاف اضغط Ctrl+C. يمنح `g run` المشغّل 30 ثانية للخروج، ثم يوقفه والعمليات التابعة له إن بقي قيد التشغيل. تحقّق من الموارد الدائمة في Docker واحتفظ بنسخة احتياطية قبل إزالة أي وحدة تخزين.

## Native Linux Docker Engine | التشغيل على Linux

Use the .NET 11 SDK and a local Docker Engine with Linux containers. Install the Compose plugin for Compose deployments. From an Aspire project root, use the commands below. Skip both npm commands for a backend-only project. Check your browser's development certificate trust before signing in. Trust a certificate only after reviewing it under your local policy.

على Linux شغّل الأوامر التالية من مجلد مشروع Aspire بعد تثبيت أدوات التطوير والمحرك المحلي. تجاوز أمري npm إذا استبعدت الواجهات. راجع شهادة التطوير قبل تسجيل الدخول. لم نتحقق بعد من تشغيل محرك مستقل داخل WSL2.

Select Docker for this shell, especially on hosts that also have rootless Podman installed. Automatic runtime discovery can start a persistent Podman namespace helper that outlives the AppHost. Leave an existing shared helper alone.

حدّد Docker في جلسة الطرفية الحالية، خصوصًا عند وجود Podman أيضًا. قد يبدأ الاكتشاف التلقائي عملية تابعة لـ Podman تستمر بعد إغلاق التطبيق. اترك أي عملية مشتركة قائمة دون تغيير.

```sh
export ASPIRE_CONTAINER_RUNTIME=docker
docker info --format '{{.OSType}}'
docker compose version
dotnet dev-certs https --check
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet run --project src/Host/GhaylStack.AppHost --launch-profile https
```

Use the actual AppHost folder name in a generated project. A CLI build with `g run` can select the same AppHost automatically. Install `ss` (iproute2) to see listener details when permitted. Stop with Ctrl+C. A standalone Engine inside WSL2 still needs separate end-to-end verification.
