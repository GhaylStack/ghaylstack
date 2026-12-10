# Identity and shared state during upgrades

[العربية](#العربية)

For an existing installation, keep the effective database schema, object bucket, cache prefix, Data Protection application name and key ring unchanged during a rolling upgrade. Record the actual values privately before changing configuration. Never include credentials, key material or signed URLs in a report.

## Identity compatibility

| Surface | Contract to preserve |
| --- | --- |
| CLR and dependency injection | `FshUser`, `FshRole` and `FshRoleClaim` are public types used by the Identity stores, managers and Finbuckle context. A new type changes those generic registrations. `IFshCore` and `IFshWeb` are public assembly markers. |
| PostgreSQL | `IdentityConfigurations` maps the three types to `identity.Users`, `identity.Roles` and `identity.RoleClaims`. Each key is `Id`. There is no discriminator on these mappings. Keep tenant columns, indexes, foreign keys and the unique grant index. |
| Membership | `GroupRole.Role` points to the existing role. Keep the ordered keys `GroupId,RoleId` and `UserId,GroupId` on the two join tables. Preserve migration history and the model snapshot. DbMigrator owns schema updates. |
| Audit | `EntityDiffBuilder` writes the CLR name into the entity diff. A rename can split an entity's audit history across labels. |
| Avatars | `StorageUploadKeys.FolderFor<T>()` derives the folder from the CLR name. Both new keys and the profile service's recognition of previous uploads depend on `uploads/fshuser/`. The S3 provider adds `public/`. Keep the exact spelling, including case. |

These contracts explain why the existing types remain. Before a future rename, decouple stable storage and audit identifiers, account for existing source consumers, compare the EF relational model to the snapshot and test upgrades and rollback on a restored copy. Never rewrite applied migrations to change labels.

## Choosing a namespace

For a new deployment sharing Valkey, set a unique `CachingOptions__KeyPrefix` per application and environment before first use, for example `portal:prod`. Use the same value on every replica. Prefer separate infrastructure for unrelated trust domains. A prefix separates names and grants no access rights.

| Effective setting | SignalR prefix | Data Protection key |
| --- | --- | --- |
| Absent or empty | `fsh-signalr` | `DataProtection-Keys` |
| `portal:prod` or `portal:prod:` | `portal:prod:signalr` | `portal:prod:DataProtection-Keys` |

Redis database numbers do not isolate pub/sub. Two different channel prefixes cannot exchange broadcasts. Keep the current setting throughout mixed-version operation. There is no dual-channel bridge.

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

ترتبط الأنواع `FshUser` و`FshRole` و`FshRoleClaim` بمديري الهوية ومخازنها، ويحفظ التدقيق اسم النوع. تبقى جداول المستخدمين والأدوار والمطالبات في مخطط `identity` بمفتاح `Id`، مع مفاتيح العضوية المركّبة وفهارس المستأجرين والمنح. اترك سجل الترحيلات واللقطة كما هما. يتولى DbMigrator ترحيل المخطط.

يشتق نظام التخزين مجلد الصورة من اسم النوع، ويعتمد عليه في التعرّف على الصور السابقة. احفظ المسار `uploads/fshuser/` والبادئة `public/` في S3. تحقّق من قيمة `Storage__S3__Bucket` الفعلية، فالقيمة الافتراضية في Compose هي `ghaylstack-uploads`. احتفظ بالمسارات وسياسات الوصول وعناوين الخدمة وإعدادات التوقيع. اختبر قراءة الصور القديمة واستبدالها ومنع وصول مستأجر آخر إلى الملفات الخاصة وانتهاء صلاحية الروابط.

### الانتقال والتراجع

للتثبيت الجديد الذي يشارك Valkey، اختر قيمة فريدة لكل تطبيق وبيئة في `CachingOptions__KeyPrefix` قبل أول تشغيل، ووحّدها بين النسخ. يوضح الجدول أعلاه أسماء القنوات والمفاتيح. تبقي القيمة الفارغة الأسماء القديمة. تشترك قواعد Redis المرقّمة في نطاق النشر والاشتراك، وتنقطع الرسائل بين نسخ ذات بادئات مختلفة. لا تغيّر البادئة أثناء الترقية التدريجية.

1. جرّب الاستعادة في مساحة معزولة وحدّد ملكية المفاتيح. أوقف الانتقال إذا التبست الملكية أو احتوى الهدف بيانات تخصّ تطبيقًا آخر.
2. خصّص نافذة صيانة وأوقف الكتابة والمهام والاتصالات في جميع النسخ. انسخ قاعدة البيانات والكائنات وValkey احتياطيًا. انقل حلقة المفاتيح كاملة دون الكتابة فوق الوجهة. احتفظ بالأصل واسم التطبيق ومفاتيح التشفير.
3. احفظ الحصص وسجلات منع تكرار الطلبات ومددها المتبقية، أو انتظر انتهاء فتراتها. راجع أي قيمة مستقلة في `QuotaOptions__KeyPrefix`.
4. شغّل النسخ على بادئة واحدة قبل فتح الخدمة. تحقّق من فك البيانات السابقة والدخول وإعادة ضبط كلمة المرور والتوقيع والحصص. أعد توصيل العملاء واختبر الرسائل بين النسخ وعزل مستأجرين وتطبيق مستقل.
5. عند التراجع، أوقف الكتابة مجددًا ووفّق بين الحلقتين وأي تغييرات في المفاتيح أو الإبطال أو البيانات قبل استعادة البادئة. تحقّق من عينات قديمة وجديدة وأعد الاتصال وفحوص العزل. احتفظ بالنسختين الاحتياطيتين.

استعد البيانات في وحدات تخزين جديدة وقارن سجل الترحيلات وأعداد السجلات والعضويات والصلاحيات لكل مستأجر. تحقّق من أدوار المجموعات وانتحال الهوية وإلغاء الصلاحيات.
