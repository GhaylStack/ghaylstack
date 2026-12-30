# Current distribution notes

Keep this supplement together with the complete original notices below. The version details in this supplement take precedence for the components it covers. All copyrights, license terms, modification notices and source offers remain in effect.

## Dependency versions

### Reading the inventories

The [current dependency records](licenses/current/README.md) describe the full source tree, including development and test packages. The root CSVs under `licenses/` retain the earlier records and their original evidence links. Check the selected template options, resolved dependencies and actual distribution contents before relying on either set. Unresolved license and archive checks remain open.

### Optional RedisInsight image

The [maintenance image build](deploy/docker/maintenance/Dockerfile) pins the following versions. The original notice records older versions of minimatch, @isaacs/nonrecursive-glob-match and brace-expansion.

The optional RedisInsight 3.10.2 image services cross-spawn 7.1.2, Engine.IO 6.6.13, Socket.IO Adapter 2.5.9, ws 8.23.0 and qs 6.16.1. The build checks each npm archive SHA-512 and retains its license in the installed module directory. The serviced RedisInsight image reuses its packaged Babel Runtime 7.29.7 and file-type 21.3.4 (MIT). The TypeORM dependency tree uses glob 14.0.6, minimatch 11.0.31, path-scurry 3.0.0, lru-cache 11.6.0 and @isaacs/nonrecursive-glob-match 1.1.14 (Blue Oak Model License 1.0.0), plus brace-expansion 5.1.6 and balanced-match 4.0.4 (MIT). The build verifies the added npm archives against pinned SHA-512 digests and retains their licenses.

### Finbuckle package version clarification

The 10.2.0 binary version in the preserved text below is outdated. Both the baseline and the current project select version 10.2.1 for these binaries. The two locally compiled adapter sources retain their 10.2.0 attribution and modification notices. The current central [package declarations](src/Directory.Packages.props) select 10.2.1 for the three binary packages below.

