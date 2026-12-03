<picture>
  <source media="(prefers-reduced-motion: reduce) and (prefers-color-scheme: dark)" srcset="docs/site/assets/v2/cover-dark.png">
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/site/assets/v2/cover-light.png">
  <source media="(prefers-color-scheme: dark)" srcset="docs/site/assets/v2/cover-dark.gif">
  <source media="(prefers-color-scheme: light)" srcset="docs/site/assets/v2/cover-light.gif">
  <img alt="غَيْل · منصة عُمانية مفتوحة المصدر" src="docs/site/assets/v2/cover-light.gif" width="100%">
</picture>

[English](README.md) · [دليل التشغيل](docs/quickstart.ar.md) · [حدود المعاينة](KNOWN-LIMITATIONS.md) · [المناقشات](https://github.com/GhaylStack/ghaylstack/discussions)

# غَيْل

غَيْل منصة عُمانية مجانية ومفتوحة المصدر لبناء الأنظمة المؤسسية على ‎.NET. يدير المشغّل المؤسسات والخدمات، وتعمل كل مؤسسة في لوحة تحمل هويتها لمتابعة الموافقات والتذاكر ومواعيد الخدمة.

![تقنيات المعاينة، ‎.NET 10 وReact 19 وPostgreSQL 18.7 وDocker Linux/amd64](docs/site/assets/stack.png)

[![ترخيص MIT](docs/site/assets/v2/license-mit.svg)](LICENSE) [![صفر من نجوم GitHub في ٣ ديسمبر ٢٠٢٦](docs/site/assets/v2/stars-2026-12-03.svg)](https://github.com/GhaylStack/ghaylstack/stargazers)

## جولة في الواجهات

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/site/assets/v2/dash-ar.webp">
  <img alt="مظهر لوحة المؤسسة والهوية البصرية في اللقطات العربية والإنجليزية" src="docs/site/assets/v2/walkthrough.gif" width="100%">
</picture>

يجمع العرض لقطات فعلية من المراجعة البصرية في ديسمبر ٢٠٢٦. تظهر إعدادات لوحة ACME بالإنجليزية في الوضع الداكن وبالعربية في الوضع الفاتح، ثم إعدادات الهوية المؤسسية في كلا المظهرين.

[شغّل جولة سطح المكتب](docs/site/assets/v2/walkthrough.mp4) · [شاهد فتح التذاكر على Android](docs/site/assets/v2/android.mp4)

<details>
<summary>اعرض واجهة المشغّل بالعربية</summary>

![تعرض واجهة المشغّل العربية أدوات المؤسسات والمستخدمين والفوترة.](docs/site/assets/v2/operator-ar.webp)

</details>

## ما الذي تتيحه غَيْل؟

![بطاقات المميزات تعرض الهيكل التنظيمي والصلاحيات، والموافقات والتفويض، والتذاكر ومستويات الخدمة، والتقارير والتصدير.](docs/site/assets/v2/features-ar.svg)

## معمارية المنصة

![تتصل واجهة المشغّل ولوحة المؤسسة وتطبيق الهاتف بواجهة برمجة تطبيقات ASP.NET Core. وتضم البيئة المحلية PostgreSQL وValkey وRustFS بتنسيق من Aspire AppHost.](docs/site/assets/v2/architecture-ar.svg)

يدير AppHost خدمات التطوير المحلي. يتولى DbMigrator ترحيل قاعدة البيانات وتهيئة البيانات التجريبية، ويحتاج تصدير PDF على Linux إلى بيئة تدعم عزل Chromium. [تفاصيل التشغيل وحدود الدعم](KNOWN-LIMITATIONS.md)

## شغّل المعاينة على جهازك

اتبع [دليل البداية في خمس خطوات](docs/quickstart.ar.md) لتحميل صورة PostgreSQL وتهيئة الواجهتين وتسجيل الدخول ثم إيقاف التجربة. اعتُمدت صورة قاعدة البيانات على **Docker ‏Linux/amd64**. عند توفر المصدر وحده يمكنك اختيار البناء المحلي في وضع التطوير. للانتقال من تثبيت قائم راجع [تعليمات ترحيل قاعدة البيانات](deploy/docker/postgres/README.md).

| الخطوة التالية | المرجع |
| --- | --- |
| بناء مشروع وتوليده محليًا | [دليل التطوير وأداة CLI](DEVELOPMENT.md) |
| تجربة الهاتف | [إعداد الهاتف](clients/mobile/README.md) · [حدود دعم الأجهزة والإشعارات](KNOWN-LIMITATIONS.md) |
| سؤال أو مساهمة | [المناقشات](https://github.com/GhaylStack/ghaylstack/discussions) · [دليل المساهمة](CONTRIBUTING.md) · [الإبلاغ الأمني](SECURITY.md) |
| إعادة التوزيع | [ترخيص المشروع](LICENSE) · [إشعارات حقوق المكونات](THIRD-PARTY-NOTICES.md) · [نصوص التراخيص](licenses/) |
