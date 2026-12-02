# غيل

منصة .NET معيارية تشمل إدارة المؤسسات والصلاحيات والهيكل التنظيمي والموافقات والتفويضات والتذاكر والفوترة والملفات والمحادثات والإشعارات والتدقيق والتقارير. تتوفر واجهة للمشغّل وأخرى للمؤسسة وعميل هاتف اختياري. تدعم الواجهات العربية والإنجليزية والبرتغالية وهوية المؤسسة.

## التشغيل المحلي

ثبّت Git و.NET SDK 10 المطابق لملف global.json وNode.js وnpm وDocker بحاويات Linux. نفّذ من جذر المشروع:

```sh
npm ci --prefix clients/admin
npm ci --prefix clients/dashboard
dotnet build src/GhaylStack.slnx -c Release
pwsh src/Host/GhaylStack.Api/bin/Release/net10.0/playwright.ps1 install chromium
dotnet run --project src/Host/GhaylStack.AppHost -c Release --launch-profile https
```

ثق بشهادة التطوير المحلية عند الحاجة. انتظر اكتمال ترحيل قاعدة PostgreSQL وبذر حسابات العرض، ثم افتح Admin على المنفذ 5173 أو Dashboard على 5174. لاستخدام مؤسستين افتح ملفَّي متصفح منفصلين واختر الحساب التجريبي للمؤسسة في كل منهما. استخدم حسابات العرض داخل بيئة التطوير المعزولة فقط.

يتطلب توليد PDF على Linux تثبيت Chromium المطابق للحزمة واعتمادياته وتشغيله بحساب غير جذري مع دعم العزل. توليد PDF على AWS Fargate خارج نطاق الدعم المعتمد حاليًا. [دليل التطوير وCLI](DEVELOPMENT.md) · [الهاتف](DEVELOPMENT.md#mobile-development) · [القيود](KNOWN-LIMITATIONS.md) · [الحقوق](THIRD-PARTY-NOTICES.md)
