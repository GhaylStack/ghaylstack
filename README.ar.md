![GhaylStack · غَيْل — Enterprise applications with .NET](branding/showcase/header.svg)

[English](README.md) · [دليل التطوير والاختبارات](DEVELOPMENT.md) · [تطبيق الهاتف](clients/mobile/README.md) · [حدود الدعم](KNOWN-LIMITATIONS.md)

**غَيْل** منصة عُمانية لبناء أنظمة مؤسسية متعددة اللغات باستخدام ‎.NET 10‎ وReact وPostgreSQL. ابدأ بهيكل المؤسسة وصلاحياتها ومسارات الموافقة، ثم أضف قواعد العمل التي تميّز نظامك.

![الهوية المؤسسية والمظهر باللغتين العربية والإنجليزية](branding/showcase/tour.svg)

[الهوية الداكنة](branding/showcase/brand-dark.webp) · [الهوية الفاتحة](branding/showcase/brand-light.webp) · [الإنجليزية](branding/showcase/dash-en.webp) · [العربية](branding/showcase/dash-ar.webp)

## من إدارة المنصة إلى الهاتف

<table>
<tr><td width="73%" valign="top"><strong>إدارة المنصة</strong><br>نظرة عامة على المؤسسات والمستخدمين والصلاحيات.</td><td width="27%" valign="top"><strong>Android</strong><br>التذاكر والملفات والإشعارات.</td></tr>
<tr><td valign="top"><a href="branding/showcase/operator-ar.webp"><img width="100%" src="branding/showcase/operator-ar.webp" alt="Arabic operator overview"></a></td><td valign="top"><a href="branding/showcase/android-poster.webp"><img width="100%" src="branding/showcase/android-poster.webp" alt="Android demo workspace"></a></td></tr>
</table>

## جولة في غَيْل

| الواجهة | الاستخدام |
| --- | --- |
| إدارة المنصة (Admin) | إدارة المؤسسات وإعدادات المنصة وصلاحيات الوصول |
| لوحة المؤسسة (Dashboard) | تنظيم الوحدات وتفويض الصلاحيات ومتابعة الموافقات والتذاكر ومهل الخدمة والتصعيد |
| الخدمات المشتركة | الملفات والمحادثات والإشعارات والتدقيق والفوترة والكتالوج والتقارير |
| الهاتف الاختياري | الوصول إلى خدمات المؤسسة من الهاتف وفق إعدادات التطبيق |

تدعم واجهتا الويب العربية من اليمين إلى اليسار، والإنجليزية والبرتغالية. ويمكن تخصيص الهوية البصرية لكل مؤسسة.

## التشغيل المحلي

1. ثبّت Git وحزمة تطوير ‎.NET 10‎ المطابقة لملف [global.json](global.json) وPowerShell 7 وDocker بحاويات Linux وإصدارًا مدعومًا طويل الأجل من Node.js بدءًا من 22.13 مع npm. اعتمد شهادة التطوير المحلية عند الحاجة.
2. شغّل Docker واتبع [دليل PostgreSQL](deploy/docker/postgres/README.md) للتحقق من أرشيف صورة Linux/amd64 وتحميلها. للبناء المحلي يمكنك ضبط متغير البيئة `DevelopmentTools__BuildPostgres=true` في AppHost. إذا كانت لديك بيانات سابقة، راجع خطوات الترحيل أولًا.
3. نفّذ الأوامر التالية من جذر المستودع.

```sh
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet build src/GhaylStack.slnx -c Release
pwsh src/Host/GhaylStack.Api/bin/Release/net10.0/playwright.ps1 install chromium
dotnet run --project src/Host/GhaylStack.AppHost -c Release --launch-profile https
```

انتظر اكتمال ترحيل قاعدة البيانات وإضافة بيانات العرض. افتح الروابط التي يعرضها Aspire. المنفذ الافتراضي لإدارة المنصة هو 5173، وللوحة المؤسسة 5174. استخدم الحسابات التجريبية داخل بيئة تطوير معزولة فقط.

**جرّب بنفسك** فتح لوحة مؤسسة تجريبية والتحويل إلى العربية، ثم افتح مؤسسة أخرى في ملف متصفح منفصل وقارن الشعار والألوان. ارجع إلى واجهة إدارة المنصة للاطلاع على أدوات المشغّل.

## بنية التشغيل

```mermaid
flowchart TD
  A[Admin] --> API[ASP.NET Core API]
  D[Dashboard] --> API
  M[Optional mobile client] --> API
  API --> DB[PostgreSQL]
  API --> V[Valkey]
  API --> S[RustFS]
  B[DbMigrator] --> DB
```

ينسّق Aspire تشغيل الخدمات، ويتولى DbMigrator الترحيل وإعداد البيانات. تتحقق واجهة البرمجة من عضوية المؤسسة ومن صلاحيات المستخدم بصورة مستقلة.

## قبل التوزيع

- راجع [توليد مشروع جديد والاختبارات](DEVELOPMENT.md). أضف الخيار `--mobile` لتضمين الهاتف. يتطلب التحقق من iOS بيئة Apple مستقلة.
- لتوليد PDF على Linux، استبدل `install chromium` في أمر التثبيت أعلاه بـ `install --with-deps chromium`، وشغّل المتصفح بحساب غير جذري يدعم العزل. يتضمن Compose ملف seccomp. توليد PDF على AWS Fargate غير مدعوم حاليًا.
- راجع [ترخيص MIT](LICENSE) و[حقوق المكونات الخارجية](THIRD-PARTY-NOTICES.md) و[دليل المساهمة](CONTRIBUTING.md) و[الإبلاغ الخاص عن المشكلات الأمنية](SECURITY.md).
