# Public ecosystem compatibility

## Scope and evidence

This review covers the 15 public GhaylStack repositories in the organization inventory on 29 December 2026. The table pins each local checkout to ten characters of its Git commit. The platform reference is `8ba1565bde`. Evidence includes checked-in manifests, route definitions, host profiles, configuration, documentation and an installer preview. The last column lists **proposed checks** for a 2.0 candidate. Each product needs its own acceptance report.

| Repository | Revision | Integration surface | First check for a candidate |
| --- | --- | --- | --- |
| ghaylstack | `8ba1565bde` | Source template, CLI, API, Admin, Dashboard and optional mobile | Generate a renamed application with and without mobile. Build after removing access to the template source. |
| ghayl-ai | `370fc9981d` | Knowledge, meetings and automation | Open an Arabic knowledge result in two organizations. Check citations, revision visibility and access after switching tenants using local fixtures. |
| ghayl-fleet | `5c83835acc` | Fleet bookings and mobile | Submit overlapping reservations, then switch accounts on the device. Check conflict handling and data isolation. |
| ghayl-assets | `423a2c7d48` | Asset custody and maintenance | Transfer custody across authorized locations. Check the former custodian's access and the audit trail. |
| ghayl-docs | `b37e51cfb3` | Correspondence and attachments | Replace an attachment and verify the original version remains accessible only to authorized readers. |
| ghayl-flow | `66cf80a70b` | Purchase approvals | Let a delegation expire and recheck pending actions, history and deadlines. |
| ghayl-geo | `886f62afbe` | Field inspections and layers | Import points near a boundary. Verify proximity results and organizational scope on the map and in exports. |
| ghayl-insight | `1cb96d29f8` | Imports and summaries | Reconcile totals with the accepted rows after a partial import, including a duplicate. |
| ghayl-projects | `2053472562` | Planning, capacity and dependencies | Move a task across a dependency and check overlap warnings, dates and permissions. |
| ghayl-shield | `12bc19a1b4` | Risk reviews and evidence | Revoke a reviewer's access and check both the review page and evidence download. |
| ghayl-studio | `a728af52ef` | Form design and submissions | Publish a second revision and open an earlier submission against its original definition. |
| ghayl-pilot | `c807b73269` | Optional Dashboard source installer | Preview the candidate, inspect planned paths, then verify protected navigation and both locales in a disposable checkout. |
| ghayl-frames | `ee104f066b` | Standalone offline editor and CLI | Open a saved project offline and compare track timing after a round trip through the matching release. |
| GhaylStack.github.io | `ae3cfccb82` | Bilingual installation guides and search | Follow Arabic and English installation links for the same release and check generated search entries. |
| .github | `cf379abb75` | Organization profile and download links | Match the advertised source archive and product links to the intended tags. |

## Where integration can break

### Detached applications and versions

The `.ghayl-foundation.json` files in Assets, Docs, Flow, Geo, Insight, Projects, Shield and Studio record template version `1.1.0` and source commit `8de49efb83121816f5842628946ce6a6096fc94b`. The source comparison from that commit to `8ba1565bde` includes organization assignments, both organization translation catalogs, client lockfiles, central package versions and CLI generation behavior. A matching template version alone cannot establish parity. Review each product's changes against that recorded starting point. Preserve product routes and existing migration history when adopting a fix.

Fleet's `UPSTREAM.md` records `v1.0.1` at `ab30f33d85d927508c0e897ba56350949db76107` with mobile enabled. It records SDK `11.0.100` at generation. Its current `global.json` specifies `11.0.101`. Of the eleven .NET checkouts, only AI still specifies `11.0.100`. The other ten specify `11.0.101`. Fleet's central Microsoft.Playwright version is `1.66.0` versus `1.65.2` in the other ten. Resolve the SDK and browser tooling from each checkout, and capture actual versions in test results.

