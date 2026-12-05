---
description: Read-only security review focused on authorization, tenancy, sensitive data, supply chain and deployment.
---

# Security audit

Scope files and modules first; read security.md and tenant-isolation rules.

- Check endpoints and handlers for missing permission metadata, unauthorized read/write paths, spoofed tenant or organization selectors and privilege escalation.
- Review database query filters, cache keys, background jobs, SSE/SignalR, presigned files, exports, PDF worker and webhooks for cross-tenant leaks.
- Inspect logs and test data for credential or personal-information disclosure; redact evidence.
- Check CI workflow permissions, dependency updates, package ownership, source attribution and accidental deployment of dev-only services.
- Review exposed configuration separately from code logic; a sanitized example must never be mistaken for production secrets.
- Link evidence to exact code and test locations; recommend negative tests where gaps exist. Do not run exploit attempts against production or published third-party systems.
- Follow SECURITY.md for privately reporting vulnerabilities. Never disclose exploit details in public issues.

Output: severity-ranked findings, proven impact vs hypothesis, tested scenarios, remediation plan, and follow-up verification requirements.
