# Test evidence | أدلة الاختبارات

> **Version scope:** The figures below are from the **v1.0.1** release verification only. See the [latest release](https://github.com/GhaylStack/ghaylstack/releases/latest) for current downloads. For current status, use [GitHub Actions on main](https://github.com/GhaylStack/ghaylstack/actions).
>
> **نطاق الأرقام:** النتائج التالية تخص اختبارات الإصدار **1.0.1** فقط. تتوفر ملفات [أحدث إصدار](https://github.com/GhaylStack/ghaylstack/releases/latest) على GitHub. يمكن متابعة حالة فرع `main` من [GitHub Actions](https://github.com/GhaylStack/ghaylstack/actions).

The [tested commit](https://github.com/GhaylStack/ghaylstack/commit/e2710247697f8425a13eaedbea7a0e473847f769) produced these passing test counts:

| Suite / المجموعة | Passed / ناجح | Evidence / الدليل |
| --- | ---: | --- |
| Backend unit / اختبارات الوحدة | 1,594 | [Job](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766186/job/144576988701) |
| Backend integration / اختبارات التكامل | 870 | [Job](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766186/job/144576988672) |
| Admin Playwright E2E / لوحة الإدارة | 262 | [Job](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258864) |
| Dashboard Playwright E2E / لوحة المؤسسة | 379 | [Job](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258933) |
| Mobile automated / الهاتف | 13 | [Job](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766303/job/144577258887) |
| **Total / الإجمالي** | **3,118** | **v1.0.1** |

- **Web E2E:** 641 of the above tests were Playwright browser tests using **mocked API responses**; those tests did not independently validate a live backend. The run reported no skipped or flaky cases.
- **Browser / المتصفح:** شمل الإجمالي 641 اختبارًا باستخدام Playwright مع **استجابات API محاكية**. لم تثبت هذه الاختبارات وحدها تكامل الخادم الفعلي، ولم تُسجّل اختبارات متخطاة أو متقلّبة.
- **Backend coverage:** [89.27% line coverage](https://github.com/GhaylStack/ghaylstack/actions/runs/47196766186/job/144583513757) (20,718 of 23,209 measured backend lines; minimum 80%). Frontend and mobile lines were not included.
- **تغطية الخادم:** بلغت 89.27% من الأسطر المقاسة؛ لا يشمل الرقم الويب والهاتف.
- **Separate real integration:** the [archive acceptance job](https://github.com/GhaylStack/ghaylstack/actions/runs/47196803229/job/144577064249) generated a fresh project, started a database and verified sign-in to both web apps against the running API.
- **اختبار مستقل:** أنشأ اختبار الأرشيف مشروعًا جديدًا وقاعدة بيانات جديدة وتحقق من تسجيل الدخول إلى اللوحتين مع API يعمل فعليًا.
- **Mobile boundary:** an earlier Android emulator recording exercised sign-in with 2FA, switching organizations, tickets, attachments, notifications and chat. The recorded APK predated the release build; physical devices, iOS simulation and closed-app push delivery were not verified.
- **حدود الهاتف:** التسجيل يخص نسخة سابقة على محاكي Android. لم يثبت نجاح التشغيل على أجهزة فعلية أو محاكي iOS أو وصول الإشعارات عند إغلاق التطبيق.

For current limitations / للقيود الحالية: [KNOWN-LIMITATIONS.md](../KNOWN-LIMITATIONS.md).
