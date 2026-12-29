# Working on the GhaylStack 2.0 review

[العربية](../ar/ghaylstack-2-developer.md) · [Architecture decisions](../architecture/adr/) · [Release controls](../independence/release-lock.md)

The review branch is `codex/ghaylstack-2.0`. A development build carries no certification. Record the exact commit for each result and use isolated services with synthetic tenants. Keep production configurations, backups and keys out of the checkout.

## 1. Prepare a worktree

Use Git, the SDK requested by `global.json`, Python 3, Node.js compatible with the client manifests, npm and a Linux container engine with Compose. Run from the repository root. Choose a unique topic name and an unused sibling path. Windows developers can use a short checkout path.

The release gate tests also require an OpenSSL executable with Ed25519 support on the command path. They create disposable test keys. Keep committee signing credentials out of tests.

```sh
git status --short --branch
git rev-parse HEAD
git worktree add -b codex/example-review ../example-review codex/ghaylstack-2.0
cd ../example-review
dotnet --version
dotnet restore src/GhaylStack.slnx
dotnet build src/GhaylStack.slnx -c Release --no-restore -warnaserror
dotnet test src/Tests/Architecture.Tests/Architecture.Tests.csproj -c Release --no-build
python -B templates/manifest.py --check
```

Use a narrow commit and a draft review. The [ownership guide](../independence/ownership.md) assigns module and integration responsibilities. For independent reimplementation, the author receives a separate sparse workspace, the functional packet and public signatures. The specifications team retains access to legacy sources. Keep attribution, earlier migrations and Git history intact.

## 2. Change one capability

Start with a reproducible behavior in the [functional matrix](../independence/functional-matrix.md). Document successful, invalid and denied requests, response shape, localized messages, storage effects and retry behavior. Put the public DTOs in the owning module's contracts and the operation under its versioned feature folder. Resolve services in the request or job scope. Avoid cross-module runtime references. Keep the API and DbMigrator registrations consistent.

Check an authorized user, another user from the same tenant, an unrelated tenant, a disabled grant and a background task. Include shared and dedicated databases. A key-bearing write denied before reservation returns HTTP 503 with a one-second retry hint when the reservation service is unavailable. Retry with the same key and request. Never log credentials or signed URLs.

When uploading an asset, return every header supplied by the server to the designated upload origin. Finalize only after a successful transfer. Read through the authorized application URL. A conflict after a retry requires a status check before issuing a new upload. See [managed objects](../architecture/adr/0005-managed-object-lifecycle.md).

## 3. Run the relevant suites

Run integration tests only with a disposable Docker environment. The test harness owns its temporary database and storage. The second command below exercises the separately built middleware suite.

```sh
dotnet test src/Tests/Integration.Tests/Integration.Tests.csproj -c Release --no-build
dotnet test src/Tests/Integration.Middleware.Tests/Integration.Middleware.Tests.csproj -c Release --no-build
python -B -m unittest discover -s tools/independence/gate -v
python -B tools/independence/gate/scan.py
```

Run `npm ci`, `npm run lint`, `npm run build` and `npm run test:e2e` separately in `clients/admin` and `clients/dashboard` with the browser dependencies available. In `clients/mobile`, run `npm ci`, `npm run typecheck`, `npm run lint` and `npm test`. Record whether the run used a live backend, intercepted requests, an emulator, a simulator or physical hardware. Check Arabic direction, English, keyboard navigation, focus, contrast, narrow viewports, tenant branding and light/dark themes.

## 4. Hand off evidence

Record commit, environment, command, start time, discovered, passed, failed and skipped counts, coverage and artifact fingerprints. Separate baseline failures. Compare performance under the same workload with a warm-up and repeat measurements. Run the [recovery rehearsal](../independence/upgrade-and-rollback.md) on isolated copies. Regenerate the template manifest after intentional file additions and verify every generated variant and its license files.

A missing reference, unknown origin, unresolved clone, failed regression, sensitive coverage below 90%, missing review or unresolved release criterion blocks publication. The owner must approve the exact verified artifact set separately.