| NuGet package | Version | License expression in the package |
| --- | --- | --- |
| [Finbuckle.MultiTenant](https://www.nuget.org/packages/Finbuckle.MultiTenant/10.2.1) | 10.2.1 | Apache-2.0 |
| [Finbuckle.MultiTenant.Abstractions](https://www.nuget.org/packages/Finbuckle.MultiTenant.Abstractions/10.2.1) | 10.2.1 | Apache-2.0 |
| [Finbuckle.MultiTenant.AspNetCore](https://www.nuget.org/packages/Finbuckle.MultiTenant.AspNetCore/10.2.1) | 10.2.1 | Apache-2.0 |

The three 10.2.1 archives identify [the same upstream revision](https://github.com/Finbuckle/Finbuckle.MultiTenant/commit/fcb24bb18470898e9ec9f808643b9689cb6cc211). This clarification preserves the original notices and does not change any license or dependency.

## Browser distributions

Both portals ship the unmodified Lucide and Feather notices at /licenses/lucide-react/LICENSE. Production builds also generate /licenses/bundled-dependencies.txt from the modules included by Vite. Include these files and the public font directories when copying, serving or packaging a portal. Check that the response is the notice itself and that the reverse proxy does not substitute the application HTML. Review the generated list against the lockfile and shipped assets after dependency changes. The generated bundle index does not cover unrelated assets or dynamically loaded third-party services.

---

**Historical notices**

The following text is preserved in full from the baseline revision 8ba1565bdec4e6360fae0c0ca2978efc185b7490. See the current distribution notes above for version corrections and browser distribution requirements.

# Third-party notices

The root LICENSE applies to the original starter and to GhaylStack contributions for which the project holds the rights. The original copyright and MIT permission notice remain in that file. Dependency publishers retain their rights. Repackaging libraries, browser binaries, typefaces or container layers carries the terms of those particular components.

## Components shipped in the source tree

- The original starter code and contributions are covered by the notices in [LICENSE](LICENSE).
- Tajawal font, the Tajawal Project Authors. Keep the SIL Open Font License with the mobile font files and embedded report fonts. See [Tajawal font license](licenses/Tajawal-OFL.txt).
- Mobile navigation icons retain the upstream notices included with the assets. See [navigation icon license](licenses/mobile-navigation-LICENSE).
- The web clients bundle Tajawal and use Lucide icons from the npm lockfiles. Figtree, Outfit, JetBrains Mono and the optional Dashboard fonts are served locally. Their SIL Open Font Licenses and asset provenance accompany each portal in [Admin fonts](clients/admin/public/fonts/) and [Dashboard fonts](clients/dashboard/public/fonts/). Keep the Lucide notices alongside distributed builds.
- The geometric G and its supplied application variants identify GhaylStack. The code license grants no separate trademark rights. Monetary values in Omani rial use the ISO code OMR.

## Dependencies installed by developers

[NuGet inventory](licenses/nuget-licenses.csv) records project relationships, package versions, expressions and package-relative license filenames. [npm inventory](licenses/npm-licenses.csv) records each locked occurrence, including development-only dependencies. [Legacy NuGet evidence](licenses/legacy-licenses.json) lists sources checked when package metadata lacks a modern license declaration. File-based declarations refer to the license in the corresponding package.

Microsoft.NETCore.Platforms 1.1.0 and NETStandard.Library 1.6.1 each include the Microsoft .NET Library License and ThirdPartyNotices.txt in their original NuGet archives. The former supplies a runtime identifier graph and the latter is a metapackage. Both are restored separately by NuGet. Retain the package terms and follow their distribution conditions when redistributing these components with an application. [Platforms package notices](licenses/packages/Microsoft.NETCore.Platforms/1.1.0/) · [NETStandard package notices](licenses/packages/NETStandard.Library/1.6.1/).

PDF uses Microsoft.Playwright and its matching Chromium installation. The Microsoft.Playwright .NET binding declares MIT. Its bundled JavaScript driver uses Apache-2.0. Preserve those notices and the browser's own license and component credits when distributing an image or browser. Chromium contains multiple third-party components with their own licenses. [Playwright license](https://github.com/microsoft/playwright/blob/main/LICENSE) · [Chromium licenses](https://www.chromium.org/developers/how-tos/credits/).

Docker configuration references third-party images. They are downloaded separately. Review their image and OS-package notices before mirroring them. PostgreSQL uses the PostgreSQL license, Valkey uses BSD-3-Clause and RustFS source uses Apache-2.0. RedisInsight is a development sidecar with separate Redis terms. Cloud SDKs, container runtimes, Android SDK tools and Apple's toolchain have their own distribution and service terms. The source distribution does not include those tools or their images.


## Package-specific terms

[Packaged license files](licenses/packages/) preserve notices for dependencies whose NuGet metadata points to a file. Hangfire offers LGPL v3 or later alongside a separate commercial licensing option. Organizations choosing LGPL must meet its notice, library modification and redistribution requirements when distributing binaries. Microsoft.Data.SqlClient.SNI.runtime and Microsoft.Identity.Client.NativeInterop use Microsoft-specific terms. SQLite itself is public domain. The Sonar C# analyzer used at build time has the Sonar Source-Available License with restrictions on competing products. It is not a runtime service of the application. Read each package's own license before redistributing its binaries.

The RedisInsight 3.10.2 source license includes the Server Side Public License. Review RedisInsight's terms separately for hosted services and redistribution. The GhaylStack source kit contains the development sidecar reference, not a RedisInsight image. [Versioned RedisInsight license](https://github.com/redis/RedisInsight/blob/3.10.2/LICENSE).

The optional RedisInsight 3.10.2 image services cross-spawn 7.1.2, Engine.IO 6.6.13, Socket.IO Adapter 2.5.9, ws 8.23.0 and qs 6.16.1. The build checks each npm archive SHA-512 and retains its license in the installed module directory. The serviced RedisInsight image reuses its packaged Babel Runtime 7.29.7 and file-type 21.3.4 (MIT). The TypeORM dependency tree uses glob 14.0.6, minimatch 11.0.12, path-scurry 3.0.0, lru-cache 11.6.0 and @isaacs/nonrecursive-glob-match 1.1.0 (Blue Oak Model License 1.0.0), plus brace-expansion 5.0.12 and balanced-match 4.0.4 (MIT). The build verifies the added npm archives against pinned SHA-512 digests and retains their licenses.

The RedisInsight runtime stage leaves the analytics write key unset. Operators may supply their own key at runtime if they choose to use analytics. [RedisInsight source and terms](https://github.com/redis/RedisInsight/tree/3.10.2).

The PostgreSQL image build recompiles the upstream gosu 1.20 privilege-drop helper with a patched Go toolchain. Source code and module dependencies are fetched at build time. The resulting image retains their license texts under /usr/share/doc/ghaylstack-gosu/. [gosu source and license](https://github.com/tianon/gosu/tree/29b939aa5bd4dc588af765b8248f6e39150d2565).

## Locally built maintenance images

The Mailpit build compiles the pinned v1.34.1 source with the serviced Go toolchain and networking module. The runtime image includes the Mailpit MIT license and generated Go dependency credits in `/usr/share/doc/mailpit/`. The Caddy build compiles v2.11.9 with the pinned dependency fixes and copies the default site assets from the pinned upstream image. Its runtime image retains the Caddy and Go license texts in `/usr/share/doc/caddy/`. [Mailpit license](https://github.com/axllent/mailpit/blob/v1.34.1/LICENSE) · [Caddy license](https://github.com/caddyserver/caddy/blob/v2.11.9/LICENSE).

The optional pgAdmin 9.20 image uses the upstream PostgreSQL-licensed application and its bundled Python environment. The AWS CLI 2.43.2 image uses the official upstream image and the pinned Amazon Linux 2023 repository snapshot. Run the maintenance builds locally. For binary or registry distribution, review the complete image contents, provide applicable license and attribution texts and fulfill corresponding-source or source-offer obligations. A clean filesystem copy still contains the component code and its respective terms. [pgAdmin licensing](https://www.pgadmin.org/licence/) · [Official AWS CLI container documentation](https://docs.aws.amazon.com/cli/latest/userguide/getting-started-docker.html) · [Versioned Amazon Linux repositories](https://docs.aws.amazon.com/linux/al2023/ug/deterministic-upgrades.html).

## Dependency choices

Finbuckle.MultiTenant 10.2.0 is Apache-2.0. The two EF Core adapters are compiled from [attributed source with local compatibility changes](src/ThirdParty/Finbuckle/PROVENANCE.md). Keep the [license](src/ThirdParty/Finbuckle/LICENSE) and modification notices with redistributed copies. The remaining three tenant packages use the official 10.2.0 binaries. Version 11 of the published binaries has an Open Source Maintenance Fee license for qualifying revenue-generating use. This kit stays on the Apache-licensed line. See the [10.2.0 package](https://www.nuget.org/packages/Finbuckle.MultiTenant/10.2.0) and the [11.0.0 package license](https://www.nuget.org/packages/Finbuckle.MultiTenant/11.0.0/License).

The Terraform CLI is optional. HashiCorp distributes its current CLI under BUSL-1.1 with an additional use grant. Review [HashiCorp licensing](https://www.hashicorp.com/en/license) before using it in a competing hosted offering. Running this kit locally requires no paid NuGet or npm subscription. Cloud resources, store distribution and optional hosted services may have separate charges.

The source kit uses Playwright for PDF rendering. The supplied showcase and brand artwork are separate from third-party library licenses. Keep the attribution and applicable source offers for redistributed MPL components. Review the individual package files flagged in the inventories before shipping binaries.
