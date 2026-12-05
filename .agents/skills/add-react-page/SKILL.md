---
name: add-react-page
description: Add a role-aware page to admin or dashboard while preserving bilingual RTL, tenant theming and Playwright coverage.
argument-hint: "[admin|dashboard] [Route]"
---

# Add a React page

Read .agents/rules/frontend-admin-dashboard.md, localization-and-design.md and tenants-and-permissions.md.

1. Identify whether this page belongs in clients/admin (operator) or clients/dashboard (tenant). A page with administrative actions must not silently appear in tenant navigation.
2. Inspect src/routes.tsx, existing src/pages/, src/api/ and src/locales/ for the same pattern. Reuse established components and query/data fetching.
3. Add typed API binding. Handle 401/403, empty, loading, error and retry states without exposing sensitive data in client logs.
4. Gate the route and actions in the UI for clarity, while maintaining server permission checks as the source of truth.
5. Add Arabic and English keys, RTL layout verification and theme parity; check labels, keyboard navigation and small screens.
6. Add relevant Playwright coverage. If the test uses mocked network responses, state that fact; do not claim actual backend integration.
7. Run npm ci, build, lint and focused browser suite for the changed app. Review rendered UI in both languages and both themes before visual acceptance.

**Exit:** route URL, permission matrix, translations, screenshots or inspected browser evidence, and actual test results.
