# التشغيل المحلي

[English](quickstart.md) · [واجهة المشروع](../README.ar.md)

## ١. جهّز الأدوات

استخدم Git وPowerShell 7 وDocker بحاويات Linux/amd64 وSDK ‏.NET 10 المتوافق مع [global.json](../global.json). يحتاج عميل الويب إلى Node.js وnpm؛ يقبل ملف العميل Node ‏20.19 ضمن السلسلة 20 أو 22.13 فأحدث. اختر إصدار LTS متوافقًا. نفّذ أوامر البناء من جذر المستودع. عند الحاجة وثّق شهادة HTTPS المحلية على نظام يدعم ذلك بواسطة `dotnet dev-certs https --trust`.

## ٢. اختر مصدر PostgreSQL

**للمعاينة المطابقة:** أحضر الملف `postgres-verified-18.7-linux-amd64.tar` من مرفقات النسخة المعتمدة لدى الموزّع. من مجلد الأرشيف، تحقّق من بصمته ثم حمّل الصورة. على Windows استخدم `Get-FileHash -Algorithm SHA256` وقارن مع القيمة أدناه قبل تنفيذ أمر Docker.

```
echo "146f38ea3c6ea62b4ba4c90a17a194ca2cf3293c3d57af5a3736676213356f35  postgres-verified-18.7-linux-amd64.tar" | sha256sum -c -
docker load --input postgres-verified-18.7-linux-amd64.tar
docker run --rm --pull never --entrypoint postgres local/postgres-verified@sha256:98dfcbe1fee2f797d93d7bdd67ed576f7fdaa26aca06aa1f926f9a5c59388e52 --version
```

**عند توفر المصدر وحده:** فعّل بناء PostgreSQL محليًا في جلسة التطوير، قبل تشغيل AppHost. في PowerShell نفّذ `$env:DevelopmentTools__BuildPostgres = 'true'`، أو في Bash نفّذ `export DevelopmentTools__BuildPostgres=true`. قد تختلف بصمة صورة البناء المحلي عن صورة المعاينة المفحوصة. استخدم وحدة بيانات جديدة، وارجع إلى [دليل الترحيل](../deploy/docker/postgres/README.md) لأي قاعدة موجودة.

## ٣. ابنِ وشغّل

```
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet build src/GhaylStack.slnx -c Release
pwsh src/Host/GhaylStack.Api/bin/Release/net10.0/playwright.ps1 install chromium
dotnet run --project src/Host/GhaylStack.AppHost -c Release --launch-profile https
```

إذا كان PDF مطلوبًا على Linux، ثبّت متطلبات النظام مع Chromium بإضافة `--with-deps` إلى أمر التثبيت قبل `chromium`. استخدم حسابًا غير جذري مع دعم العزل. خدمات PostgreSQL وValkey وRustFS جزء من تشغيل AppHost.

## ٤. تحقّق من أول جلسة

انتظر اكتمال ترحيل القاعدة وبذر بيانات التطوير وبدء API. افتح **Admin** على المنفذ `5173` أو **Dashboard** على `5174` من عناوين الخدمات التي يعرضها AppHost. اختر حساب العرض في بيئة التطوير. قارن هوية مؤسستين بفتح جلسة منفصلة لكل منهما. إذا لم تبدأ القاعدة، راجع تحميل الصورة المحلية أو خيار البناء. إذا شُغلت الواجهة وتعذّر الدخول، تحقّق من اكتمال الترحيل وجاهزية API أولًا.

## ٥. أوقف التجربة

أوقف AppHost باستخدام `Ctrl+C` في الطرفية التي شغّلته. احتفظ بوحدة بيانات PostgreSQL إذا أردت استئناف التجربة. أدوات pgAdmin وRedisInsight اختيارية في وضع التطوير. راجع [القيود المعروفة](../KNOWN-LIMITATIONS.md) لتوليد PDF على Fargate وقبول iOS والإشعارات عند إغلاق التطبيق.
