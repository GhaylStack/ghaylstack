<p align="center">
  <a href="https://ghaylstack.github.io/?lang=ar"><img src="branding/showcase/cover-ar.svg" width="100%" alt="غَيْل — منصة مفتوحة المصدر لبناء تطبيقات المؤسسات"></a>
</p>

<p align="center"><strong>ابنِ تطبيقات المؤسسات دون أن تبدأ من الصفر.</strong><br>
غَيْل منصة مجانية ومفتوحة المصدر مبنية على ‎.NET 11، توفر وحدات مترابطة ومساحات عمل مستقلة للمؤسسات، والموافقات، والتذاكر، ومستويات الخدمة. تدعم واجهات الويب العربية والإنجليزية والاتجاه من اليمين إلى اليسار.</p>

<p align="center">
  <a href="https://ghaylstack.github.io/demo/?lang=ar"><strong>جرّب غَيْل تفاعليًا</strong></a> ·
  <a href="https://ghaylstack.github.io/docs/ar/quickstart/"><strong>ابدأ التشغيل</strong></a> ·
  <a href="https://ghaylstack.github.io/docs/ar/"><strong>دليل المطوّر</strong></a>
</p>

<p align="center">
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml"><img alt="اختبارات الخادم" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/backend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml"><img alt="اختبارات الويب" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/frontend.yml/badge.svg?branch=main"></a>
  <a href="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml"><img alt="فحص قالب المشاريع" src="https://github.com/GhaylStack/ghaylstack/actions/workflows/template-smoke.yml/badge.svg?branch=main"></a>
</p>

<p align="center"><strong>العربية</strong> · <a href="README.md">English</a> · <a href="https://github.com/GhaylStack/ghaylstack/releases/tag/v1.1.0">الإصدار 1.1.0</a> · <a href="https://ghaylstack.github.io/start/?lang=ar">شرح التشغيل التوضيحي في دقيقة</a></p>

## استكشف غَيْل

[![لوحة المؤسسة في غَيْل باللغة العربية](branding/showcase/dash-ar.webp)](branding/showcase/dash-ar.webp)

<p align="center"><a href="branding/showcase/operator-ar.webp">لوحة الإدارة بالعربية</a> · <a href="branding/showcase/brand-light.webp">المظهر الفاتح</a> · <a href="branding/showcase/brand-dark.webp">المظهر الداكن</a> · <a href="branding/showcase/android.gif">تسجيل محاكي Android</a></p>

يدير Admin المنصة والمؤسسات، وتوفر Dashboard مساحة عمل كل مؤسسة. بُني تطبيق الهاتف الاختياري على Android وiOS وشُغّل في المحاكيات. التسجيل المعروض من محاكي Android. [المنصات وحدود الاختبار](clients/mobile/README.md).

## ماذا يمكنك بناءه؟

| المجال | ما يقدّمه غَيْل |
| --- | --- |
| المؤسسات والصلاحيات | عزل المؤسسات، والهيكل التنظيمي، والأدوار، والصلاحيات، والشعار والألوان |
| إدارة الخدمات | الموافقات والتفويض المحدّد بمدة، والتذاكر، ومهل الخدمة، والتصعيد والتقارير |
| التعاون | المحادثات والإشعارات وإدارة الملفات |
| الأعمال والتكامل | الكتالوج والفوترة وإشعارات الويب وسجل التدقيق |
| أدوات التطوير | إنشاء المشاريع بأمر `g` وAspire وDocker والتخزين المؤقت والمهام الخلفية والاختبارات |

