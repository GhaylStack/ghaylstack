# Identity and shared state during upgrades

[العربية](#العربية)

For an existing installation, keep the effective database schema, object bucket, cache prefix, Data Protection application name and key ring unchanged during a rolling upgrade. Record the actual values privately before changing configuration. Never include credentials, key material or signed URLs in a report.

## Identity compatibility

| Surface | Contract to preserve |
| --- | --- |
| CLR and dependency injection | `GhaylUser`, `GhaylRole` and `GhaylRoleClaim` are public types used by the Identity stores, managers and Finbuckle context. A new type changes those generic registrations. `IGhaylCore` and `IGhaylWeb` are public assembly markers. |
| PostgreSQL | `IdentityConfigurations` maps the three types to `identity.Users`, `identity.Roles` and `identity.RoleClaims`. Each key is `Id`. There is no discriminator on these mappings. Keep tenant columns, indexes, foreign keys and the unique grant index. |
| Membership | `GroupRole.Role` points to the existing role. Keep the ordered keys `GroupId,RoleId` and `UserId,GroupId` on the two join tables. Preserve migration history and the model snapshot. DbMigrator owns schema updates. |
| Audit | `EntityDiffBuilder` uses the stable stored identifier for the three identity types and the CLR name for other types. |
| Avatars | `StorageUploadKeys.FolderFor<T>()` uses the stored identifier when present. Both new keys and the profile service's recognition of previous uploads depend on `uploads/fshuser/`. The S3 provider adds `public/`. Keep the exact spelling, including case. |

Rebuild extensions against the new type names. The stored identifiers remain stable through `StoredNameAttribute`. Rehearse upgrade and rollback on a restored copy. Upgrade API replicas before web clients. Users may need to reselect display preferences. Never rewrite applied migrations to change labels.

## Signing out and revoking sessions

Signing out of a web portal clears that browser’s local session and tells matching tabs to sign out. To invalidate a device on the server, explicitly revoke its session. Mobile logout requests revocation while online. “Sign out everywhere else” keeps the identified current session. If an older server or token cannot identify it, sign in again on the upgraded server. The API still treats a revoke-all request without an exception as all sessions.

New ordinary access tokens carry a signed session identifier. Each new bearer authentication resolves the home tenant and checks the session row, owner, expiration and revocation in the identity database. This adds tenant lookup and an indexed read per authentication. A failed lookup denies access. Rotation keeps the identifier and atomically replaces the refresh credential. The existing per-user refresh slot still means another login can supersede renewal on an earlier device. Returning from impersonation creates a session in the actor’s home tenant. Impersonation itself still uses the separate grant.

Previously issued unbound access tokens remain usable until their own expiry plus validation skew (two minutes by default). A valid older refresh credential gains a binding on successful rotation. Keep refresh credentials opaque. New values have an authenticated version prefix so that a missing modern session fails closed. Upgrade all API replicas before counting down this window from the last old issuer, allowing for the longest configured lifetime. Rolling back to older validators restores the old behavior. For an immediate cutover, plan an explicit credential invalidation and reauthentication window. Signing out locally alone cannot invalidate copies.

Revocation affects subsequent authenticated requests and client calls on the application hub. An already running request can finish. The application hub closes a connection at authentication expiry, subject to the server check interval. An idle subscriber can still receive data between revocation and disconnect. Existing event streams can continue until disconnected. For urgent containment close those connections across replicas and verify fresh authentication. A browser can still display cached content until its next authentication check.

## Choosing a namespace

For a new deployment sharing Valkey, set a unique `CachingOptions__KeyPrefix` per application and environment before first use, for example `portal:prod`. Use the same value on every replica. Prefer separate infrastructure for unrelated trust domains. A prefix separates names and grants no access rights.

| Effective setting before migration | SignalR prefix | Data Protection key |
| --- | --- | --- |
| Absent or empty | `fsh-signalr` | `DataProtection-Keys` |
| `portal:prod` or `portal:prod:` | `portal:prod:signalr` | `portal:prod:DataProtection-Keys` |

Redis database numbers do not isolate pub/sub. Two different channel prefixes cannot exchange broadcasts. Keep the current setting throughout mixed-version operation. There is no dual-channel bridge.

### Dedicated channels during an upgrade

The API host now supplies `ghayl-signalr` for a fresh unprefixed deployment. A standalone worker with Redis must supply a prefix or set `RealtimeOptions__UnprefixedChannel` explicitly. A nonempty normalized prefix always wins. Dedicated channels accept 1–128 ASCII letters, digits, dots, underscores or hyphens. Colons are reserved for prefix-derived channels.

For an unprefixed upgrade, record the running channel from the table above and explicitly select that **same** channel on every new replica before adding it to the fleet. Check cross-replica delivery, membership revocation and a negative test against an unrelated application. Keep the existing key ring and prefix. After the last previous worker leaves, drain connections and senders, switch all replicas together and repeat the checks before reopening traffic. To roll back, drain again and restore the recorded channel on all replicas before reconnecting clients. Do not switch the channel and the Redis key namespace in one operation.

## Changing a prefix in a maintenance window

1. Rehearse restore into isolated storage. Inventory every writer, the active Redis database, key ring, application name and wrapping keys, quota overrides, live idempotency records and expiry times. Verify ownership before copying anything from a shared namespace. Stop if ownership is ambiguous or the target contains unrelated data.
2. Drain writes, workers and hub connections on every replica. Take a consistent backup of PostgreSQL, object storage and Valkey. Keep the original ring and all keys needed to decrypt it. Use a supported copy or restore operation that preserves the complete ring without overwriting a destination. Preserve the application name and key encryption configuration.
3. Preserve active quotas, replay records and their remaining lifetimes, or wait for their windows to end. Check any explicit `QuotaOptions__KeyPrefix`. Allow disposable caches to refill. Avoid stale permission caches on rollback.
4. Start replicas on one prefix, keeping traffic closed. Verify previously protected material, sign-in, password reset, webhook signing, idempotency and quotas. Reconnect clients. Verify cross-replica delivery and isolation with two synthetic tenants and a separate app. Reopen only after the checks pass.
5. For rollback, drain again. If new keys, revocations or protected data were written, reconcile both rings and affected state under controlled restore procedures before restoring the old prefix. A stale ring can lose access to new data. Verify old and new protected samples, reconnect all clients and repeat isolation checks. Preserve both backups.

## Objects and database recovery

Read the deployed bucket configuration (`Storage__S3__Bucket`). The Compose default is `ghaylstack-uploads`. Preserve the actual bucket, paths, endpoint, public base URL, access policies and signing configuration. Test old avatar reads, replacement, private downloads, another tenant's denial and signed-link expiry. A bucket move needs its own copy, verification and rollback plan covering existing links.

Restore into fresh volumes. Compare migration history and counts plus membership and permission sets per tenant. Check group roles, impersonation and revocation. A matching row count alone cannot establish that grants are unchanged.

## العربية

عند ترقية تثبيت قائم، احتفظ بمخطط قاعدة البيانات والحاوية وبادئة التخزين واسم تطبيق حماية البيانات وحلقة مفاتيحه طوال فترة تشغيل نسخ مختلفة. دوّن القيم الفعلية في سجل خاص، واحجب الأسرار والروابط الموقّعة.

### الهوية والملفات

ترتبط الأنواع `GhaylUser` و`GhaylRole` و`GhaylRoleClaim` بمديري الهوية ومخازنها، ويحفظ التدقيق المعرّف الثابت للأنواع الثلاثة. تبقى جداول المستخدمين والأدوار والمطالبات في مخطط `identity` بمفتاح `Id`، مع مفاتيح العضوية المركّبة وفهارس المستأجرين والمنح. لا تعدّل سجل الترحيلات. أعد بناء الإضافات بالأسماء الجديدة وحدّث الخادم قبل الواجهات. يتولى DbMigrator ترحيل المخطط.

يحدد نظام التخزين مجلد الصورة من المعرّف الثابت، ويعتمد عليه في التعرّف على الصور السابقة. احفظ المسار `uploads/fshuser/` والبادئة `public/` في S3. تحقّق من قيمة `Storage__S3__Bucket` الفعلية، فالقيمة الافتراضية في Compose هي `ghaylstack-uploads`. احتفظ بالمسارات وسياسات الوصول وعناوين الخدمة وإعدادات التوقيع. اختبر قراءة الصور القديمة واستبدالها ومنع وصول مستأجر آخر إلى الملفات الخاصة وانتهاء صلاحية الروابط.

### تسجيل الخروج وإلغاء الجلسات

يمسح تسجيل الخروج من بوابة الويب الجلسة المحلية ويُبلغ التبويبات المرتبطة بها. لإبطال الجلسة على الخادم، ألغِها صراحةً من قائمة الجلسات. يطلب تطبيق الهاتف الإلغاء عند توفر الاتصال. يحافظ خيار الخروج من الأجهزة الأخرى على الجلسة الحالية إذا أمكن تحديدها. إن تعذّر ذلك، سجّل الدخول من جديد بعد الترقية. طلب إلغاء جميع الجلسات عبر الواجهة البرمجية يشمل الجلسة الحالية ما لم يُحدَّد استثناء.

تحمل رموز الدخول العادية الجديدة معرّف جلسة موقّعًا. يحدّد الخادم المستأجر الأصلي ويقرأ سجل الجلسة عند كل مصادقة، ويتحقق من مالكها وصلاحيتها وعدم إلغائها. يرفض الطلب عند تعذّر التحقق. يبقى المعرّف ثابتًا عند تدوير رمز التجديد. ما زال تسجيل دخول جديد قادرًا على منع التجديد من جهاز سابق لوجود رمز تجديد واحد لكل مستخدم. يخضع انتحال الهوية لتفويض مستقل، وتُنشأ جلسة في المستأجر الأصلي عند العودة.

تظل الرموز القديمة غير المرتبطة بجلسة صالحة حتى انتهاء مدتها ومهلة تفاوت الساعة، وهي دقيقتان افتراضيًا. يربط التجديد الناجح الجلسة بالرمز الجديد. مرّر رمز التجديد كما هو دون تفسيره. تتضمن قيمته الجديدة بادئة إصدار يشملها التحقق، لذلك يرفض الخادم التجديد إذا فُقد سجل الجلسة الجديدة. احسب المهلة وفق أطول مدة مضبوطة بعد ترقية آخر نسخة تصدر رموزًا قديمة. يعيد التراجع إلى خادم أقدم سلوك التحقق السابق. يتطلب الانتقال الفوري خطة لإبطال بيانات الاعتماد وإعادة تسجيل الدخول.

يسري الإلغاء على الطلبات اللاحقة واستدعاءات العميل الجديدة عبر SignalR. قد تكتمل الطلبات الجارية. يغلق خادم SignalR الاتصال عند انتهاء صلاحية المصادقة وفق دورية الفحص. قد يظل المشترك الخامل يتلقّى البيانات بين الإلغاء وقطع الاتصال. وقد تستمر تدفّقات الأحداث القائمة حتى قطعها. عند الحاجة إلى احتواء فوري، أغلق هذه الاتصالات على جميع النسخ وتحقق من رفض المصادقة مجددًا. قد يظل المحتوى المخزّن ظاهرًا إلى حين التحقق التالي.

### الانتقال والتراجع

للتثبيت الجديد الذي يشارك Valkey، اختر قيمة فريدة لكل تطبيق وبيئة في `CachingOptions__KeyPrefix` قبل أول تشغيل، ووحّدها بين النسخ. تشترك قواعد Redis المرقّمة في نطاق النشر والاشتراك، وتنقطع الرسائل بين نسخ ذات بادئات مختلفة. لا تغيّر البادئة أثناء الترقية التدريجية.

عند غياب البادئة، يستخدم مضيف API الجديد قناة `ghayl-signalr`. يحتاج العامل المستقل المتصل بـ Redis إلى بادئة أو قناة صريحة. في ترقية تثبيت سابق بلا بادئة، اضبط `RealtimeOptions__UnprefixedChannel` على القناة المسجلة في الجدول قبل ضمّ أي نسخة جديدة. اختبر التسليم بين نسختين وإلغاء العضوية وعدم وصول الرسائل إلى تطبيق آخر. أبقِ حلقة المفاتيح والبادئة دون تغيير. بعد إيقاف آخر نسخة سابقة، أوقف الإرسال وصفِّ الاتصالات ثم بدّل القناة على جميع النسخ واختبرها قبل استقبال الحركة. للتراجع كرّر التصريف واستعد القناة السابقة على جميع النسخ قبل إعادة اتصال العملاء.

1. جرّب الاستعادة في مساحة معزولة وحدّد ملكية المفاتيح. أوقف الانتقال إذا التبست الملكية أو احتوى الهدف بيانات تخصّ تطبيقًا آخر.
2. خصّص نافذة صيانة وأوقف الكتابة والمهام والاتصالات في جميع النسخ. انسخ قاعدة البيانات والكائنات وValkey احتياطيًا. انقل حلقة المفاتيح كاملة دون الكتابة فوق الوجهة. احتفظ بالأصل واسم التطبيق ومفاتيح التشفير.
3. احفظ الحصص وسجلات منع تكرار الطلبات ومددها المتبقية، أو انتظر انتهاء فتراتها. راجع أي قيمة مستقلة في `QuotaOptions__KeyPrefix`.
4. شغّل النسخ على بادئة واحدة قبل فتح الخدمة. تحقّق من فك البيانات السابقة والدخول وإعادة ضبط كلمة المرور والتوقيع والحصص. أعد توصيل العملاء واختبر الرسائل بين النسخ وعزل مستأجرين وتطبيق مستقل.
5. عند التراجع، أوقف الكتابة مجددًا ووفّق بين الحلقتين وأي تغييرات في المفاتيح أو الإبطال أو البيانات قبل استعادة البادئة. تحقّق من عينات قديمة وجديدة وأعد الاتصال وفحوص العزل. احتفظ بالنسختين الاحتياطيتين.

استعد البيانات في وحدات تخزين جديدة وقارن سجل الترحيلات وأعداد السجلات والعضويات والصلاحيات لكل مستأجر. تحقّق من أدوار المجموعات وانتحال الهوية وإلغاء الصلاحيات.
