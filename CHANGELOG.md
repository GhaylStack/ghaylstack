# Changelog

## 1.1.0

* Add Ghayl-specific AGENTS.md, engineering rules, reusable skills and multi-agent review workflows; no paid AI service or automatic agent execution required.
* Add Claude/Gemini/Copilot guidance pointers and an optional --agents false parameter to generated project templates (agents are included by default in newly packed templates).
* Guard generated default/opt-out behavior in Template Smoke Test and update the explicit source package manifest. **Already published NuGet.org v1.0.2 artifacts are unchanged**.

* Add `g run` on Windows to start a generated application and report Aspire port conflicts before launch. Document the Aspire startup route with Docker Engine on Linux and isolated local NuGet feeds.
* Accept the new login application header on compatible servers alongside the existing header. Current clients continue to send the existing header during the server rollout.
* Isolate browser inactivity settings by generated project and portal. Keep raw exception and request values out of exception logs.
* Introduce `GHAYL_*` aliases for Docker deployments while retaining existing variables, volumes and persisted identity keys. Stop startup when aliases conflict.
* Offer Arabic and English in both web portals and the optional mobile client. Serve web fonts locally and preserve the existing backend locale contract.
* Update to .NET 11.0.1 and Expo 58.1.2. Keep the PDF renderer sandboxed.
* Generate development signing material in an ignored local file. Add isolated Windows and Linux package-consumer checks to CI.
* Bind the existing manual release workflow to the approved source SHA, version and release asset checksums. Reuse the reviewed package bytes and reject versions already available from NuGet.

* Bind new credentials to durable tenant sessions. Preserve refresh rotation and revoke bound credentials on subsequent authenticated requests.
* Verify Linux Engine, multi-store recovery and native mobile launch. See [platform coverage and upgrade notes](RELEASE-NOTES-v1.1.0.md).

## 1.0.2 — Windows setup and HTTPS deployment

* Add one-command Windows startup from `run-local.ps1` / `run-local.cmd`: detect the .NET 11 SDK, Node/npm and running Docker Linux daemon, repair the session PATH for Docker Desktop and install locked frontend dependencies as necessary.
* Provide optional local Vite HTTPS for Admin and Dashboard and clear, bilingual startup/troubleshooting guidance. Local HTTPS browser uploads to a separate HTTP RustFS endpoint may still be blocked as mixed content; use the reverse proxy stack for complete HTTPS.
* Add an opt-in Caddy / Docker Compose deployment overlay with automatic public HTTPS, redirect and persistent certificate storage for API, Admin, Dashboard and S3, with an explicit trusted proxy address and loopback-only backend ports.
* Keep ASP.NET Core Forwarded Headers logic already present; wire it to the trusted ingress rather than duplicating security middleware.
* Publish the independent CLI and starter-kit template as version 1.0.2, with local package installation as an alternative while NuGet indexing is pending. Preserve application features and existing data migrations; mobile remains experimental.


## Template 1.0.1 and GhaylStack.CLI 1.0.0

* Create projects with `g new MyCompany`. A named project uses the default web and Aspire options. Run `g new` for interactive choices. The CLI refuses nonempty directories.
* Remove the obsolete local tool dependency and refresh package, editor and deployment defaults. Existing Terraform users should retain their registry, region and image names until they explicitly migrate.
* Keep original copyright and license notices in LICENSE. Mobile remains experimental.

## 1.0.0

First release of the server, Admin, Dashboard and the .NET project template. The optional Android and iOS client remains experimental. See [supported configurations](KNOWN-LIMITATIONS.md).

The local stack builds PostgreSQL 18.7 from source-controlled instructions. Aspire allocates storage endpoints and captures development mail locally. The template accepts ghaylstack and retains ghayl. Review volume names before moving existing data.

* Update the starter to the stable .NET 11 SDK and runtime, EF Core 11 and Aspire 17. Keep Finbuckle on the Apache-licensed 10.2 line.
* Use an independent data volume and development-secret identifier for local development. Generated projects receive their own resource prefix and secret identifier.
* Retain the reviewed PostgreSQL 18.7 image after reproducing lost chat search matches on 19.0.
* Replace prerelease EF and Redis instrumentation with command tracing based on public EF diagnostics and the Redis profiler.


* Resolve webhook details across validated pages, including subscriptions beyond the first page.
* Generate invoice PDFs with the sandboxed Chromium engine used by reporting.
* Display the Omani rial with the ISO code OMR.

* Updated the development RedisInsight sidecar to 3.10.2 after scanning the pinned images.
- Pin the tested PostgreSQL and pgAdmin maintenance images in AppHost to reduce known vulnerabilities.
* Reuse sandboxed Chromium across independent print contexts, fix Arabic notification action sizing on Android, make RedisInsight opt-in, and rebuild the PostgreSQL privilege helper with a patched toolchain.
- Pin the reviewed PostgreSQL 18.7 Alpine preview image, separate its data volume, and require explicit local opt-in for administration tools. Document migration and the time-limited Expo build-tool assessment.
