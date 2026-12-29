# Product roadmap

## API access

The API keys page describes a planned capability. Personal access tokens and service credentials cannot be created, rotated or revoked from the portal today. Continue using the sign-in flows supported by your application. Never paste a password, refresh token or signing key into a project issue.

A future implementation must bind each credential to an organization and an explicit scope. Acceptance requires expiration and revocation, a rotation procedure, redacted audit records and tests that deny access to other organizations. The portal must display permissions and expiry before the user confirms an action. No release date is committed.

## Upgrade readiness

Release reviews cover bilingual navigation, keyboard control, screen reader feedback and the behavior of existing integrations. A candidate must preserve current routes, permissions, protected data and attachments. Upgrade and rollback are exercised on isolated data before an owner can authorize release.

Use the security reporting instructions of the repository that hosts your deployment to share confidential findings.
