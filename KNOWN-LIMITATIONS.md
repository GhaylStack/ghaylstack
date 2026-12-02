# Supported configurations and limitations

* PDF generation for invoices and reports requires Windows or a Linux installation that permits sandboxed Chromium. Pin the browser to Microsoft.Playwright in the source. AWS Fargate PDF generation is currently unsupported. Cloud deployment definitions remain available.
* The two web apps and mobile app use the currencies configured by the installation. The Omani rial is displayed using its ISO code OMR.
* Store distribution needs platform-specific signing and provisioning. iOS visual and device acceptance requires Apple hardware or an iOS simulator. A successful Android build does not establish iOS readiness. Closed-app remote push delivery requires separately provisioned platform services and end-to-end validation.
* The mobile build graph includes minimatch through the Expo fingerprint tool. Check the locked versions and current advisories before building third-party projects or using untrusted build inputs. The transitive gensync beta is a Babel build-time dependency.

* Development tools and container base images have separate vulnerability lifecycles. Keep RedisInsight and database administration interfaces on a trusted development network. RedisInsight 3.10.2 still carries an upstream cross-spawn advisory. The PostgreSQL 18 Alpine development image scan also flags the Go standard library bundled in its gosu utility.

* AppHost pins PostgreSQL 18.7 and pgAdmin 9.19.0. The assessed PostgreSQL image still has critical findings in its bundled components. Review the exact image digest and current advisories before deploying.
