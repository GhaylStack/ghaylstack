# Supported configurations and limitations

The 1.1.0 scope covers the API, Admin, Dashboard, CLI and starter template. The mobile source includes Android and iOS targets. Both launched in emulators or simulators. Android also exercised the test backend. Physical-device secure storage, system notification delivery after termination, and native ARM64 host operation require separate verification. [Mobile evidence](clients/mobile/README.md).

* In the Windows export check the Arabic invoice rendered legibly but common extractors returned no Arabic letters. Verify search, copying and screen-reader access in the target PDF viewer.
* PDF generation for invoices and reports requires Windows or a Linux installation that permits sandboxed Chromium. Pin the browser to Microsoft.Playwright in the source. For restricted hosts, try the [private PDF worker](docs/PDF-DEPLOYMENT.md). Local rendering on Fargate remains unsupported. The external worker has not been validated on AWS.
* The two web apps and mobile app use the currencies configured by the installation. The Omani rial is displayed using its ISO code OMR.
* Store distribution needs platform-specific signing and provisioning. iOS visual and device acceptance requires Apple hardware or an iOS simulator. A successful Android build does not establish iOS readiness. Closed-app remote push delivery requires separately provisioned platform services and end-to-end validation.
* The mobile build graph includes minimatch through the Expo fingerprint tool. Check the locked versions and current advisories before building third-party projects or using untrusted build inputs. The transitive gensync beta is a Babel build-time dependency.

* pgAdmin and RedisInsight are excluded from the production resource graph. Both require an explicit opt-in for a local Development run. The bundled pgAdmin Python dependencies have outstanding advisories. RedisInsight 3.10.2 is an opt-in development tool and carries a cross-spawn advisory. A helper left running by an older installation has its own lifetime. Stop that instance when retiring it. Valkey is independent of this option.
* GhaylStack builds the PostgreSQL 18.7 Alpine image on Linux/amd64 with ICU. Each existing installation needs a logical migration and an ordering check against its own data before cutover. See [image and migration instructions](deploy/docker/postgres/README.md).
