<p align="center"><a href="https://ghaylstack.github.io/?lang=ar"><img width="100%" src="branding/showcase/wadi-ar.jpg" alt="غَيْل · مفتوح المصدر · مصمّم للمؤسسات · .NET 11 · PostgreSQL 18.7"></a></p>

<p align="center">غَيْل منصة مفتوحة المصدر لبناء تطبيقات المؤسسات بالعربية والإنجليزية. خصّص شعار كل مؤسسة وألوانها، وحدّد صلاحيات الأقسام، ونظّم الموافقات، وتابع التذاكر ومواعيد إنجازها.</p>
<p align="center">
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml"><img alt="Backend CI" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml"><img alt="Frontend CI" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml"><img alt="Template Smoke Test" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/windows-consumer.yml"><img alt="Windows acceptance" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/windows-consumer.yml/badge.svg?branch=main"></a>
  <a href="https://www.nuget.org/packages/GhaylStack.CLI/"><img alt="NuGet CLI version" src="https://img.shields.io/nuget/v/GhaylStack.CLI?label=Ghayl%20CLI"></a>
  <a href="https://www.nuget.org/packages/GhaylStack.NET.StarterKit/"><img alt="NuGet StarterKit version" src="https://img.shields.io/nuget/v/GhaylStack.NET.StarterKit?label=StarterKit"></a>
</p>


<p align="center"><a href="https://ghaylstack.github.io/?lang=ar#quick"><img height="42" src="branding/showcase/action-start-ar.png" alt="التشغيل المحلي"></a> &nbsp; <a href="https://ghaylstack.github.io/?lang=ar#docs"><img height="42" src="branding/showcase/action-guide-ar.png" alt="دليل المطوّر"></a> &nbsp; <a href="https://ghaylstack.github.io/?lang=ar#createProject"><img height="42" src="branding/showcase/action-stack-ar.png" alt="أنشئ مشروعك"></a></p>

<p align="center"><a href="README.md">English</a> · <a href="https://ghaylstack.github.io/?lang=ar">الموقع الرسمي</a> · <a href="https://ghaylstack.github.io/?lang=ar#story">جولة في غَيْل</a> · <a href="https://github.com/GhaylStack/ghaylstack/archive/refs/tags/v1.0.2.zip">تنزيل الإصدار 1.0.2</a> · الهاتف تجريبي</p>

<p align="center"><a href="#التشغيل-المحلي">تشغيل المشروع</a>　·　<a href="https://ghaylstack.github.io/?lang=ar#units">الوحدات الـ١٣</a>　·　<a href="https://ghaylstack.github.io/?lang=ar#architecture">بنية النظام</a>　·　<a href="CONTRIBUTING.md">المساهمة</a>　·　<a href="AGENTS.md">دليل الوكلاء</a>　·　<a href=".github/SUPPORT.md">الدعم</a>　·　<a href="https://github.com/GhaylStack/ghaylstack/discussions">المناقشات</a></p>

![واجهة غَيْل بالعربية](branding/showcase/dash-ar.webp)

[الهوية الداكنة](branding/showcase/brand-dark.webp) · [الهوية الفاتحة](branding/showcase/brand-light.webp) · [الإنجليزية](branding/showcase/dash-en.webp) · [العربية](branding/showcase/dash-ar.webp)

## أنشئ مشروعك بأمر g

