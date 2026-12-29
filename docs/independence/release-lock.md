# Independence and publication control

The required check name is `ghayl-independence-gate`. The check has no publication permission. A passing check is necessary for a release. The NuGet publisher also needs its existing exact-source, asset, checksum, freshness and environment checks, plus approval of the individual release by the owner.

## Operating model

1. On an isolated branch, run `python3 -B -m unittest discover -s tools/independence/gate -v`, then `python3 -B tools/independence/gate/scan.py`. The second command rejects new occurrences or changed lines at the same path, even when copied from a previous source file. A second occurrence consumes a second allowance. It rejects changes to dated historical migration code and the loss of existing notices. It does not downgrade the existing backend, frontend, template or Windows checks.
2. Audit the exact revision and built outputs. Retain all reference pins, the release tree, a per-file provenance ledger, the complete reviewed organization inventory, software bill of materials, tests, measurements and artifacts. Run the gate again for merge queue revisions or a changed release commit. Prior approvals cannot follow a moving branch.
3. The four independent reviewers are provenance (04), security (20), license compliance (29) and quality (30). Record conflicts and assign an independent replacement for any subject authored by a reviewer. A reviewer signs only after comparing the source and evidence. Each reviewer controls a separate key. Developers and CI jobs must never generate approval signatures on their behalf.
4. Supply `GHAYL_REVIEW_KEYS` through a protected repository or organization variable. It is a JSON object keyed by `04`, `20`, `29`, `30` and `owner`. Values are base64 DER Ed25519 public keys (SubjectPublicKeyInfo). Keep all private keys offline. Set `GHAYL_REPOSITORY_SET_SHA256` to the SHA-256 of the sorted approved repository identifiers, UTF-8 with one LF after each identifier. For confidential work use opaque scoped identifiers and a detached restricted evidence store. Never attach restricted source or sensitive logs to public Git.
5. Publish the signed, sanitized envelope for the audited source to `commits/<full SHA>.json` on the protected evidence branch `ghayl-independence-reviews`. There is no circular self-reference to the audit commit. Evidence must fit the [GitHub Contents API](https://docs.github.com/en/rest/repos/contents#get-repository-content) raw-file limit. No submission, missing keys, wrong commit, expired evidence or unavailable verifier blocks approval. This branch and these keys require independent administration.
6. Protect the workflow, verifier, reusable publisher, review branch, scope and trust variables from self-approval. In repository rulesets make the check required for the release and protected development refs, including [merge queue checks](https://docs.github.com/en/pull-requests/how-tos/merge-and-close-pull-requests/troubleshooting-required-status-checks). Restrict release tags, deployment environments and bypass rights to the release authority. An ordinary workflow file cannot set server-side rules or stop administrators from using a separate channel. Confirm those settings with the owner before any certification.
7. For a publication, have a distinct owner sign the same exact payload after the committee. Bind `ownerApproval` to `commit`, `version`, `sha256` (the approved checksums file), `api` and `migrator` (the two approved container manifest digests or empty strings). The independent check and the existing publisher must agree. The optional development container publisher additionally needs a reviewed `GHAYL_DEV_MANIFEST_SHA256` for its development revision. The historical v1.0.2-only workflows remain tied to their original version. No general publishing job may be added without the same review gate.

## Detached evidence contract

The JSON envelope has `payload` (base64 of exact signed UTF-8 JSON bytes) and `signatures` (an object of role to base64 raw Ed25519 signature). No JSON re-serialization occurs during signature verification. Reject repeated fields, malformed encodings, repeated keys and non-finite numbers.

The payload schema is `ghayl.independence.v1`. The required fields and complete check vocabulary are enforced in [decision.py](../../tools/independence/gate/decision.py). Times are offset-aware ISO 8601.

| Fields | Evidence |
| --- | --- |
| repository, commit, tree, baseline, references | Exact source and tree, frozen pre-change commit and all relevant original comparison commits |
| issuedAt, expiresAt, decision, reviewers | Validity window, decision and four distinct identities corresponding to the controlled trust keys |
| repositories, organizationCount, organizationComplete | Approved scope, each mapped to its full commit. Refresh the census before each decision |
| files | One entry per tracked path keyed by exact path. Record Git oid, mode, origin, component, author and evidence digest |
| reports, attachments | Named SHA-256 report references and an object mapping SHA-256 to base64 bytes of the sanitized evidence |
| checks | Every required domain must have a pass result, positive executed count and digest of attached evidence |
| counts | Every defect counter is a non-negative integer and must be zero. Missing, false or unknown does not mean zero |
| qualityTenths, modules | Independent verdict on a 0 to 100 integer scale, threshold 95. Every component has a quality score and a sensitive flag. Each sensitive component must have positive executable lines and at least 90% measured line coverage |
| ownerApproval | Required when invoking the reusable gate for publication. Owner signature must be distinct from all committee keys |

Classify every path as original, licensed-third-party, generated, history, migration or attribution only after reviewing its evidence. An unverified path prevents certification. A checker cannot prove historical authorship from an identifier or a signed assertion alone. The committee is responsible for manual false-positive review, completeness and honesty of upstream comparison, performance, data and license conclusions.

## Scope of automation

The scanner reads committed blobs and paths. Release verification always checks the full selected tree. The frozen original inventory supplies a line-by-line allowance for pre-existing references during development. Unchanged operational references still block release. Migrations with a 14-digit historical timestamp are protected by exact Git identity, including designer code. Current model snapshots, new migrations, runtime configs, build scripts, generated templates and new tests have no directory-wide exemption.

Preserved notices, historical release notes, state-compatibility documentation, audit reports and the checker vocabulary are distinct from production code. Historical negative tests are allowed only by original path and line fingerprint. Binary assets, archives, generated output and dependencies require separate signed evidence. Renaming files or obfuscating strings cannot establish independence. The small fingerprint list is a positive rejection control derived from manually compared implementations. An empty result never permits a release by itself.

`VERIFIED INDEPENDENT` is the only successful exit. Confirmed inherited implementations or a negative mandatory result return `NOT INDEPENDENT`. Incomplete or unverifiable evidence returns `VERIFICATION INCOMPLETE`. Both block the publisher. All source and approval evidence must be reassessed after corrections. No current certification or deployment is asserted by this document.

## Scanner calibration and transition

The only census diagnostic allowance is one exact normalized line in the census detector. An altered line, second copy, path change or occurrence in a runtime package fails the check. Historical migrations are bound to their Git objects. A new migration receives no historical exemption. Audit material is excluded from generated projects and must still be included in inventoried sources.

Existing framework extension names using the old brand remain outstanding operational identifiers. Compatibility forwarding methods keep older hosts building in transition drafts. They must move outside the release or be retired with the owner and downstream consumers before a passing production verdict. A transitional draft can therefore be rejected even when the application builds and acceptance tests pass.
