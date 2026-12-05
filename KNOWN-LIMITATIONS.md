# Supported platforms and prerequisites

GhaylStack v1.0.2 is the stable release of the .NET backend, Admin, Dashboard, CLI and project template. The optional Expo mobile application remains an experimental component.

## Platform support

- **Backend and web:** .NET 11, compatible Node.js, Docker and the documented PostgreSQL 18.7 configuration.
- **Mobile:** The experimental client has automated tests and an Android emulator test record. Deployment to physical iOS/Android devices requires separate signing, provisioning and platform verification.
- **PDF:** Chromium-backed PDF rendering requires a compatible browser installation and sandboxing. See [PDF deployment](PDF-DEPLOYMENT.md) for supported deployment patterns, including the optional private worker.
- **Cloud infrastructure:** Review hosting-specific network access, TLS, identity secrets and data migrations before deploying.

## Dependencies and production preparation

Keep the checked-in package locks and images aligned with their release. Review dependency advisories and the [security policy](SECURITY.md) before production deployment.

The optional pgAdmin and RedisInsight developer tools are not required by the production configuration. Existing PostgreSQL installations need a reviewed database migration and backup before adopting the supplied image.

For local setup, see [START-HERE.md](START-HERE.md); for production, see [HTTPS deployment](docs/DEPLOY-HTTPS.md).