**الإصدار المستقر 1.0.2:** [أداة غَيْل في NuGet](https://www.nuget.org/packages/GhaylStack.CLI/1.0.2) · [قالب المشاريع في NuGet](https://www.nuget.org/packages/GhaylStack.NET.StarterKit/1.0.2) · [الإصدار وملف SHA-256 على GitHub](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2).

ثبّت **حزمة تطوير ‎.NET 11** و**Node.js مع npm** و**Docker Desktop** في وضع حاويات Linux. ثم أنشئ مشروعك وشغّله على Windows دون تنزيل الحزم يدويًا:

```powershell
dotnet tool install --global GhaylStack.CLI --version 1.0.2
g new MyCompany
cd MyCompany
.\run-local.cmd
```

تثبّت أداة `g` قالب المشاريع المطابق عند الحاجة. إذا كانت الأداة مثبّتة من قبل، حدّثها بالأمر `dotnet tool update --global GhaylStack.CLI --version 1.0.2`. يفحص مشغّل Windows المتطلبات ويثبّت تبعيات الواجهات الناقصة ثم يبدأ Aspire. [دليل Windows](docs/WINDOWS-LOCAL.md) · [نشر HTTPS عبر Caddy](docs/DEPLOY-HTTPS.md).

**لتثبيت القالب وحده:** نفّذ `dotnet new install GhaylStack.NET.StarterKit@1.0.2` ثم `dotnet new ghaylstack -n MyCompany -o MyCompany`.

**بديل دون الاعتماد على NuGet مباشرة:** نزّل ملفّي `.nupkg` من [GitHub Releases](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2)، ثم نفّذ من مجلد التنزيل:

```powershell
dotnet new install ./GhaylStack.NET.StarterKit.1.0.2.nupkg
dotnet tool install --global GhaylStack.CLI --version 1.0.2 --add-source .
```

تثبيت قالب أحدث **لا يحدّث** تلقائيًا المشاريع المنشأة سابقًا؛ راجع التغييرات قبل ترقيتها.

## ما الذي يتضمنه الإصدار 1.0.2؟

يشمل الإصدار المستقر الخادم ولوحتَي الويب وقالب إنشاء المشاريع. تطبيق الهاتف اختياري وتجريبي، وقد اختُبرت نسخة سابقة منه على محاكي Android.

| احتياج الفريق | ما يوفّره غَيْل |
| --- | --- |
| إدارة المؤسسات | عزل البيانات، وهيكل الأقسام، والصلاحيات، والشعار والألوان لكل مؤسسة |
| متابعة الخدمة | الموافقات والتفويضات والتذاكر ومهل الخدمة والتصعيد والتقارير |
| التعاون | المحادثات والملفات والإشعارات |
| العمليات والتكامل | الفوترة والكتالوج وسجل التدقيق وإشعارات الويب (Webhooks) |
| التطوير والتشغيل | قالب مشاريع وأداة سطر أوامر محلية وذاكرة تخزين مؤقت ومهام خلفية |

[الوحدات](src/Modules) · [أداة سطر الأوامر](DEVELOPMENT.md) · [فحوصات GitHub](https://github.com/GhaylStack/ghaylstack/actions)

## نتائج الاختبارات على GitHub

سُجل نجاح **٣٬١١٨ اختبارًا** للإصدار السابق 1.0.1 ([النسخة المختبرة](https://github.com/GhaylStack/ghaylstack/commit/e2710247697f8425a13eaedbea7a0e473847f769))، منها **٦٤١ اختبارًا للويب باستخدام Playwright**. يفتح كل رابط سجل التنفيذ.

| المجموعة | عدد الاختبارات الناجحة |
| --- | ---: |
| [الخادم · اختبارات الوحدة](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766186/job/144576988701) | 1,594 |
| [الخادم · اختبارات التكامل](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766186/job/144576988672) | 870 |
| [لوحة الإدارة · Playwright E2E](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258864) | 262 |
| [لوحة المؤسسة · Playwright E2E](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258933) | 379 |
| [الهاتف · اختبارات آلية](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258887) | 13 |

**[تغطية أسطر الخادم بلغت 89.27%](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766186/job/144583513757)**. غطّت اختبارات الوحدة والتكامل 20,718 سطرًا من أصل 23,209 سطور شملها القياس. الحد الأدنى المعتمد 80%. يقتصر هذا القياس على الخادم.

في تشغيل الإصدار، لم تُتخطَّ أي حالة ضمن المجموعات الخمس، ولم يسجّل Playwright أي اختبار متقلّب النتيجة.

تعمل اختبارات الويب في Chromium وتحاكي ردود واجهة البرمجة. وفي [اختبار مستقل للإصدار 1.0.1](https://github.com/GhaylStack/ghaylstack/actions/runs/47196803229/job/144577064249)، نزّلنا المصدر وأنشأنا مشروعًا وشغّلنا قاعدة بيانات جديدة وتحققنا من تسجيل الدخول إلى اللوحتين عبر الخادم الفعلي. لا يدخل هذا الفحص ضمن اختبارات المتصفح الـ٦٤١.

### ما الذي اختبرناه على الهاتف؟

اختُبرت نسخة سابقة من تطبيق Android على محاكي x86_64. وفي فحوصات الإصدار، نجحت اختبارات الهاتف الـ١٣، وعمل خادم Expo، ونجح تصدير حزم Android وiOS. بقي التحقق على أجهزة فعلية ومحاكي iOS.

شملت تجربة محاكي Android تسجيل الدخول والتحقق بخطوتين، والتبديل بين المؤسسات، والتذاكر والمرفقات، والإشعارات، والمحادثات، واستعادة الاتصال وتسجيل الخروج. أُجريت هذه التجربة قبل بناء الإصدار. ويحتاج وصول الإشعارات عند إغلاق التطبيق إلى اختبار مستقل. [تسجيل تجربة Android](branding/showcase/android.gif) · [سجل اختبارات الهاتف](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258887)


## ما الذي يمكنك تخصيصه في غَيْل؟

<table>
<tr><td width="50%" valign="top"><a href="branding/showcase/modules.ar.md#scope"><img width="100%" src="branding/showcase/scope.svg" alt="الهيكل والصلاحيات"><br><strong>الهيكل والصلاحيات</strong></a><br>حدّد نطاق كل دور داخل الهيكل التنظيمي.</td><td width="50%" valign="top"><a href="branding/showcase/modules.ar.md#approve"><img width="100%" src="branding/showcase/approve.svg" alt="الموافقات والتفويض"><br><strong>الموافقات والتفويض</strong></a><br>حدّد من ينوب عن صاحب القرار أثناء غيابه.</td></tr>
<tr><td width="50%" valign="top"><a href="branding/showcase/modules.ar.md#service"><img width="100%" src="branding/showcase/service.svg" alt="التذاكر ومستويات الخدمة"><br><strong>التذاكر ومستويات الخدمة</strong></a><br>تابع المهل وصعّد التذاكر المتأخرة.</td><td width="50%" valign="top"><a href="branding/showcase/modules.ar.md#reports"><img width="100%" src="branding/showcase/reports.svg" alt="التقارير والتصدير"><br><strong>التقارير والتصدير</strong></a><br>راجع النتائج وصدّر السجلات التشغيلية.</td></tr>
<tr><td width="50%" valign="top"><a href="branding/showcase/modules.ar.md#identity"><img width="100%" src="branding/showcase/identity.svg" alt="هوية المؤسسة"><br><strong>هوية المؤسسة</strong></a><br>خصّص الهوية البصرية لكل مساحة عمل.</td><td width="50%" valign="top"><a href="branding/showcase/modules.ar.md#locale"><img width="100%" src="branding/showcase/locale.svg" alt="اللغات واتجاه العرض"><br><strong>اللغات واتجاه العرض</strong></a><br>ادعم العربية والإنجليزية.</td></tr>
</table>

اختر الوحدات التي يحتاجها مشروعك، ثم خصّص قواعد العمل واربطها بأنظمة مؤسستك. [تقدير جهد التطوير ←](branding/showcase/modules.ar.md)

### رحلة طلب خدمة

![مثال للموافقة والتصعيد](branding/showcase/request.svg)

في هذا المثال التوضيحي يعتمد المفوّض طلب مساحة عمل، ثم يفتح فريق الدعم تذكرة تتجاوز المهلة وتُنجز بعد التصعيد. يحدّد تطبيقك آلية الربط والمواعيد. ويعرض تسجيل أندرويد أدناه التنقّل الفعلي إلى قائمة التذاكر.

<table>
<tr><td width="73%" valign="top"><strong>إدارة المنصة</strong><br>نظرة عامة على المؤسسات والمستخدمين والصلاحيات.</td><td width="27%" valign="top"><strong>Android</strong><br>التذاكر والملفات والإشعارات.</td></tr>
<tr><td valign="top"><a href="branding/showcase/operator-ar.webp"><img width="100%" src="branding/showcase/operator-ar.webp" alt="Arabic operator overview"></a></td><td valign="top"><a href="branding/showcase/android-poster.webp"><picture><source media="(prefers-reduced-motion: reduce)" srcset="branding/showcase/android-poster.webp"><img width="100%" src="branding/showcase/android.gif" alt="Android recording · Home to Tickets and back"></picture></a></td></tr>
</table>

## جولة في غَيْل

| الواجهة | الاستخدام |
| --- | --- |
| إدارة المنصة (Admin) | إدارة المؤسسات وإعدادات المنصة وصلاحيات الوصول |
| لوحة المؤسسة (Dashboard) | تنظيم الوحدات وتفويض الصلاحيات ومتابعة الموافقات والتذاكر ومهل الخدمة والتصعيد |
| الخدمات المشتركة | الملفات والمحادثات والإشعارات والتدقيق والفوترة والكتالوج والتقارير |
| الهاتف الاختياري | الوصول إلى خدمات المؤسسة من الهاتف وفق إعدادات التطبيق |

تتوفر لوحتا الإدارة والمؤسسة بالعربية والإنجليزية، وتُعرض العربية من اليمين إلى اليسار. ويمكن لكل مؤسسة استخدام شعارها وألوانها.

## من الموافقة إلى التقرير

<table><tr><td width="50%" valign="top"><strong>مسار الموافقة</strong><br><a href="branding/showcase/workflows_definitions.webp"><img width="100%" src="branding/showcase/workflows_definitions.webp" alt="مسار الموافقة"></a><br>حدّد مراحل الطلب ومن يملك اعتماده.</td><td width="50%" valign="top"><strong>تقارير الخدمة</strong><br><a href="branding/showcase/reports.webp"><img width="100%" src="branding/showcase/reports.webp" alt="تقارير الخدمة"></a><br>راجع النتائج وصدّر السجلات لفريقك.</td></tr></table>

## التشغيل المحلي

**على Windows بأمر واحد:** افتح PowerShell في مجلد المشروع ونفّذ `.\run-local.ps1`، أو شغّل `run-local.cmd` من CMD. يتحقق المشغّل من ‎.NET 11 وNode وnpm وDocker Desktop، ويصحّح PATH للجلسة الحالية، ثم يثبّت الحزم اللازمة ويشغّل Aspire.

```powershell
.\run-local.ps1 -CheckOnly
.\run-local.ps1 -TrustDevCertificate
.\run-local.ps1
```

**روابط التشغيل الافتراضية:** [Aspire](https://localhost:15888) (HTTPS)، [Admin](http://localhost:5173) لإدارة المنصة، [Dashboard](http://localhost:5174) لعمل المؤسسة؛ تجد رابط API الآمن الفعلي داخل Aspire. للاختيار التجريبي لواجهتَي HTTPS استخدم `-WebHttps` مع معرفة قيود روابط RustFS المحلية.

[دليل Windows والأخطاء الشائعة](docs/WINDOWS-LOCAL.md) · [نشر HTTPS على دومين حقيقي باستخدام Caddy](docs/DEPLOY-HTTPS.md). جميع حسابات Acme/Globex التجريبية وبيانات الدخول المحلية مخصّصة للتطوير فقط.


اجتازت النسخة `e271024` فحوصات GitHub الخمسة. بعد تنزيل المصدر، أنشأنا مشروعًا باسم `MyCompany` وتحققنا من تسجيل الدخول إلى لوحتي الإدارة والمؤسسة.

[تنزيل المصدر](https://github.com/GhaylStack/ghaylstack/archive/refs/tags/v1.0.2.zip) · [اختبار أرشيف الإصدار السابق 1.0.1](https://github.com/GhaylStack/ghaylstack/actions/runs/47196803229) · [CodeQL](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766318) · [تراخيص المكوّنات](THIRD-PARTY-NOTICES.md)

1. ثبّت إصدار ‎.NET SDK المحدّد في [global.json](global.json)، وشغّل Docker مع حاويات Linux. ثبّت إصدارًا طويل الدعم من Node.js برقم 22.13 أو أحدث، مع npm. اعتمد شهادة التطوير المحلية عند الحاجة.
2. يبني Aspire صورة PostgreSQL 18.7 من الملفات المرفقة. راجع [دليل البيانات](deploy/docker/postgres/README.md) قبل نقل قاعدة قائمة.
3. نفّذ الأوامر التالية من جذر المستودع.

```sh
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet build src/GhaylStack.slnx -c Release
npm exec --prefix clients/admin -- playwright install chromium
dotnet run --project src/Host/GhaylStack.AppHost --launch-profile https
```

انتظر اكتمال ترحيل قاعدة البيانات وإضافة بيانات العرض. افتح الروابط التي يعرضها Aspire. المنفذ الافتراضي لإدارة المنصة هو 5173، وللوحة المؤسسة 5174. استخدم الحسابات التجريبية داخل بيئة تطوير معزولة فقط.

**كيف تتأكد من نجاح التشغيل؟** افتح رابط Dashboard من Aspire بعد اكتمال تهيئة البيانات. اختر Acme، ثم افتح Globex باستخدام ملف شخصي آخر في المتصفح. تحقّق من اسم المؤسسة في كل نافذة وجرّب التبديل بين العربية والإنجليزية. عند الانتهاء اضغط `Ctrl+C` في نافذة AppHost وانتظر عودة سطر الأوامر. تأكّد من توقف خدمات الجلسة واحتفظ بوحدات التخزين إذا أردت استعادة بياناتك.

## بنية التشغيل

تُبنى قاعدة البيانات المحلية من صورة [PostgreSQL 18.7](deploy/docker/postgres/Dockerfile) · [ملاحظات الإصدار الرسمية](https://www.postgresql.org/docs/18/release-18-7.html)

![الواجهات وطبقة التطبيق وقاعدة البيانات والذاكرة والتخزين](branding/showcase/architecture.svg)



ينسّق Aspire تشغيل الخدمات، ويتولى DbMigrator الترحيل وإعداد البيانات. تتحقق واجهة البرمجة من عضوية المؤسسة ومن صلاحيات المستخدم بصورة مستقلة.

## قبل التوزيع

- راجع [دليل إنشاء مشروع جديد وتشغيل الاختبارات](DEVELOPMENT.md). أضف الخيار `--mobile` لإضافة تطبيق الهاتف. تحتاج إلى جهاز Mac وXcode لبناء نسخة iOS محليًا.
- لإنشاء ملفات PDF على Linux، استبدل `install chromium` في أمر التثبيت أعلاه بـ `install --with-deps chromium`، وشغّل المتصفح بحساب عادي يدعم العزل. يتضمن Compose ملف seccomp. يمكن تجربة [خدمة الطباعة الخاصة](PDF-DEPLOYMENT.md) خارج Fargate. لم نتحقق من التشغيل على AWS بعد.
- راجع [ترخيص MIT](LICENSE) و[حقوق المكونات الخارجية](THIRD-PARTY-NOTICES.md) و[دليل المساهمة](CONTRIBUTING.md) و[الإبلاغ الخاص عن المشكلات الأمنية](SECURITY.md).
