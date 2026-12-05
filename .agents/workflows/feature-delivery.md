---
description: Deliver a feature through API, permissions, UI, tests, docs and controlled deployment.
---

# Full feature delivery

Phase 1 — Scope: identify the user journey, module owner, roles, tenant/organization boundaries and Arabic/English acceptance criteria. Ask whether existing capability can be extended.

Phase 2 — Design: plan Contracts, feature handler/validator, endpoint permissions, persistence, migrations, events, Admin/Dashboard/mobile relevance and rollback. If project scope crosses teams, allocate non-overlapping ownership via parallel-work.md.

Phase 3 — Implement: prefer one vertical slice end-to-end. Use add-feature or add-module skill, then add-react-page or add-mobile-screen only when relevant.

Phase 4 — Verify: backend/architecture, negative security tests, data migration, web builds/Playwright, bilingual and dark/light validation, device-specific mobile checks if exercised. Do not substitute a mocked browser test for live data verification.

Phase 5 — Document: update changelog, README and external docs repository when authorized, preserve licenses/third-party notices, open focused PR and wait for protected checks.

Phase 6 — Handoff: attach commit, testing matrix, demonstrations, remaining risks and deployment/rollback instructions. No launch/publish without explicit owner approval.
