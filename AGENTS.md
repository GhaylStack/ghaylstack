# GhaylStack — Agent Guide / دليل الوكلاء

This is the canonical, tool-neutral development guide for GhaylStack. اقرأ القواعد ذات الصلة قبل تعديل أي جزء من غيل. Keep rules concise here; consult the specialized documents under .agents/rules/ before changes and apply .agents/skills/ and .agents/workflows/ when appropriate.

**Scope:** guidance for humans and assisted coding tools, not an autonomous background service. An agent must verify facts, commands and tests; documenting a task is not proof that it was executed.

## Product contract

- Enterprise-ready source-owned modular monolith: .NET 11, EF Core 11, ASP.NET Core, Aspire 17, PostgreSQL 18.7, Valkey, RustFS and two React / TypeScript / Vite web clients.
- The operator app is clients/admin; the organization portal is clients/dashboard. Both must support Arabic RTL and English, light/dark themes and per-tenant branding.
- Optional clients/mobile uses Expo / React Native. Report validated targets and the remaining hardware tests. Never claim iOS or physical-device validation without a real test report.
- Distinct product modules currently include Identity, Multitenancy, Organizations, Workflows, Reporting, Auditing, Billing, Catalog, Chat, Files, Notifications, Tickets and Webhooks.
- This is detached, source-owned code. The starter template and g CLI may generate an application, but the generated app has no runtime dependency on the template package. Do not replace owned modules with black-box runtime packages.
- Only Arabic and English are supported in product localization. Do not introduce additional languages or hidden paid services. Preserve third-party license and attribution files.

## Repository map

| Area | Location |
| --- | --- |
| Shared cross-cutting code | src/BuildingBlocks/ |
| Business modules and Contracts projects | src/Modules/ |
| API, Aspire, DbMigrator, migrations and PDF worker | src/Host/ |
| Unit, integration and architecture tests | src/Tests/ |
| Operator React web | clients/admin/ |
| Organization React web | clients/dashboard/ |
| Experimental Expo mobile | clients/mobile/ |
| Docker/Terraform/deployment infrastructure | deploy/ |
| CLI for maintainers | src/Tools/CLI/ |
| Template definition and package allowlist | .template.config/, templates/ |
| Public documentation site | Upstream project website: https://ghaylstack.github.io/ (separately maintained) |

## Non-negotiable engineering boundaries

1. Follow existing module conventions, versioned features and Contracts. Never reference another module's runtime assembly directly. Check architecture tests.
2. Do not modify src/BuildingBlocks/ unless the task explicitly justifies a cross-module change, names affected consumers and includes regression verification.
3. Preserve tenant isolation and organizational scope in queries, notifications, audit records, file policies, chat, workflows and exports. No implicit cross-tenant admin access.
4. Keep authorization checks server-side. A hidden UI control is not security. No hard-coded credentials, sample production secrets or unchecked storage links.
5. DbMigrator owns database migration and seeding. Do not apply migrations from API startup or alter historical migrations in place.
6. Keep .NET package versions, npm lockfiles, SDK version and PostgreSQL image choice coherent. Do not silently upgrade a major version.
7. All UI changes must consider Arabic RTL, English, accessibility, narrow screens and tenant themes. Use existing translations and visual tokens.
8. Follow privacy and safety standards: never place secrets, private data or real customer screenshots in issues, commits, AI prompts or test fixtures.
9. Preserve LICENSE, NOTICE, THIRD-PARTY-NOTICES.md, licenses/ and source attribution; don't erase upstream notices.
10. Only claim tests you actually ran or whose GitHub Actions result you verified. Report tests that were skipped and why.

## Before any change

1. Read the affected code and its nearest tests; inspect current main and open PRs.
2. Read the matching files from the rules index below. Prefer extending an existing module over inventing a duplicate service.
3. Make a small plan with exact file ownership and acceptance criteria. For parallel work, use .agents/workflows/parallel-work.md.
4. Work on a branch and a focused PR. Never bypass active main protection or merge a failing required check.

## Rules index — read based on the change

| Area | Read |
| --- | --- |
| Modules, contracts, registration | .agents/rules/architecture.md |
| Authentication, authorization, secrets | .agents/rules/security.md |
| Tenant data, organizations, scopes | .agents/rules/tenants-and-permissions.md |
| EF Core, PostgreSQL and migrations | .agents/rules/database-and-migrations.md |
| Arabic/English, accessibility and theming | .agents/rules/localization-and-design.md |
| Admin/Dashboard React | .agents/rules/frontend-admin-dashboard.md |
| Expo Android/iOS | .agents/rules/mobile-experimental.md |
| Outbox, realtime and background work | .agents/rules/eventing-and-jobs.md |
| Tests, CI and confidence claims | .agents/rules/testing-and-ci.md |
| g CLI, template packaging and release | .agents/rules/distribution-and-releases.md |
| Module-specific domain checks | .agents/rules/modules/ |

## How to choose a playbook

- Add an existing-module feature: .agents/skills/add-feature/SKILL.md
- Add a distinct business module: .agents/skills/add-module/SKILL.md
- Add a React feature: .agents/skills/add-react-page/SKILL.md
- Add or change a migration: .agents/skills/create-migration/SKILL.md
- Add a mobile experience: .agents/skills/add-mobile-screen/SKILL.md
- Prepare versioned distribution: .agents/skills/release-check/SKILL.md
- Review code, deliver across disciplines, collaborate or audit: .agents/workflows/

## Verification map

- dotnet build src/GhaylStack.slnx -c Release -warnaserror
- dotnet test src/GhaylStack.slnx -c Release (integration tests may require Docker)
- npm ci --prefix clients/admin; npm run build --prefix clients/admin
- npm ci --prefix clients/dashboard; npm run build --prefix clients/dashboard
- npm run lint --prefix clients/admin; npm run lint --prefix clients/dashboard
- npm test --prefix clients/mobile; npm run typecheck --prefix clients/mobile; npm run lint --prefix clients/mobile (only when mobile is affected)
- python templates/manifest.py --check (maintainer checkout; distribution changes)
- Follow DEVELOPMENT.md for Playwright, API and source-template validation. Do not run migration/seed commands against production.

## PR and release expectations

In the upstream starter repository, main is protected by required checks: Backend CI, Frontend CI, Template Smoke Test and Windows consumer acceptance. Generated applications must configure their own branch protection; these checks are **not** automatically installed in another GitHub repository. Hosted Windows acceptance validates installation, build and launcher preflight, not the full Docker Desktop runtime.

Before merging: list exact commands and results, migration/security impact, documentation/site synchronization, Arabic/English impact, generated-project behavior and any limitations. Releases, NuGet publication, GitHub Packages or public-site publication require explicit authorization and their own gates.

## Generated projects

This agent guidance may be included in future generated applications. Treat current files as a technical map, not a promise of current package availability; earlier published NuGet releases (including v1.0.2) are immutable. In a generated app, adapt its brand and use its own project names and deployment settings; maintainer-only packaging actions apply only when the corresponding paths exist.
