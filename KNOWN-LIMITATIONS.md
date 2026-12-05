# Supported configurations | بيئات التشغيل المدعومة

GhaylStack 1.0.2 includes the .NET 11 server, React Admin and Dashboard, and the source-owned .NET project template. The web interfaces support Arabic, English, RTL and organization branding.

## Supported environments

- **Backend:** .NET 11, PostgreSQL 18.7, Valkey and RustFS, run with Aspire or Docker Compose.
- **Web:** modern desktop and mobile browsers with JavaScript enabled.
- **Windows development:** `run-local.cmd` with .NET 11, Node.js and Docker Desktop in Linux-container mode.
- **Production HTTPS:** the Caddy overlay or an equivalent trusted reverse proxy with correctly configured origins and S3 uploads.
- **PDF:** Playwright-compatible Chromium with the required OS libraries; restricted containers can use the separately configured private PDF worker.
- **Mobile:** optional Expo Android/iOS support is experimental. Native signing, device validation and store distribution have their own requirements.
- **Database upgrades:** preserve your data and check PostgreSQL collation compatibility before switching images. See [migration guide](deploy/docker/postgres/README.md).

For setup and deployment, see [Quickstart](README.md), [Production HTTPS](docs/DEPLOY-HTTPS.md) and [Security](SECURITY.md).

## بالعربية

يشمل الإصدار 1.0.2 الخادم وواجهتَي الويب وقالب إنشاء المشاريع. تطبيق الهاتف اختياري وتجريبي، ويحتاج إعدادات واختبارات خاصة بكل منصة قبل توزيعه. قبل تغيير قاعدة البيانات أو نشر إصدار جديد، راجع تعليمات الترحيل واحتفظ بنسخ احتياطية.
