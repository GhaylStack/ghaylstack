# Protecting `main` in GhaylStack

**Verified live on GitHub (2026-12-05):** [GhaylStack: protect main (CI + Windows acceptance)](https://github.com/GhaylStack/ghaylstack/rules/28821437) is **Active** and targets `main`. It requires pull requests, squash merges, resolved conversations and four checks; blocks force-push and deletion, and has no bypass actors. **Do not import or create a duplicate ruleset.**

The checked-in JSON is a reference/backup configuration: committing it alone never activates or updates GitHub settings. The connected GitHub App cannot modify admin-only ruleset settings.

## Exact recommended rule

[Machine-readable ruleset](policies/main-ruleset.json) targets `main` and requires:

- **Pull requests** for all changes, with squash merge only and all discussions resolved.
- **Four consistently reported check names**:
  - `Backend CI` — stable gate on every PR; runs relevant backend builds and tests when code changes.
  - `Frontend CI` — stable gate on every PR; runs relevant frontend tests when code changes.
  - `Template Smoke Test` — stable gate on every PR; performs 3 generated-application builds for template/code changes, and reports success for documentation-only PRs.
  - `Windows consumer acceptance` — independently installs the real v1.0.2 CLI and template **from NuGet.org** on Windows 2025, builds .NET/React and checks the real launcher preflight.
- **Up-to-date base branch before merging**, **no force-push**, **no deletion**, **no bypass actors**.
- **Zero required reviewer approvals**, because a solo maintainer cannot approve their own pull request. Enable one or more approvals once independent reviewers are available.

Do **not** mark `analyze` (CodeQL) or any conditional scaffold/build matrix job directly required: those checks are not always emitted for all PRs. Do not mark a workflow name required when its jobs are conditional; use the stable gate job names above.

## Restore only if the live ruleset is missing or disabled

**Only if the existing active rule was deleted or disabled:** import the prepared JSON. GitHub supports `Settings → Rules → Rulesets → New ruleset → Import a ruleset`. Download [`policies/main-ruleset.json`](policies/main-ruleset.json), select it, review the four checks, ensure enforcement **Active**, and click **Create**. Only a repository administrator can finish this action; importing is not performed automatically by this commit.


1. Open [repository rulesets settings](https://github.com/GhaylStack/ghaylstack/settings/rules). Click **New ruleset → New branch ruleset**. Set enforcement **Active** and target **main**.
2. Require a pull request, 0 required approvals, and resolved conversations. Block deletion and force-pushing. Keep bypass list empty.
3. Require the four check names above, and require branches to be up to date before merge. Save and confirm the rule is Active.
4. Alternatively, from an authenticated GitHub CLI session **with repository admin rights**, at the repository root:

```sh
gh api --method POST repos/GhaylStack/ghaylstack/rulesets --input .github/policies/main-ruleset.json
gh api repos/GhaylStack/ghaylstack/rulesets --jq '.[] | {name, enforcement}'
```

Before POST, check for an existing equivalent ruleset to avoid duplicates.

## Windows acceptance scope

The independent `Windows consumer acceptance` job requires no repository checkout, tests downloads directly from the public NuGet registry, scaffolds in a Windows path containing spaces, compiles the generated server and both React apps, and runs the **real PowerShell `run-local.ps1 -CheckOnly`**.

**Important:** Standard GitHub-hosted Windows machines do not guarantee a running **Docker Desktop Linux engine**, which Ghayl's Aspire stack needs. On such a host the test verifies that the launcher correctly rejects the unsupported environment with an actionable Docker error; it does **not** claim that the API and containers launched successfully on Windows.

A full positive Windows runtime smoke test still needs a Windows device/VM with Docker Desktop running Linux containers (or a self-hosted Windows runner equipped that way). The previous Linux Aspire archive/runtime tests cannot substitute for that final OS-specific acceptance.

## حالة الحماية الحالية

قاعدة حماية `main` **مفعّلة بالفعل** منذ 5 ديسمبر 2026. لا تنشئ قاعدة مكررة؛ راجع [القاعدة الحالية](https://github.com/GhaylStack/ghaylstack/rules/28821437) أولًا.

## بعد التفعيل

لا يصبح الفرع `main` محميًا تلقائيًا بمجرد رفع ملفات الإعداد. يجب تفعيل القاعدة من GitHub Settings باستخدام حساب مسؤول المستودع. تعتمد القاعدة أربع فحوصات ثابتة، وتمنع الحذف وForce Push، وتفرض مراجعة التغييرات عن طريق Pull Request. فحص Windows يستعمل الحزم المنشورة على NuGet ويختبر تشغيل المشغّل إلى مرحلة فحص المتطلبات؛ التشغيل الكامل للحاويات على Windows يتطلب Docker Desktop بمحرك Linux فعليًا.
