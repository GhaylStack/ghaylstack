# Arabic / English, design and accessibility

GhaylStack is bilingual **Arabic and English only**. RTL is a first-class requirement, not optional polish.

1. New customer-facing strings must be translated in existing localization resources for both languages. No raw English strings in Arabic routes.
2. Preserve the brand system and per-tenant theming in light and dark mode; do not replace official technology logos, colors or the approved Ghayl identity casually.
3. Use direction-aware layouts, logical CSS properties and mirrored positioning where semantically appropriate; never reverse numbers, dates, URLs or LTR code examples incorrectly.
4. Validate Arabic typography and alignment, mixed Arabic/English text, truncation, tables, mobile layouts and dialogs. Avoid duplicating marketing/mobile copy.
5. Respect prefers-reduced-motion and page visibility for decorative animation. Ensure focus states, keyboard operation, clear labels and accessible errors.
6. Check empty/loading/error states and locale-sensitive dates, currencies and numeral rendering; use installation currency configuration (including OMR where applicable).
7. Before claiming visual QA, inspect real screenshot/browser runs and report device/browser coverage honestly.
8. External docs site lives in a separate GitHub repository. Synchronize affected screenshots, strings and guides there through separately reviewed changes when authorized.

Validation: both English and Arabic routes, dark/light, narrow viewport, keyboard navigation, Playwright tests and no unintended layout shifts.