Only the platform and Fleet contain `clients/mobile`. Both read `MOBILE_BUNDLE_ID` and `MOBILE_ANDROID_ID` in `app.config.ts`. Verify application IDs, deep links and restored sessions per product. Fleet has no separate PDF worker project under `src/Host`. Discover available hosts before applying a platform launch or packaging checklist.

### Parallel startup and session boundaries

The eleven .NET checkouts share launch defaults. The API profiles use ports 5030 and 7030, AppHost uses 15888 and 15036, and the Vite development scripts request 5173 for Admin and 5174 for Dashboard. Concurrent instances can collide or move to an unexpected port. Run serially or assign distinct origins and data stores. Confirm the actual origins in runtime config, allowed origins, redirects and the Admin handoff target before testing.

Each portal's `src/auth/token-store.ts` uses product and portal names in its storage keys. Keep those namespaces when generating a product. Check sign-out, expiry and tenant changes across tabs and portal origins. Confirm the API independently enforces tenant and organization permissions for each protected operation.

### Runtime configuration

The eight applications with foundation manifests omit `dashboardUrl` in Admin's `public/config.json` and `demoMode` in Dashboard's. Their `src/env.ts` contracts allow a nullable handoff destination with a localhost fallback in development only. Demo mode requires explicit enablement. The platform's checked-in development settings supply a localhost destination and enable demo mode. A shared config replacement can redirect operators to the wrong product or turn on demonstration features. Test missing, invalid and explicit destinations in production-mode builds with synthetic tenant data.

AI's Dashboard defaults to `ar-OM` and `acme`. The platform defaults to `en-US` and `root`. Preserve the application's own settings. Exercise both reading directions, keyboard navigation, narrow screens, light and dark themes, and branding after switching accounts. Confirm that a stored language preference cannot change the active tenant.

### Pilot installer compatibility

Pilot 1.2.0 documents support for a clean GhaylStack `v1.1.0` Dashboard. Its installer expects the package `@ghaylstack/dashboard` and specific source locations for routing, navigation and common translations. A route may work in the browser while an installer for an older layout can no longer place its changes.

The following preview ran with Node `26.15.0` from the directory containing the public checkouts, substituting each .NET checkout for the target. Pilot's instructions recommend Node 24.

```sh
node ghayl-pilot/stack/install.mjs ghaylstack --check
```

| Target | Observed preview |
| --- | --- |
| Platform `8ba1565bde` | Exit 0. Ten paths proposed. |
| AI, Fleet and the eight applications with foundation manifests | Exit 1 on each. Their renamed Dashboard package identities fail the source-root check. This matches the installer's documented scope. |

The preview wrote no files. The next integration test should use an isolated candidate checkout, inspect the diff and confirm that a second preview lists zero pending changes after installation. Check direct access to `/pilot` with and without `Permissions.Dashboard.View`, navigation in both languages and rejection of an unsupported plan. Keep the preview local and avoid granting desktop or audio access. Preserve product package names when assessing support for generated applications.

### Tooling and publication

The Dashboard manifests accept Node `^20.19.0 || >=22.13.0`. Pilot requires at least `22.13.0` and Frames 1.3.0 requires at least `22.19.0` for its Node tooling. A runner suitable for the web portals can therefore fall below the Frames minimum. Node 24 satisfies the declared ranges. Test the offline editor separately from the CLI and the authenticated portals.

The organization profile and website refer to platform `v1.1.0`. The template guide in `templates/README.md` still references `1.0.2` while the CLI guide references `1.1.0`. Dashboard API-key help and its browser test reference the older repository path `ghaylstack/dotnet-starter-kit`. Check the intended destination and update the help and its expectation together if the destination changes. Retain historical generation records. Reconcile package versions, archives, bilingual instructions and search results before advertising a new release.

## Verification boundary

This review did not install the integration, run application builds or browser suites, start services, migrate databases, test devices, access hosted links or publish changes. For each future run, record the exact candidate and consumer commits, resolved tool versions, configuration profile, checks executed, outcomes and skipped targets. Use disposable test data and remove credentials from reports.
