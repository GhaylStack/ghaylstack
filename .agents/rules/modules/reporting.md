# Reporting module

Before changing reports, read src/Modules/Reporting/ and its Contracts. Check how Tickets, Workflows, Organizations and Auditing feed a report.

- Every aggregation and export must honor authenticated tenant and organization scope. Never return all-tenant data to a tenant user.
- Distinguish current state from event history and SLA deadlines; document time zone, currency, filtering and period boundaries.
- Protect CSV/spreadsheet/PDF downloads with normal permission checks and bounded query sizes.
- PDF/Chromium rendering has platform constraints; report missing runtime dependencies rather than disabling sandbox protections.
- Test data with at least two tenants, different departments and empty or high-volume periods.
