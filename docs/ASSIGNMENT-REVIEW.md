# Review unit memberships and grants

[العربية](#مراجعة-عضويات-الوحدة-وصلاحياتها)

Use this review before a contractor leaves or a temporary delegation ends. It is available in the organization dashboard when the web clients are included. It covers the selected unit’s own assignment records. A person may have several records and may still have access through a different role, grant or unit.

## Check the coming week

1. Open **Organizational structure** at `/organizations` and choose a unit. **Memberships** needs permission to manage members there. **Scoped permissions** requires grant administration. Viewing a unit alone does not authorize either list.
2. Under **Effective period**, choose **Ends within 7 days**. The earliest end is first. Search by all or part of a user ID. In the grants tab you can also search a permission name or code such as `Permissions.Workflows.Request`. On the memberships tab try **Primary membership**. Clear the search and select **All** to restore the list.
3. Compare the user ID, assignment type, start and end. On a grant, check **This unit only** or **Include descendants**. The times shown use the deployment’s displayed time zone. The browser clock drives the filters, which update every 30 seconds and when the window regains focus. Reload to retrieve other administrators’ latest changes.
4. To practice without changing anything, select **End membership** or **Revoke grant**, inspect the unit and user, then press Escape. To proceed deliberately, choose the action inside the dialog. Check **History** afterward. Ending a membership leaves separate grants in place. Revoking a grant leaves memberships and other grants in place.

## Read the counts

**In period** includes records that have started and have no end or an end still in the future. **Ends within 7 days** is a subset, so do not add those counts. It includes the exact seven-day boundary. **Scheduled** means the start is still ahead. **Expired** begins at the end instant. An explicit end or revocation takes precedence over the planned dates and has its own timestamp.

For example, at 09:00 on 1 January UTC, an assignment already running until 09:00 on 8 January UTC appears in the seven-day view. One starting tomorrow appears under **Scheduled**. One ending at 09:00 today is already **Expired**. These are recorded dates. Only the server determines effective access. No reminders or changes are sent by filtering.

## مراجعة عضويات الوحدة وصلاحياتها

استخدم هذه المراجعة قبل مغادرة متعاقد أو انتهاء تكليف مؤقت. تتوفر في لوحة المؤسسة عند تضمين واجهات الويب، وتقتصر على السجلات المنشأة في الوحدة المختارة. قد يكون للشخص عدة سجلات أو وصول عبر دور أو منحة أو وحدة أخرى.

1. افتح **الهيكل التنظيمي** عبر `/organizations` واختر الوحدة. تتطلب **العضويات** صلاحية إدارة الأعضاء في الوحدة، وتتطلب **الصلاحيات المقيّدة** إذن إدارة المنح. لا تكفي صلاحية عرض الوحدة وحدها.
2. اختر **تنتهي خلال ٧ أيام** من **فترة السريان**. يظهر الموعد الأقرب أولًا. ابحث بمعرّف المستخدم كاملًا أو بجزء منه. جرّب أيضًا اسم الصلاحية أو رمزها مثل `Permissions.Workflows.Request` في المنح، أو **عضوية أساسية** في العضويات. امسح نص البحث واختر **الكل** لاستعادة القائمة.
3. راجع المعرّف والنوع وموعدَي البداية والنهاية. تحقق في المنح من **هذه الوحدة فقط** أو **يشمل الوحدات التابعة**. تستخدم الأوقات المنطقة الزمنية المعروضة وفق إعدادات النظام. تعتمد المرشحات على ساعة المتصفح وتتحدث كل ٣٠ ثانية وعند عودة التركيز إلى النافذة. أعد تحميل الصفحة لجلب أحدث تعديلات المسؤولين الآخرين.
4. للتجربة دون تغيير البيانات اختر **إنهاء العضوية** أو **إلغاء المنح** وراجع الوحدة والمستخدم ثم اضغط Escape. لتنفيذ التغيير اختر الإجراء داخل نافذة التأكيد ثم راجع **السجل التاريخي**. تبقى المنح المستقلة بعد إنهاء العضوية، وتبقى العضويات والمنح الأخرى بعد إلغاء منحة محددة.

تشمل **ضمن فترة السريان** السجلات التي بدأ سريانها ولم تنتهِ، بما فيها السجلات التي **تنتهي خلال ٧ أيام**، فلا تجمع العددين. إذا كانت الساعة التاسعة صباح ١ يناير بالتوقيت العالمي فإن سجلًا ساريًا ينتهي في التاسعة صباح ٨ يناير يدخل في قائمة الأسبوع. أما السجل الذي يبدأ غدًا فيظهر ضمن **مجدولة** والذي ينتهي في التاسعة صباح اليوم فيظهر ضمن **انقضت المدة**. يتقدّم الإنهاء أو الإلغاء الصريح على المواعيد المخططة ويظهر وقته منفصلًا. يقرر الخادم صلاحية الوصول الفعلية. لا يرسل الترشيح تنبيهات ولا يغيّر السجلات.

## Design references | مراجع التصميم

[Microsoft Entra PIM](https://learn.microsoft.com/en-us/entra/id-governance/privileged-identity-management/pim-how-to-add-role-to-user) documents permanent and time-bound assignments. [GitLab project members](https://docs.gitlab.com/user/project/members/) distinguishes multiple sources of membership and documents a seven-day expiration reminder. This dashboard shows each assignment separately and uses seven days as an on-screen review window. This comparison uses vendor documentation only.

توضح وثائق Microsoft Entra الفرق بين التعيين الدائم والمؤقت، وتشرح وثائق GitLab تعدد مصادر العضوية والتذكير قبل انتهاء الصلاحية بأسبوع. تعرض اللوحة كل سجل على حدة وتتيح مراجعة الأيام السبعة المقبلة على الشاشة. تستند المقارنة إلى وثائق المنتجين فقط.
