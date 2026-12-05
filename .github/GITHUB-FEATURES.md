# GitHub Free features for GhaylStack / ميزات GitHub المجانية لغيل

This is an **operational checklist**, not a claim that every platform switch is active. Repository status was inspected on 2026-12-05. Use only GitHub features available to public repositories without purchasing add-ons; review current usage limits and terms before enabling metered workflows.

## Verified already available / متوفر بالفعل

- Public repository, GitHub Issues, Discussions and Projects **feature flag** (a project board itself was not verified).
- Active `main` ruleset: pull requests, squash-only, no force push/deletion, and four required checks (Backend, Frontend, Template Smoke, Windows consumer).
- GitHub Actions, CodeQL for C#, GitHub Releases, source/license notices, and separate GitHub Pages website.
- The published v1.0.2 CLI/template live on NuGet.org. No private runtime NuGet packages are required to own the generated source.
- Two issue templates existed as Markdown; this change converts them to bilingual forms and adds a documentation form, support and accessibility guidance.

## Added by this change / يضاف عبر هذا التحديث

- `.github/dependabot.yml`: weekly review-only proposals for NuGet, both React apps, cautious Expo mobile patches, and GitHub Actions; no auto-merge, major version upgrades require deliberate review. These schedules take effect **after merging to the default branch**. Security updates/alerts are independent repository settings.
- Structured issue forms, with required reproduction/acceptance details, privacy checks, and automatic assignment of existing issue labels (bug, enhancement, documentation).
- Native GitHub-generated release-note categories in `.github/release.yml` using the repository's existing labels. These are applied only when a maintainer explicitly chooses **Generate release notes** for a future release.
- Separate JavaScript/TypeScript CodeQL analysis for `clients/**` on relevant pull requests and weekly schedule. The existing C# CodeQL job and its release-gating name are preserved. The new scan needs to finish successfully before anyone assumes coverage is active.
- Help/security routing to Discussions and the repository security policy.
- Community support and accessibility guidance in English and Arabic.
- Bilingual README visibility for GitHub's four protected CI checks and the two public NuGet package versions using lightweight status/version badges.

## GitHub settings requiring a maintainer / إعدادات تتطلب مدير المستودع

1. **Template repository** (currently OFF): open [Settings → General](https://github.com/GhaylStack/ghaylstack/settings), check **Template repository**, and verify **Use this template** appears. **Important:** this copies the original repository with its original project names. For a correctly renamed app with configuration, prefer `g new MyCompany` from NuGet.
2. **Dependency security:** open [Settings → Advanced Security](https://github.com/GhaylStack/ghaylstack/settings/security_analysis). Check/enable the dependency graph, Dependabot alerts and Dependabot security updates. These switches were **not verified** by the repository-content API; do not infer their state from the presence of `dependabot.yml`.
3. **Private vulnerability reporting:** at the same Security settings, enable the dedicated private reporting feature if it is not already active. The `SECURITY.md` policy exists, but does not itself enable private submission.
4. **GHCR containers (optional):** publishing steps for `ghaylstack-api` and `ghaylstack-db-migrator` already exist in `backend.yml`, behind repository variables and a release gate. Do not turn on publishing or claim images exist without validating permissions, registry visibility and runtime behavior first.
5. **GitHub Projects:** Projects is available at the repo level; create a real board only if you want to track issues and releases. Do not claim a board exists based on the feature flag.
6. **Packages and usage limits:** public CI/repositories and key community/security features are available free subject to GitHub's current policies. Do not enable paid GitHub Advanced Security add-ons or surprise metered infrastructure.

The connected GitHub App can edit repository files and open PRs, but cannot change administrator-only repository settings. Avoid duplicate rulesets: `main` is already actively protected.

## References / المصادر

- [GitHub Free plans](https://docs.github.com/en/get-started/learning-about-github/githubs-plans)
- [Create a template repository](https://docs.github.com/en/repositories/creating-and-managing-repositories/creating-a-template-repository)
- [Dependabot configuration](https://docs.github.com/en/code-security/how-tos/secure-your-supply-chain/secure-your-dependencies/configure-version-updates)
- [Private vulnerability reporting](https://docs.github.com/en/code-security/how-tos/report-and-fix-vulnerabilities/configure-vulnerability-reporting/configure-for-a-repository)
- [Community health files](https://docs.github.com/en/communities/setting-up-your-project-for-healthy-contributions/creating-a-default-community-health-file)
