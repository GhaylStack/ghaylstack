<p align="center">
  <a href="https://ghaylstack.github.io/?lang=ar"><img src="branding/showcase/wadi-ar.jpg" width="100%" alt="غَيْل — منصة مفتوحة المصدر لبناء تطبيقات المؤسسات"></a>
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

<p align="center"><strong>العربية</strong> · <a href="README.md">English</a> · <a href="https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2">الإصدار 1.0.2</a> · <a href="https://ghaylstack.github.io/start/?lang=ar">شرح التشغيل المصوّر في دقيقة</a></p>

## ابدأ مشروعك · الإصدار 1.0.2

**المتطلبات:** حزمة ‎.NET 11 SDK، وNode.js بإصدار 22.13 أو أحدث مع npm، وDocker Desktop بحاويات Linux. على Windows، أنشئ تطبيقًا جديدًا باستخدام [أداة غَيْل المنشورة على NuGet](https://www.nuget.org/packages/GhaylStack.CLI/1.0.2):

~~~powershell
dotnet tool install --global GhaylStack.CLI --version 1.0.2
g new MyCompany
cd MyCompany
.\run-local.cmd
~~~

يثبّت الأمر `g` قالب المشاريع المطابق عند الحاجة. يفحص مشغّل Windows المتطلبات، ويثبّت تبعيات الويب الناقصة، ثم يشغّل Aspire. للاطلاع على الأخطاء الشائعة افتح [دليل Windows](docs/WINDOWS-LOCAL.md)، أو اتبع [دليل البدء السريع](https://ghaylstack.github.io/docs/ar/quickstart/).

<details>
<summary>خيارات أخرى: تثبيت القالب فقط أو التحديث أو التثبيت دون اتصال مباشر</summary>

لتثبيت [قالب StarterKit](https://www.nuget.org/packages/GhaylStack.NET.StarterKit/1.0.2) وحده:

~~~powershell
dotnet new install GhaylStack.NET.StarterKit@1.0.2
dotnet new ghaylstack -n MyCompany -o MyCompany
~~~

لتحديث أداة مثبّتة استخدم `dotnet tool update --global GhaylStack.CLI --version 1.0.2`. وللتثبيت دون اتصال مباشر بـNuGet، نزّل ملفَي `.nupkg` من [إصدار GitHub](https://github.com/GhaylStack/ghaylstack/releases/tag/v1.0.2)، ثم نفّذ من مجلد التنزيل:

~~~powershell
dotnet new install ./GhaylStack.NET.StarterKit.1.0.2.nupkg
dotnet tool install --global GhaylStack.CLI --version 1.0.2 --add-source .
~~~

لا يؤدي تثبيت نسخة أحدث من القالب إلى تحديث المشاريع المنشأة سابقًا تلقائيًا.

</details>

## استكشف غَيْل

[![لوحة المؤسسة في غَيْل باللغة العربية](branding/showcase/dash-ar.webp)](branding/showcase/dash-ar.webp)

<p align="center"><a href="branding/showcase/operator-ar.webp">لوحة الإدارة بالعربية</a> · <a href="branding/showcase/brand-light.webp">المظهر الفاتح</a> · <a href="branding/showcase/brand-dark.webp">المظهر الداكن</a> · <a href="branding/showcase/android.gif">تسجيل محاكي Android</a></p>

تُستخدم واجهة **Admin** لإدارة المنصة والمؤسسات، بينما تمثّل **Dashboard** مساحة عمل كل مؤسسة. تطبيق الهاتف الاختياري المبني على React Native وExpo **تجريبي**. التسجيل المعروض من نسخة سابقة على محاكي Android، ولم يُتحقّق من التشغيل على جهاز iOS أو محاكيه. [دليل الهاتف والقيود](clients/mobile/README.md).

## ماذا يمكنك بناءه؟

| المجال | ما يقدّمه غَيْل |
| --- | --- |
| المؤسسات والصلاحيات | عزل المؤسسات، والهيكل التنظيمي، والأدوار، والصلاحيات، والشعار والألوان |
| إدارة الخدمات | الموافقات والتفويض المحدّد بمدة، والتذاكر، ومهل الخدمة، والتصعيد والتقارير |
| التعاون | المحادثات والإشعارات وإدارة الملفات |
| الأعمال والتكامل | الكتالوج والفوترة وإشعارات الويب وسجل التدقيق |
| أدوات التطوير | إنشاء المشاريع بأمر `g` وAspire وDocker والتخزين المؤقت والمهام الخلفية والاختبارات |

تعرّف على [وحدات المنصة](https://ghaylstack.github.io/?lang=ar#modules) و[رحلة استخدام النظام](https://ghaylstack.github.io/?lang=ar#tour).

### من الطلب إلى الإنجاز

هذا **مثال توضيحي** لطلب يحصل على موافقة مفوّض، ثم تُفتح له تذكرة تتجاوز مهلة الخدمة قبل إغلاقها. يحدّد مشروعك قواعد الربط والمواعيد.

![رحلة توضيحية من تقديم طلب الخدمة إلى الموافقة وفتح التذكرة والتصعيد وإغلاقها](branding/showcase/request-ar.svg)

## بنية النظام

![تتصل الإدارة ولوحة المؤسسة والهاتف الاختياري بواجهة برمجة تربط PostgreSQL وValkey وRustFS](branding/showcase/architecture-ar.svg)

تتحقق واجهة البرمجة من عضوية المؤسسة والصلاحيات، ويتولى DbMigrator ترحيل البيانات وإعداد بيئة التطوير. ينسّق Aspire تشغيل الخدمات محليًا. اقرأ [دليل المعمارية](https://ghaylstack.github.io/docs/ar/architecture/) و[تعليمات التطوير](DEVELOPMENT.md).

## جودة الإصدار والتحقق

الإصدار المستقر **1.0.2** يشمل الخادم ولوحتَي الويب وأداة `g` وقالب المشاريع. تشير الشارات أعلاه إلى فحوص فرع `main`؛ ويمكن مراجعة [نتائج GitHub Actions](https://github.com/GhaylStack/ghaylstack/actions) بالتفصيل.

للتوثيق، سجّل **الإصدار السابق 1.0.1** نجاح **٣٬١١٨ اختبارًا**، منها **٦٤١ اختبار متصفح باستخدام Playwright**، مع **تغطية 89.27% لأسطر الخادم**. هذه أرقام تاريخية **ولا تمثّل بالضرورة نتائج اختبارات 1.0.2**. استخدمت اختبارات المتصفح استجابات API محاكية؛ وأُجري اختبار أرشيف مستقل لتسجيل الدخول مع خادم حقيقي. [أدلة الاختبارات وحدودها](docs/TEST-EVIDENCE.md).

راجع [التكوينات المدعومة والقيود المعروفة](KNOWN-LIMITATIONS.md) قبل النشر. يحتاج التشغيل الإنتاجي إلى أسرار فعلية وHTTPS ونسخ احتياطي واختبارات ملائمة لبيئتك؛ اقرأ [دليل النشر الآمن باستخدام Docker وCaddy](docs/DEPLOY-HTTPS.md).

## الأدلة والمساهمة

| ما تريد فعله | الدليل |
| --- | --- |
| إنشاء مشروع أو تشغيل المصدر | [دليل التطوير](DEVELOPMENT.md) · [التشغيل على Windows](docs/WINDOWS-LOCAL.md) |
| تعلّم تفاصيل المنصة | [الدليل العربي](https://ghaylstack.github.io/docs/ar/) · [الدليل الإنجليزي](https://ghaylstack.github.io/docs/en/) |
| طلب المساعدة أو تقديم مقترح | [المناقشات](https://github.com/GhaylStack/ghaylstack/discussions) · [المشكلات](https://github.com/GhaylStack/ghaylstack/issues) |
| النشر والتشغيل | [دليل التشغيل والنشر](docs/README.md) · [إعداد HTTPS](docs/DEPLOY-HTTPS.md) · [الطباعة بصيغة PDF](docs/PDF-DEPLOYMENT.md) |
| المساهمة بأمان | [دليل المساهمة](.github/CONTRIBUTING.md) · [دليل الوكلاء](AGENTS.md) · [الإبلاغ الأمني الخاص](SECURITY.md) |

**الترخيص:** [MIT](LICENSE). حُفظت حقوق المكونات الخارجية في [NOTICE](NOTICE) و[THIRD-PARTY-NOTICES](THIRD-PARTY-NOTICES.md).
