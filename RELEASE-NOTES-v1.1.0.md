# GhaylStack 1.1.0

## English

The release scope covers the ASP.NET Core API, Admin, Dashboard, the `g` CLI, the StarterKit template and source. The optional mobile source includes Android and iOS targets. Admin and Dashboard support Arabic and English, RTL and LTR layouts, and both themes.

* Use `g run` on Windows to launch a generated project after checking the local ports. See the [Windows guide](docs/WINDOWS-LOCAL.md) and [Linux Engine setup](https://ghaylstack.github.io/docs/en/quickstart/).
* New ordinary credentials carry a tenant-bound session ID. After explicit server revocation, subsequent authentication and refresh of that session are denied. Previously issued unbound access tokens can remain valid until expiry and clock skew. An existing idle connection can receive events until expiry or disconnect. Browser sign-out clears local credentials and matching tabs.
* Roll out the compatible server first. Existing clients can continue sending `X-FSH-App`. Preserve tenant settings, signing and data-protection keys, PostgreSQL, Valkey and object storage. Back up and rehearse restoring the stores and keys before updating an existing deployment. A new template installation affects future projects. Apply and review changes separately in existing generated projects.
* On `fa7b60f`, [Android and iOS built and launched](https://github.com/GhaylStack/ghaylstack/actions/runs/48679308301), and [Android exercised a running backend](https://github.com/GhaylStack/ghaylstack/actions/runs/48679308533). Signed-device session recovery, spoken feedback and notification delivery with the app terminated need physical verification. See [mobile setup](clients/mobile/README.md) and [operational limitations](KNOWN-LIMITATIONS.md).

After public indexing, install the matching versions in a clean profile:

```sh
dotnet tool install --global GhaylStack.CLI --version 1.1.0
dotnet new install GhaylStack.NET.StarterKit@1.1.0
dotnet new uninstall
g new MyCompany
```

Check the template inventory before generation. The package names are `GhaylStack.CLI` and `GhaylStack.NET.StarterKit`.

## العربية

يشمل نطاق الإصدار الخادم وواجهات API ولوحتي Admin وDashboard وأداة `g` وقالب StarterKit والمصدر. يتضمن مصدر الهاتف الاختياري هدفي Android وiOS. تدعم واجهتا الويب العربية والإنجليزية واتجاهي الكتابة والمظهرين.

* استخدم `g run` على Windows لبدء مشروع مولّد بعد فحص المنافذ. راجع [دليل Windows](docs/WINDOWS-LOCAL.md) و[دليل التشغيل](https://ghaylstack.github.io/docs/ar/quickstart/).
* ترتبط الرموز الجديدة بجلسة المؤسسة. بعد إبطال الجلسة صراحةً يرفض الخادم المصادقة الجديدة والتجديد لتلك الجلسة. قد يستمر الرمز القديم غير المرتبط حتى انقضاء مدته وهامش الساعة، وقد يستمر اتصال خامل في الاستقبال حتى انتهاء المصادقة أو انقطاعه. يمسح تسجيل الخروج في المتصفح الحالة المحلية والتبويبات المرتبطة.
* رقِّ الخادم المتوافق أولًا. يمكن للعملاء الحاليين مواصلة إرسال `X-FSH-App`. احتفظ بإعدادات المؤسسات ومفاتيح التوقيع وحماية البيانات وقواعد PostgreSQL وValkey ومخزن الملفات. خذ نسخة احتياطية واختبر استعادة المخازن والمفاتيح قبل الترقية. يؤثر تثبيت القالب الجديد في المشاريع اللاحقة، وتُراجع تغييرات المشاريع المولّدة سابقًا وتُطبق فيها على حدة.
* نجح [بناء التطبيق وتشغيله على المحاكيين](https://github.com/GhaylStack/ghaylstack/actions/runs/48679308301) على `fa7b60f` ونجح [اختبار Android مع خادم عامل](https://github.com/GhaylStack/ghaylstack/actions/runs/48679308533). يتطلب التحقق من استعادة الجلسة والنطق وتسليم الإشعار بعد إغلاق التطبيق بناءً موقّعًا وجهازًا فعليًا. راجع [دليل الهاتف](clients/mobile/README.md) و[حدود التشغيل](KNOWN-LIMITATIONS.md).

بعد فهرسة الحزمتين في NuGet، استخدم الأوامر أعلاه في ملف مستخدم نظيف وتحقق من أن سجل القوالب يعرض النسخة 1.1.0 قبل إنشاء المشروع.