جرّب سيناريوهات المنصة ببيانات توضيحية في [التجربة التفاعلية](https://ghaylstack.github.io/demo/?lang=ar).

تعرّف على [وحدات المنصة](https://ghaylstack.github.io/?lang=ar#modules) و[رحلة استخدام النظام](https://ghaylstack.github.io/?lang=ar#tour).

### من الطلب إلى الإنجاز

من تقديم الطلب إلى الموافقة وإسناد العمل ومتابعة مستويات الخدمة وتوثيق الإنجاز. هذا **مسار توضيحي قابل للتخصيص** وليس خطوات إلزامية أو أوقاتًا محددة.

![مسار غَيْل التوضيحي: الطلب والموافقة والتنفيذ ومتابعة مستوى الخدمة ثم الإنجاز](branding/showcase/request-ar.svg)

## بنية النظام

![تتصل الإدارة ولوحة المؤسسة والهاتف الاختياري بواجهة برمجة تربط PostgreSQL وValkey وRustFS](branding/showcase/architecture-ar.svg)

تستخدم الواجهتان خادم ASP.NET Core 11 مشتركًا يتحقق من المؤسسة والصلاحيات. تحفظ PostgreSQL البيانات، وتوفر Valkey التخزين المؤقت، وتحفظ RustFS الملفات. يدير Aspire التشغيل المحلي.


## ابدأ مشروعك · الإصدار 1.1.0

يستخدم التشغيل السريع على Windows حزمة ‎.NET 11 SDK وNode.js بإصدار 22.13 أو أحدث مع npm، وDocker Desktop بحاويات Linux عندما يسمح ترخيصه بالاستخدام. أنشئ مشروعًا باستخدام [أداة غَيْل](https://www.nuget.org/packages/GhaylStack.CLI).

لترقية مشروع مولّد من الإصدار السابق، احتفظ بنسخة احتياطية من البيانات والمفاتيح وراجع [خطوات الترقية](RELEASE-NOTES-v1.1.0.md).

نفّذ أوامر NuGet التالية بعد ظهور النسخة 1.1.0 في صفحتي الحزمتين. إذا أتاح إصدار GitHub ملفَي الحزم، يمكنك استخدام طريقة التثبيت المحلي أدناه. ابدأ بملف مستخدم جديد. قد تستخدم الأداة قالبًا محليًا أو أحدث إذا كان مثبتًا مسبقًا. تحقّق قبل إنشاء المشروع من أن القالب الوحيد لغيل في القائمة هو GhaylStack.NET.StarterKit بالإصدار 1.1.0.

~~~powershell
dotnet tool install --global GhaylStack.CLI --version 1.1.0
if ($LASTEXITCODE) { throw "GhaylStack.CLI 1.1.0" }
dotnet new install GhaylStack.NET.StarterKit@1.1.0
if ($LASTEXITCODE) { throw "GhaylStack.NET.StarterKit 1.1.0" }
dotnet new uninstall
~~~

~~~powershell
g new MyCompany
if ($LASTEXITCODE) { throw "MyCompany" }
cd MyCompany
.\run-local.cmd
~~~

لإيقاف Aspire، اضغط **Ctrl+C** في نافذة المشغّل. يفحص مشغّل Windows المتطلبات، ويثبّت تبعيات الويب الناقصة، ثم يشغّل Aspire. للاطلاع على الأخطاء الشائعة افتح [دليل Windows](docs/WINDOWS-LOCAL.md)، أو اتبع [دليل البدء السريع](https://ghaylstack.github.io/docs/ar/quickstart/).

<details>
<summary>خيارات أخرى: تثبيت القالب فقط أو التحديث أو التثبيت دون اتصال مباشر</summary>

لتثبيت [قالب StarterKit](https://www.nuget.org/packages/GhaylStack.NET.StarterKit) وحده بعد ظهور النسخة 1.1.0:

~~~powershell
dotnet new install GhaylStack.NET.StarterKit@1.1.0
dotnet new ghaylstack -n MyCompany -o MyCompany
~~~

لتحديث أداة مثبّتة استخدم `dotnet tool update --global GhaylStack.CLI --version 1.1.0`. وللتثبيت دون اتصال مباشر بـNuGet، نزّل ملفَي `.nupkg` من [إصدار GitHub](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.1.0)، واحفظ الإعداد الآتي باسم `NuGet.Config` في مجلد التنزيل. يعزل هذا الإعداد تثبيت الأداة والقالب عن مصادر الحزم البعيدة. قد يحتاج بناء المشروع المولّد إلى تنزيل اعتماديات أخرى.

~~~xml
<configuration>
  <packageSources>
    <clear />
    <add key="local-release" value="." />
  </packageSources>
</configuration>
~~~

نفّذ الأوامر من مجلد التنزيل.

~~~powershell
dotnet new install ./GhaylStack.NET.StarterKit.1.1.0.nupkg
dotnet tool install --global GhaylStack.CLI --version 1.1.0 --configfile ./NuGet.Config
~~~

لا يؤدي تثبيت نسخة أحدث من القالب إلى تحديث المشاريع المنشأة سابقًا تلقائيًا.

</details>

لتشغيل نسخة من المستودع، راجع [دليل التشغيل](docs/WINDOWS-LOCAL.md) على Windows أو بمحرك Docker Engine الأصلي على Linux.

## جودة الإصدار والتحقق

[ملاحظات الإصدار ونطاق المنصات](RELEASE-NOTES-v1.1.0.md)

تعرض [GitHub Actions](https://github.com/GhaylStack/ghaylstack/actions) فحوص الفرع `main`. يتضمن [توثيق الاختبارات](docs/TEST-EVIDENCE.md) نتائج الإصدارات السابقة وحدود تلك النتائج، دون نسبتها تلقائيًا إلى الإصدار الحالي. قبل التشغيل الإنتاجي، راجع [القيود المعروفة](KNOWN-LIMITATIONS.md) و[دليل النشر الآمن](docs/DEPLOY-HTTPS.md).

## الأدلة والمجتمع

| أريد أن… | الرابط |
| --- | --- |
| أبدأ مشروعًا أو أحل مشكلة تشغيل | [البدء السريع](https://ghaylstack.github.io/docs/ar/quickstart/) · [دليل Windows](docs/WINDOWS-LOCAL.md) |
| أفهم المنصة أو أنشرها | [دليل المطوّر](https://ghaylstack.github.io/docs/ar/) · [أدلة النشر](docs/README.md) |
| أطرح سؤالًا أو أقترح ميزة | [المناقشات](https://github.com/GhaylStack/ghaylstack/discussions) · [المشكلات](https://github.com/GhaylStack/ghaylstack/issues) |
| أساهم أو أبلغ عن ثغرة | [المساهمة](.github/CONTRIBUTING.md) · [الأمان](SECURITY.md) |

**الترخيص:** [MIT](LICENSE). حُفظت حقوق المكونات الخارجية في [NOTICE](NOTICE) و[THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).
