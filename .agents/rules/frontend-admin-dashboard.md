# React web clients

Paths: clients/admin and clients/dashboard. Both use React 19, TypeScript, Vite, React Router, TanStack Query and existing localization files.

- Inspect the target app's src/api/, src/routes.tsx, src/pages/, src/components/, src/locales/ and auth handling before creating a new page or hook.
- Admin is an operator-facing console. Dashboard is tenant-facing: do not copy admin capabilities into an organization portal without permission analysis.
- Keep API calls through existing client helpers, request types and query-key conventions; propagate tenant/authorization context.
- Never ship fake UI-only permissions; backend is authoritative. Verify organization-themed state clears on logout/impersonation.
- Add English and Arabic resources together, then exercise RTL, mobile width, loading/empty/error states, light/dark and keyboard navigation.
- Use existing design components and tokens; avoid introducing large UI libraries or duplicate component systems when a reusable pattern exists.
- Preserve performance by lazy loading where appropriate, minimizing unnecessary polling and honoring reduced-motion.
- Respect the current lockfile and Node engines; do not add dependencies without license/security review.

Commands from the repository root:

    npm ci --prefix clients/admin
    npm run build --prefix clients/admin
    npm run lint --prefix clients/admin
    npm ci --prefix clients/dashboard
    npm run build --prefix clients/dashboard
    npm run lint --prefix clients/dashboard

Relevant E2E suites use Playwright/Chromium. If tests mock APIs, do not claim a full live-backend end-to-end proof.
