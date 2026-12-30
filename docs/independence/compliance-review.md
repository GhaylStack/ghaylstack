# Reproduce the public dependency and license inventory

Use Python 3.11 or newer, a full lowercase Git commit ID in `$SUBJECT` and a fresh evidence parent in `$OUT`. Run each command separately from the repository root. The scanner reads tracked inputs without restoring packages, executing package scripts or contacting vendors.

```sh
python3 -B -m unittest discover -s tools/independence/compliance
python3 -B tools/independence/compliance/audit.py --repo . --commit "$SUBJECT" --out "$OUT"
python3 -B tools/independence/compliance/audit.py --repo . --commit "$SUBJECT" --out "$OUT" --check
```

For the archive review, add `--packages` pointing to the folder with local packages and their manifest. For restored inputs, use `--restore-root` and the matching `--cache` only when those inputs correspond to the same source. Reuse the identical inputs for the replay. For a separate portfolio inventory, use `--pins` and `--peers` in place of `--commit` without restore or package inputs. Keep non-public material out of this inventory.

## Read the exit status

Both collection and replay return status 2 when the graph is incomplete. A successful write or byte comparison still prints `recorded` or `replayed`. The diagnostic names the affected subject, counts evidenced dependency sets and reports reachability. Malformed inputs or failed replay checks also fail with a separate diagnostic. Never overwrite an earlier observation. The v2 summary, input digests, additional tables and component references differ from earlier versions. Replay historical evidence with its original producer.

An exit status of 0 means every ID in the observed graph has an evidenced adjacency, each component has a version and traversal from the root reaches every component. The inventory always retains an incomplete composition and an unsigned review status. Distribution coverage, external schema validation and licensing decisions remain separate.

## Trace an occurrence

Join `adjacency.csv` to `licenses.csv` by `ref` and to `edges.csv` by `parent`. The repository root has an adjacency entry and its identity lives in the SBOM metadata. Each occurrence has one of the following states.

| State | Evidence and serialized behavior |
| --- | --- |
| observed | A collector read the dependency set and resolved each observed request. The SBOM lists the distinct children. |
| leaf | The relevant input establishes a terminal occurrence for this scope. The SBOM includes an explicit empty child list. |
| unresolved | At least one request lacks a target, including an absent optional peer. All requests and any known children stay in the edge ledger. |
| unverified | The available declaration, stale input or opaque payload cannot establish the dependency set. |
| missing-version | The occurrence lacks a usable revision or a concrete package version. The collector never substitutes the repository commit for a registry package. |

Only observed and leaf entries appear in the CycloneDX dependency list. Withholding a partial set may make downstream components unreachable in the SBOM. The edge ledger preserves all observed links, including those from partial sets. The summary keeps its ledger counts under `coverage` and separate SBOM counts under `coverage.checks.dependencyGraph`. Missing or orphaned inputs, unexpected children, and a graph with no components require investigation. Resolve the underlying inputs and collect again.

## Version and dependency evidence

- Source applications and verified project references carry the subject commit in `ghayl:source-commit`. A declared npm application version or restored local project version is retained when present. A local source component without its own version uses the commit. File versions use the SHA-256 digest of the observed bytes, checked against the tracked, embedded or packaged file inventory.
- File entries model individual payloads. Their project or package owns build and runtime relationships. A tracked host connects to its recognized inline payloads. File-level terminal status makes no claim about imports, generated code behavior or redistribution rights. Opaque archives and binaries remain unverified unless the collector has specific package evidence.
- The npm collector uses the package lock for the consumer location, including nested copies and peers. The NuGet collector uses a tracked lock or matched restore targets. A format that omits a dependency property on an inventoried lock or restore entry represents no children in that target. An absent graph cannot establish a terminal node. Missing and stale graphs remain visible in `restores.csv`.
- The restore check compares nested requests, central versions, linked projects, framework sets and known literal project versions. It checks linked library versions against their specs even when a temporary build root was used. `restore-artifacts.csv` records raw digests of supplied asset and spec pairs. The normalized target digest is separate. Rebuilding under another path can change raw bytes, so keep the original inputs for replay.
- Docker build requests include literal pinned Go arguments and a narrow same-command GitHub remote and commit fetch pattern. The occurrence location records the RUN starting line and the request position. These static requests, image bases, tool declarations, provider locks and patches cannot establish installed transitive dependencies. Dynamic scripts, language-specific version solving and image contents require separate investigation.

Compare the reported dependency instances, edges, source notices, generated content and unresolved ownership with the exact product archives. Every unresolved attribution, dependency or archive discrepancy still requires review. Keep historical copyright notices and obtain independent legal advice before a licensing decision.

The offline interoperability test calls the existing verifier with synthetic review and schema fixtures only. Obtain independent validation of the real document against a trusted schema before submission. The distribution gate separately pins `model.py`, `provenance.py` and `test_compliance.py` in `tools/independence/gate/scan.py`. Any change to those pinned bytes or marker positions requires independent review. None of these tools belong in a generated project.
