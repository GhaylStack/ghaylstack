# Ghayl Agent Kit / دليل وكلاء غَيْل

These are original, repository-maintained instructions for AI-assisted coding, inspired by the **organization pattern** used in FullStackHero, not a copy of its written playbooks. The guidance is intentionally tool-neutral and needs no paid AI service to exist.

- Root AGENTS.md is the single canonical overview; CLAUDE.md, GEMINI.md and Copilot instructions are thin pointers.
- rules/ holds invariant engineering decisions; read only relevant rules for a task.
- skills/ holds reusable step-by-step procedures with a verification and rollback section.
- workflows/ covers reviews, full-feature delivery, multi-agent collaboration, security and releases.
- Human review and GitHub checks are required. These files do not launch, schedule or hire agents.

**Use / الاستخدام:** ابدأ من AGENTS.md، واختر قواعد المهمة ثم المهارة المناسبة. لا تعتبر كتابة دليل الوكيل اختبارًا ناجحًا أو موافقة على النشر.

Domain-specific rules are under rules/modules/. Legacy implementation names in historical source may differ from marketing names; use actual code and tests to decide behavior.

Template note: these instructions are intended to be bundled in a future template release via the explicit content manifest; this does not modify already published NuGet packages.
