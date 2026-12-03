# Supported configurations and limitations

Version 1.0 covers the server, both web applications and the project template. The optional mobile client is experimental. Device acceptance remains pending. The .NET 11 STS support window ends on 14 November 2028. Apply servicing patches and plan an upgrade before that date.

* PDF generation for invoices and reports requires Windows or a Linux installation that permits sandboxed Chromium. Pin the browser to Microsoft.Playwright in the source. AWS Fargate PDF generation is currently unsupported. Cloud deployment definitions remain available.
* The two web apps and mobile app use the currencies configured by the installation. The Omani rial is displayed using its ISO code OMR.
* Store distribution needs platform-specific signing and provisioning. iOS visual and device acceptance requires Apple hardware or an iOS simulator. A successful Android build does not establish iOS readiness. Closed-app remote push delivery requires separately provisioned platform services and end-to-end validation.
* The mobile build graph includes minimatch through the Expo fingerprint tool. Check the locked versions and current advisories before building third-party projects or using untrusted build inputs. The transitive gensync beta is a Babel build-time dependency.

* pgAdmin and RedisInsight are excluded from the production resource graph. Both require an explicit opt-in for a local Development run. The bundled pgAdmin Python dependencies have outstanding advisories. RedisInsight 3.10.2 is an opt-in development tool and carries a cross-spawn advisory. A helper left running by an older installation has its own lifetime. Stop that instance when retiring it. Valkey is independent of this option.
* GhaylStack builds the PostgreSQL 18.7 Alpine image on Linux/amd64 with ICU. Each existing installation needs a logical migration and an ordering check against its own data before cutover. See [image and migration instructions](deploy/docker/postgres/README.md).
