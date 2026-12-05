# Ghayl Agent Kit / دليل وكلاء غَيْل

These are original Ghayl-maintained instructions for AI-assisted coding. They reflect Ghayl's own modules, security model, bilingual UX and distribution process, and are intentionally tool-neutral. No paid AI service is required to keep or read them.

- Root AGENTS.md is the single canonical overview; CLAUDE.md, GEMINI.md and Copilot instructions are thin pointers.
- rules/ holds invariant engineering decisions; read only relevant rules for a task.
- skills/ holds reusable step-by-step procedures with a verification and rollback section.
- workflows/ covers reviews, full-feature delivery, multi-agent collaboration, security and releases.
- Human review and GitHub checks are required. These files do not launch, schedule or hire agents.

**Use / الاستخدام:** ابدأ من AGENTS.md، واختر قواعد المهمة ثم المهارة المناسبة. لا تعتبر كتابة دليل الوكيل اختبارًا ناجحًا أو موافقة على النشر.

Domain-specific rules are under rules/modules/. Legacy implementation names in historical source may differ from marketing names; use actual code and tests to decide behavior.

Template note: these instructions are included by default in newly packed project templates using the explicit content manifest; direct template users can opt out with --agents false. Previously published NuGet packages do not change.
