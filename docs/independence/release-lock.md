# Independence and publication control

The required check name is `ghayl-independence-gate`. The check has no publication permission. A passing check is necessary for a release. The NuGet publisher also needs its existing exact-source, asset, checksum, freshness and environment checks, plus approval of the individual release by the owner.

## Operating model

1. On an isolated branch, run `python3 -B -m unittest discover -s tools/independence/gate -v`, then `python3 -B tools/independence/gate/scan.py`. The second command rejects new occurrences or changed lines at the same path, even when copied from a previous source file. A second occurrence consumes a second allowance. It rejects changes to dated historical migration code and the loss of existing notices. It does not downgrade the existing backend, frontend, template or Windows checks.
2. Audit the exact revision and built outputs. Retain all reference pins, the release tree, a per-file provenance ledger, the complete reviewed organization inventory, software bill of materials, tests, measurements and artifacts. Run the gate again for merge queue revisions or a changed release commit. Prior approvals cannot follow a moving branch.
3. The four independent reviewers are provenance (04), security (20), license compliance (29) and quality (30). Record conflicts and assign an independent replacement for any subject authored by a reviewer. A reviewer signs only after comparing the source and evidence. Each reviewer controls a separate key. Developers and CI jobs must never generate approval signatures on their behalf.
4. Supply `GHAYL_REVIEW_KEYS` through a protected repository or organization variable. It is a JSON object keyed by `04`, `20`, `29`, `30` and `owner`. Values are base64 DER Ed25519 public keys (SubjectPublicKeyInfo). Keep all private keys offline. Set `GHAYL_REPOSITORY_SET_SHA256` to the SHA-256 of the sorted approved repository identifiers, UTF-8 with one LF after each identifier. For confidential work use opaque scoped identifiers and a detached restricted evidence store. Never attach restricted source or sensitive logs to public Git.
5. Publish the signed, sanitized envelope for the audited source to `commits/<full SHA>.json` on the protected evidence branch `ghayl-independence-reviews`. There is no circular self-reference to the audit commit. Evidence must fit the [GitHub Contents API](https://docs.github.com/en/rest/repos/contents#get-repository-content) raw-file limit. No submission, missing keys, wrong commit, expired evidence or unavailable verifier blocks approval. This branch and these keys require independent administration.
6. Protect the workflow, verifier, reusable publisher, review branch, scope and trust variables from self-approval. In repository rulesets make the check required for the release and protected development refs, including [merge queue checks](https://docs.github.com/en/pull-requests/how-tos/merge-and-close-pull-requests/troubleshooting-required-status-checks). Restrict release tags, deployment environments and bypass rights to the release authority. An ordinary workflow file cannot set server-side rules or stop administrators from using a separate channel. Confirm those settings with the owner before any certification.
7. For every favorable decision, have a distinct owner sign the same exact payload after the committee. Bind `ownerApproval` to `commit`, `version`, `sha256` (the approved checksums file), `api` and `migrator` (the two approved container manifest digests or empty strings). Review checks the signed tuple against the verified commit and approved artifact bytes. Publication also compares it with the inputs supplied by the publisher. A rejection by the four reviewers takes effect without an owner signature. Development image distribution requires approval for the specific staged archive pair. The historical v1.0.2-only workflows remain tied to their original version. No general publishing job may be added without the same review gate.

## Detached evidence contract

The JSON envelope has `payload` (base64 of exact signed UTF-8 JSON bytes) and `signatures` (an object of role to base64 raw Ed25519 signature). No JSON re-serialization occurs during signature verification. Reject repeated fields, malformed encodings, repeated keys and non-finite numbers.

The payload schema is `ghayl.independence.v2`. The required fields and complete check vocabulary are enforced in [decision.py](../../tools/independence/gate/decision.py). Times are offset-aware ISO 8601.

| Fields | Evidence |
| --- | --- |
| repository, commit, tree, baseline, references | Exact source and tree, frozen pre-change commit and all relevant original comparison commits |
| issuedAt, expiresAt, decision, reviewers | Validity window, decision and four distinct identities corresponding to the controlled trust keys |
| repositories, organizationCount, organizationComplete | Approved scope, each mapped to its full commit. Refresh the census before each decision |
| files | One entry per tracked path keyed by exact path. Record Git oid, mode, origin, component, author, contributors and evidence digest |
| reports, attachments | Named SHA-256 report references and an object mapping SHA-256 to base64 bytes of the sanitized evidence |
| checks | Every required domain must have a pass result, positive executed count and digest of attached evidence |
| counts | Every defect counter is a non-negative integer and must be zero. Missing, false or unknown does not mean zero |
| qualityTenths, modules | Independent verdict on a 0 to 100 integer scale, threshold 95. Every component has a quality score and a sensitive flag. Each sensitive component must have positive executable lines and at least 90% measured line coverage |
| ownerApproval | Required for a favorable decision in both review and publication modes. Owner signature must be distinct from all committee keys |

Classify every path as original, licensed-third-party, generated, history, migration or attribution only after reviewing its evidence. An unverified path prevents certification. A checker cannot prove historical authorship from an identifier or a signed assertion alone. The committee is responsible for manual false-positive review, completeness and honesty of upstream comparison, performance, data and license conclusions.

## Reconciliation of signed measurements

A protected review authority stores `GHAYL_REVIEW_POLICY_SHA256` separately from the evidence bundle. [evidence.py](../../tools/independence/gate/evidence.py) specifies how to calculate it. The authority collects the approved acceptance case IDs, performance budgets, sensitive coverage denominators, contributor ledger, reviewer identities, comparison versions, organization scope, SBOM and artifact inventory independently. Reconcile the approved records against the generated plan before setting the commitment. A digest calculated solely from an applicant's submission does not establish that the plan was independent.

Review bundled evidence in the following order.

1. Check every record against the same source commit, tree, repository and frozen baseline. Each of the 41 checks requires a distinct `ghayl.check.v2` JSON document with its execution tool, required case IDs, run and observations. The acceptance report must reconcile each required case count. An omitted or replaced case changes the external commitment.
2. Review twelve distinct `ghayl.report.v2` records. The provenance report must match the exact Git blob and classification for every path and its contributor record. Reconcile the other repository ledgers separately, using opaque identifiers if necessary. Match reviewer IDs to externally approved identities. The verifier blocks a declared contributor acting as a committee member.
3. Validate the CycloneDX bill of materials with the applicable official schema outside this job. Record that verification. Check unique component references, dependency reachability and a rights decision for every component. Reconcile all package bytes with a reviewed origin and composition record. Confirm that every image selected for delivery is present with its complete registry digest.
4. Reconcile raw test reports to observations. Confirm line counts and measurement coverage with the auditors, including paths classified as sensitive automatically. Review both direct and transitive audits, source and output scans, approvals and the actual data comparisons at backup, restore, upgrade and rollback. Require a separate regression comparison for every compatibility group. Compare paired performance with preapproved lower or upper bounds on latency, throughput and memory.
5. Validate all referenced raw evidence in the approved evidence store before signing. The verifier checks the typed records and commitments. It cannot recreate an external scan, authenticate the truthfulness of a reviewer, or prove authorship from a digest. Missing, expired, unsupported or incomplete records keep the gate closed. Never use the ephemeral unit-test evidence for a release.

### Moving to plan v3

Keep the existing signed envelope and `ghayl.independence.v2` payload. Rebuild the protected plan using `signed_plan` with schema `ghayl.plan.v3`. The v2 policy digest cannot authorize the new contract. Review the independent inputs before committing a replacement digest. Repeat all four committee checks and the separate owner check before any favorable decision. The policy binds the tool, suite and platform for each case through `case_plan`, as well as the approved number of sample pairs for each budget.

Use the existing `attachments` map for each referenced record. Hash the exact UTF-8 JSON bytes before base64 encoding. Every attachment has one owning reference. The verifier rejects missing, blank, altered, reused or unreferenced records. Cross-references such as a receipt for an already verified check must match its digest. Each record includes `schema`, `name`, `repository`, `commit`, `tree` and `baseline`. All six must match the expected record and subject. The fields below are additional to those six. Use opaque stable identifiers and single-line sanitized details. Keep originals and failed attempts available to the independent reviewers.

| Record | Required observations |
|---|---|
| `ghayl.check.v2` named by check | `tool`, `run` digest and `cases` keyed by unique planned ID. Each case contains `suite`, `platform`, `result` and `observation` digest. Distinguish each platform in the case ID when repeating a scenario. |
| `ghayl.run.v2` named by check | `id`, `tool` and `suites` keyed by suite. Each suite contains `platform`, all `discovered` IDs and final integer counters `total`, `executed`, `passed`, `failed`, `skipped` and `filtered`. Use distinct suite IDs for different platforms. |
| `ghayl.observation.v2` named by check | `run` digest, `case` ID, `suite`, `platform`, unique `execution` ID within the tool run, `result` and `detail` from the individual test event. Only `pass` succeeds. A skipped or unexecuted event blocks approval even when the runner exited successfully. |
| `ghayl.samples.v2` named by measurement | `metric`, `unit` and an ordered `pairs` array. Every pair contains consecutive `index` starting at 1 and finite nonnegative `baseline` and `observed` values. Both reported values must equal the respective medians. The measured median must meet the approved maximum latency and memory or minimum throughput for its workload. |

The release job consumes normalized records from the independent reviewers. Compare them with the actual discovery list, runner events, suite counters and benchmark trials before signing. A digest cannot establish whether a producer omitted a trial or concealed a failed attempt from the source data.

### Sensitive coverage

The quality reviewer supplies the `reviewer`, `inventory` and `modules` fields of the coverage report. Plan v3 binds the reviewed inventory, component denominators, coverage collector, platform and suites. Use the committed Git blobs and the independently reviewed executable sequence points. Cover all operational sources in [the language list](../../tools/independence/gate/sensitive.py), including host, worker, client, tool and generated implementations. Add other tracked text sources when they carry sensitive behavior. An aggregate CI percentage and the default instrumented subset cannot establish this inventory.

* Key `inventory` by exact source path. Record the `sha256` of the exact Git blob bytes, ordered, unique, one-based executable `lines`, a subset `required` that must have positive hits and a nonblank `rationale` for each classification. Empty arrays describe a reviewed non-executable file or a file in a non-sensitive component. Missing instrumentation in business logic leaves the review incomplete.
* Preserve the sensitive path rules. The verifier also checks source content for authorization, tenancy, storage, accounting, protection and other risk indicators. Direct C# calls including `RequirePermission` and `RequireAuthorization` must appear in `required` and have a hit on the call line. Include every additional critical sequence point identified by semantic review. Text matching alone cannot resolve every wrapper, alias, interpolation or dynamic dispatch. Review actual executable lines, generated code and exclusion settings before approving any plan.
* Each measured module declares `lines`, `covered`, `independent`, `unmeasured`, `tool`, `platform`, `suites` and `report`. Map each contributing check to its suite IDs in `suites`. The `report` digest identifies a `ghayl.lines.v2` record named by module with the matching collector `tool`, `platform` and a `runs` array.
* Each run contains `check`, `suite`, that check's `run` digest and `files` keyed by path. Each file contains its Git `oid` and `hits` as ascending pairs of line number and nonnegative integer hit count, including zeros. Use a single approved platform per module. Every contributing suite must have passed. Union the observed lines across those suites, counting each file and line once. The verifier requires the exact approved denominator, checks every mandatory hit, recomputes the totals and enforces at least 90% per sensitive component.

### Other mandatory review records

Supply all twelve report objects to `signed_plan(doc, plans, reports)`. Generate `plans` by mapping each check name to the digest from `case_plan` on the independently approved case definitions. In addition to the source, dependency and release inventories, the authority approves the version, checksum manifest, each security scan's `targets`, each compatibility group's `required` IDs and the expected number of items for each recovery snapshot. The verifier derives the same commitment from the submitted records. Use `checksum` for digests of embedded JSON values, with sorted keys, compact UTF-8 and no non-finite numbers.

Include the exact ASCII text of `SHA256SUMS.txt` in the artifact report's `checksums`. Hash its original bytes, preserving line endings, to obtain `manifest`. For NuGet releases, list exactly the two versioned package names and their digests as in the publisher. The owner separately binds any container digests. The development image format is specified below.

The [review verifier](../../tools/independence/gate/reviews.py) consumes the following attachments using the same subject and digest rules. The first column gives the kind in `ghayl.<kind>.v2` and its record name. The synthetic [unit fixture](../../tools/independence/gate/test_gate.py) exercises the full contract.

| Kind and name | Binding and required evidence |
|---|---|
| `origin` per tracked path | The provenance entry's `record` supplies reviewer 04, `oid`, `decision` and `comparisons` mapping relevant pinned reference commits to sanitized findings. |
| `ledger` per other repository | Use the repository inventory's `ledger` digest. Bind `revision` to that repository's pin and `reviewer` to role 04. Each opaque file ID in `entries` has a `decision` and `rationale`. For the local repository, recompute the ledger from the attached provenance entries. |
| `rubric` per component | Match `reviewer` to role 30 and `scoreTenths` to the quality summary. Supply `findings` for every review area in `AREAS`. The quality reviewer retains responsibility for scoring. |
| `validation` named `sbom` | The SBOM's `validation` record gives `tool`, `specVersion`, canonical `sbom` digest, `valid` and an empty `errors` list. Independently run the schema validator before signing. |
| `rights` per component reference, including the root | Each license `record` gives `reviewer` for role 29, `sbom` digest, `license`, `compliant`, `noticesPreserved` and the review `basis`. |
| `composition` and `build` per artifact | Each record supplies the same artifact `sha256` and `size`. The composition record identifies `tool`, `sbom` digest and reviewed `components`. The artifact's `origin` points to a build record with `version`, `builder`, run `id`, `composition` digest and tracked source `inputs`. |
| `scan` per scan type | The scan `record` supplies `tool` and maps `targets` to individual `complete` flags and `findings` keyed by advisory ID. Use normalized severity names from the verifier. Inspect direct and transitive SBOM references, tracked paths and every delivery artifact. Unknown results, high or critical findings block approval. |
| `recovery` per checkpoint | The checkpoint `record` supplies `tool`, `isolated` and `snapshots` for records, files, permissions, users, protected data and audit data. Each snapshot has unique opaque item-version tokens in `before` and `after`. The report stores counts and the canonical digest of each sorted list. |
| `comparison` per contract group | The record gives `tool` and `cases` keyed by planned ID. Each case supplies sanitized `before` and `after` values, `detail` and a `result` of `compatible` for a pass. The report stores the canonical digest of each map from case ID to that side's value. |

Generate item-version tokens from the controlled comparison, preserving a token only when both item identity and relevant content match. Keep private identifiers, personal data, secrets, confidential source, raw logs and the token mapping in restricted storage. If safe evidence cannot be produced, keep the gate closed. The verifier checks byte integrity and consistency of sanitized records. Reviewers must authenticate the original runs, test discovery, classifications, artifacts, image manifests and private comparisons independently. The public envelope does not contain product binaries or establish the truth of a human finding.

## Development image distribution

Only an explicitly enabled main push can stage the two unprivileged OCI archives. Staging retains them for one day and has no package write permission. Each staging job runs a separate credential-free build using the checked-in API and migrator Dockerfiles. Inspect both archives, their provenance and SBOM, and verify their image digests using [Skopeo inspect](https://github.com/containers/skopeo/blob/main/docs/skopeo-inspect.1.md). The canonical manifest has two LF-terminated lines, each beginning with the 64 lowercase SHA-256 digits followed by two spaces, then `ghaylstack-api` or `ghaylstack-db-migrator`, in that order.

After independent review and owner approval, a separate manual run on the same main commit selects the successful staging run ID and leaves the release version empty. Supply the reviewed source SHA, checksums digest and both container digests. Both manifests must reconcile before registry login. The job rechecks both digests after login, refuses to change an existing immutable tag and uses [digest-preserving copy](https://github.com/containers/skopeo/blob/main/docs/skopeo-copy.1.md) without rebuilding. Expired artifacts, unavailable tools or mismatched manifests block delivery. Any interrupted promotion requires evidence review before retrying.

The two historical v1.0.2 writers require the frozen tag commit and independent approval. They cannot publish the new tree. Do not move the tag, delete notices, or alter that historical release.

## Scope of automation

The scanner reads committed blobs and paths. Release verification always checks the full selected tree. The frozen original inventory supplies a line-by-line allowance for pre-existing references during development. Unchanged operational references still block release. Migrations with a 14-digit historical timestamp are protected by exact Git identity, including designer code. Current model snapshots, new migrations, runtime configs, build scripts, generated templates and new tests have no directory-wide exemption.

Preserved notices, historical release notes, state-compatibility documentation, audit reports and the checker vocabulary are distinct from production code. Historical negative tests are allowed only by original path and line fingerprint. Binary assets, archives, generated output and dependencies require separate signed evidence. Renaming files or obfuscating strings cannot establish independence. The small fingerprint list is a positive rejection control derived from manually compared implementations. An empty result never permits a release by itself.

`VERIFIED INDEPENDENT` is the only successful exit. Confirmed inherited implementations or a negative mandatory result return `NOT INDEPENDENT`. Incomplete or unverifiable evidence returns `VERIFICATION INCOMPLETE`. Both block the publisher. All source and approval evidence must be reassessed after corrections. No current certification or deployment is asserted by this document.

## Scanner calibration and transition

The only census diagnostic allowance is one exact normalized line in the census detector. An altered line, second copy, path change or occurrence in a runtime package fails the check. Historical migrations are bound to their Git objects. A new migration receives no historical exemption. Audit material is excluded from generated projects and must still be included in inventoried sources.

Existing framework extension names using the old brand remain outstanding operational identifiers. Compatibility forwarding methods keep older hosts building in transition drafts. They must move outside the release or be retired with the owner and downstream consumers before a passing production verdict. A transitional draft can therefore be rejected even when the application builds and acceptance tests pass.

## Expanded positive controls

The original five examples were absent as exact unchanged blobs on the public development snapshot 231b250b03f6b0f499128fc181f5382b2e0604d5. Rechecking that snapshot against the attributed root and external v10.0.2 at 723293c7a1337f7eb968e7f68afb6df7e8dadbf7 found the additional 28 long implementation files below. Their root, baseline and inspected candidate blobs agree. The corresponding reference source matches in full after replacing namespace aliases, removing an initial UTF-8 BOM and normalizing CRLF. These examples include multi-step state transitions, asynchronous work, resource limits and recovery paths. They exclude migration files, test scaffolding, and license text. Each had at least two canonical method matches in the accompanying Roslyn analysis. The table records immutable Git object identifiers.

| Baseline relative path | Baseline blob | Reference blob |
| --- | --- | --- |
| src/BuildingBlocks/Jobs/LogJobFilter.cs | 9111f6c33b15139a921d112728759e138ed70926 | c5b44d9eaae1810a5ba10d6bad236af7a19572f4 |
| src/BuildingBlocks/Mailing/Services/SendGridMailService.cs | 63a46c10937b7cd97c0d712f632166d3aa3751e2 | 3392abe57def71b3e581ffbff3da04c04d39c329 |
| src/BuildingBlocks/Quota/InMemoryQuotaService.cs | 5159b194d8a2591f4498086b4452693d2c3b9819 | e8e95c4c015b2ef206487830f70717a8f29021a8 |
| src/BuildingBlocks/Quota/QuotaEnforcementMiddleware.cs | 5d7a51389ae1e5126e8de4cd56d4de0fd335d101 | 0cb851104f49d47698efb12d09630c57ddce59ac |
| src/BuildingBlocks/Quota/RedisQuotaService.cs | 78bd8d6e926c3ab71e8f06413a67e7c702eb4f30 | f0a1d9d745397dc7b63bbeeb298d31b194490020 |
| src/BuildingBlocks/Web/Frontend/FrontendOriginResolver.cs | 123bf422cc7e9a7e8757681e576f7cad9092beee | ba3eed7e62eaeb63f95b7a634cb998f23a0cf1f4 |
| src/BuildingBlocks/Web/Health/HealthEndpoints.cs | f18b0e9b6edf43a8c34c9151fb4e914e5fac225a | 909fbbcf7a6f844551e91a1c6b97c80e53d9068b |
| src/Modules/Auditing/Modules.Auditing/Core/Audit.cs | 2995b62001412b7b6d6d827ff46ce180f4a74841 | d03ac8301b08498458bf7411984ddb75aa8c133f |
| src/Modules/Auditing/Modules.Auditing/Core/AuditBackgroundWorker.cs | 290965180b1e28faf9bacfa40746376f75a24e32 | 727dc0bbd73bd16a5613740e83309d38822e054c |
| src/Modules/Auditing/Modules.Auditing/Core/ChannelAuditPublisher.cs | 5131cb94c0323242a65b11b8b9eb68e0cc83e6aa | 9efd7544c9aa4beba6f4992fe7cfcc6939d2d995 |
| src/Modules/Auditing/Modules.Auditing/Core/DefaultAuditClient.cs | cb518b9f5fb3139c7e17c4c5e055475b75b758f1 | 7bbfc1f9e24776dcdd7be3489ccc46b4cee54454 |
| src/Modules/Auditing/Modules.Auditing/Core/SecurityAudit.cs | 2ce216079df04934849955cd0ef9b9d7785b6b76 | 936af3b87ff97f0bf609918c4e7c3fdc16788a50 |
| src/Modules/Auditing/Modules.Auditing/Features/v1/GetAuditSummary/GetAuditSummaryQueryHandler.cs | dd65fc8fe7f2d83c1d13250e9d0cf20851274d68 | 450b34eed64caf9e10d049092964dff1ac8911d3 |
| src/Modules/Auditing/Modules.Auditing/Features/v1/GetAudits/GetAuditsQueryHandler.cs | e671a70e3505a3a211f8d73bc964aa1af9b65044 | eed827454119df31a3670bc5fd770d75a02ca6fe |
| src/Modules/Auditing/Modules.Auditing/Features/v1/GetExceptionAudits/GetExceptionAuditsQueryHandler.cs | 4b894474b56fe579576ea4de7fa9cdabd6f62636 | f381b626c7170dd905fea94bc173c1245507fe87 |
| src/Modules/Auditing/Modules.Auditing/Infrastructure/Http/AuditHttpMiddleware.cs | 325a4e8571423a617ce2611d61b6b9646a0dfeee | 61933ca27f8e058a6ba6a1dec0aa341cc6177e41 |
| src/Modules/Auditing/Modules.Auditing/Infrastructure/Http/HttpBodyReader.cs | b46d722565837209fe95837f5a583d8214e0341c | 84df6b5de56747193f23521f5de104d487142b65 |
| src/Modules/Billing/Modules.Billing/Data/Configurations/BillingPlanConfiguration.cs | 584b0256df72ca78ca3a8dc26c59fd307066d74d | 24a66b0e95ac9dbe01f672ca42448f9fd959d2d1 |
| src/Modules/Billing/Modules.Billing/Domain/Invoice.cs | ef1fbd0609bc2a4518bd43c630216180c2bb5f43 | 39be962081862ccdb7cdd6f8a07c92b512c2fb5a |
| src/Modules/Catalog/Modules.Catalog/Domain/Product.cs | 6418827a4f11bbe4ea3ec7e269fcfa8a718787c9 | cd1bbc696b4bc3942aa9d5818c05542fd267c366 |
| src/Modules/Chat/Modules.Chat/Domain/ChatChannel.cs | 982167396b09b7739b0a5b191b4e7508ea6d0511 | 4f3fbf2a70b43021711a1922e5cba21eb0e46beb |
| src/Modules/Chat/Modules.Chat/Domain/Message.cs | 04ec8cbf5b6778b22c0be7aee020ab981dd2160a | 517042f1e0e99e91dcc2ad613497f92f353469e4 |
| src/Modules/Files/Modules.Files/Services/FileStorageRelocator.cs | 0e6f49244484387829477c60fb884f0e55ac5c22 | 0fe66ab29561095ade9ad0bffcbb184d06aceded |
| src/Modules/Identity/Modules.Identity/Features/v1/Groups/UpdateGroup/UpdateGroupCommandHandler.cs | 9b0f6c72dabc01973bd5cfdce0e28dc2b8cd418f | dda14a807fb4208bde930c2b3a327b3b5ef19c42 |
| src/Modules/Identity/Modules.Identity/Services/ImpersonationGrantService.cs | 8fe46bb44e585558d38b98682d75df052527868c | 91f3f486e8598db9bdf914ee48bb9e799ac5c44d |
| src/Modules/Multitenancy/Modules.Multitenancy/Features/v1/UpdateTenantTheme/UpdateTenantThemeCommandValidator.cs | aa4adcdd5fe3a68ce23fe0c67bada35a997b3daa | 07d78488358867edd8f6591a43605f5955e5a598 |
| src/Modules/Multitenancy/Modules.Multitenancy/Provisioning/TenantProvisioningService.cs | 3aff1afa38369e7fb01cda33d44e304f1291d363 | 31e7f5e2bc1f989b21351dcfc58ee579db162922 |
| src/Modules/Notifications/Modules.Notifications/IntegrationEventHandlers/BillingEmailBodies.cs | e38a53a7348b885589cbac5212e2ab2c3047875e | 4f6048df06f672fde44ee700d38bab20db7fe082 |

The scanner derives whole-file digests from the fixed baseline for all 33 controls. It checks each candidate blob before path-based exemptions. File moves, line endings and the two known forms of upstream alias cannot clear these controls. A change to executable logic, identifiers beyond these aliases or formatting can evade this narrow check. Clearing these fingerprints never authorizes a release. The full independent comparison, provenance ledger, signed evidence, mandatory quality criteria and separate owner decision remain required.

## Verification tools and controlled negative inputs

The license scanner must identify forbidden distributions and retain attribution evidence. Its own detector and deliberately invalid examples are excluded from the distributed starter. The identity scan permits nine individual occurrences under three maintainer files. They are listed in `COMPLIANCE_CHECKS` in the verifier. They cover the matcher and notice column in `model.py`, attribution inspection in `provenance.py` and package alias, incomplete notice and transitive graph rejection examples in `test_compliance.py`. This permission requires the exact Git path, regular non-executable mode, SHA-256 of the entire Git blob, line position and SHA-256 of each stripped line. An unrelated change to that file invalidates the exception. A reviewer must inspect the complete diff before approving new pins. No runtime, template or product test path receives this permission. The separate census rule permits one exact matcher at its original path.

## Additional mandatory source comparisons

A second review of public subject `49e389fba9c010cbb04055a7d1f56dfdf476bb23` reconciled 428 C# runtime files with unchanged import and baseline blobs, one normalized source match per file and 505 paired method bodies. The reference is the [v10.0.2 source tree](https://github.com/fullstackhero/dotnet-starter-kit/tree/723293c7a1337f7eb968e7f68afb6df7e8dadbf7). The local reviewer ledger SHA-256 is `96e3ef253d1369983d23dc9a38fe8e6fb2081f8ec57e12fbe3cb7d25fcd150c1`.

The tab-separated register in `tools/independence/gate/runtime-comparisons.tsv` records baseline path, baseline Git blob, upstream Git blob, matching body count and normalized content SHA-256. All but one reference path match the baseline path. The historical reference path for the API cleanup service is `src/Host/FSH.Starter.Api/OrphanedOutboxRecurringJobCleanupService.cs`, corresponding to `src/Host/GhaylStack.Api/OrphanedOutboxRecurringJobCleanupService.cs`. Its LF-normalized SHA-256 is `fc1b398322585d79868df005035342cf37629fe85b4a0451b1d4d843c8d9174b`. The gate validates each baseline object and checks every candidate blob before path exceptions. Matching a control requires individual disposition and blocks approval as unresolved. This keeps common framework idioms separate from adjudicated implementations. No finding grants permission to remove a notice.

For each correction, retain the source register. Review the behavior specification, author isolation, semantic matches, tests and archive inventory at the new commit. A changed fingerprint by itself provides no independence evidence. A missing or edited register cannot authorize publication. The first 33 individually reviewed fingerprints continue to operate separately.
