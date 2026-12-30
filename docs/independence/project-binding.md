# Project-aware C# source comparison

This is an investigative tool. It can identify an exact Git object or a pattern that warrants review. It cannot establish authorship, confer a licence or certify a build. Keep the complete baseline from the [C# lineage review](provenance-csharp.md). Never treat a file that falls below a similarity threshold as cleared.

## Separate trusted and untrusted inputs

Use a full Git mirror for each reviewed source and a separate, disposable, trusted candidate checkout. Inspect build declarations before restoring or building the candidate. The optional collector enumerates tracked C# projects across the tree, including templates and tools outside the application solution. It reads existing single-target restore metadata and Release global namespace lists where available. Git project declarations and package paths are pinned. The restore record includes the package archive digest as reported by NuGet. The tool hashes the local compile-time DLLs independently but does not authenticate package signatures. Keep the restore transcript, exact SDK, package verification and directory provenance with the evidence.

Every project must occur once in either the restored map or the missing list. Use a new catalog for each pass. To reproduce the historical source-directory-only measurement, use its archived collector, binder and verifier together. A missing restore remains visible in platform-only mode. A restore may also omit SDK assemblies, dynamic project references or a tool's dependency on a published binary directory. Inspect the diagnostics and unresolved edges even with an empty missing list.

Only compile the reviewed audit tool in a trusted checkout. Never build, restore, evaluate targets or run generators in an upstream checkout. Object reads disable replacement refs and lazy fetch. Pass full commit identifiers in the order chosen for tie breaking. Supply an independently prepared JSON manifest with two objects named `reference` and `candidate`, each mapping every full commit ID to the appropriate Git directory. Use the same working directory for paths in the manifest. A bound run accepts one candidate.

The last collector argument is optional. It is an explicit JSON dictionary mapping historical project paths to candidate project paths for approximate reference binding only. Equal project paths use the corresponding candidate catalog entry automatically. An alias cannot mask a restored candidate or select an unknown project. Preserve the input mapping as evidence. A comparison against these proxies does not establish the actual historical package graph.

## Replay from the trusted audit checkout

The following example uses Bash. Set the uppercase variables to local paths or full Git IDs. REFS is a comma-separated, ordered list. PACKS must contain the platform and ASP.NET Core reference packs whose version matches the runtime executing the tool. Use a new output path on each pass.

```bash
set -eu
export DOTNET_GENERATE_ASPNET_CERTIFICATE=false
tool=tools/independence/roslyn
dotnet build "$tool/SourceAudit.csproj" -c Release --no-restore -warnaserror
scanner="$tool/bin/Release/net11.0/SourceAudit.dll"
dotnet "$scanner" self-test
python -B -m unittest discover -s "$tool"
python -B "$tool/collect_refs.py" "$CANDIDATE" "$SHA" "$PACKAGES" "$CATALOG" "$PROXIES"
dotnet "$scanner" scan "$PLAIN" "$REFERENCE" "$REFS" "$CANDIDATE" "$SHA"
dotnet "$scanner" bind-refs "$CATALOG" "$PACKAGES" "$PACKS" "$BOUND" "$REFERENCE" "$REFS" "$CANDIDATE" "$SHA"
python -B "$tool/verify_records.py" "$PLAIN" "$MANIFEST"
python -B "$tool/verify_binding.py" "$BOUND" "$MANIFEST" "$CATALOG"
```

For a control with the runtime assembly set, use `bind` without the PACKS argument. The plain pass preserves the earlier synthetic compilation for comparison. Repeat the bound pass in a separate directory with identical inputs and compare every output digest. Retain any divergence for investigation. Do not choose whichever pass produces fewer hits.

## What a witness means

The scanner indexes tracked declaration bodies at least 40 tokens long, including individual lambdas. A match is a digest of a token sequence with identifier relationships normalized. Small functions, alternative syntax, generated code, inactive preprocessor branches and incomplete semantic models need separate analysis. One file may have multiple overlapping bodies. Schema 2 separates the following counts per matching signature.

| Field | Unique unit |
|---|---|
| distinctOrigins | Git blob ID and first source line. Two bodies starting on one line can share a location. |
| matchedOccurrences | Reference commit, path and zero-based body ordinal within that source. |
| revisionPaths | Reference commit and path containing at least one occurrence. |
| semanticVariants | Whole source SHA-256 and whole source operations digest, including an unavailable operations digest. |

A repeated source in several releases can have one location, several occurrences and multiple semantic variants. The embedded example points to the first matching reference in scan order. These counts do not measure the number of authors. The independent verifier rebuilds the groups directly from all reference rows, checks multiplicity against candidate bodies and reconciles raw hashes with the Git manifest. Legacy schema 1 reports lack complete witness information. Re-scan before relying on the new counters.

## Model boundaries

Compilation uses explicit project edges and transitive closure. The closest project directory normally owns a source. An otherwise unassigned file with exactly one explicit link consumer can use that project. Known linked files can also be compiled in more than one context. Only one primary fingerprint is emitted for each tracked file. Supported links include literal files and directory trees with simple exclusions. Review unassigned files, unresolved links, conditional edges and compiler diagnostics in every scopes inventory. Look for unsupported globs, conditions, default item exclusions, generated registrations and invalid operations. The parser does not evaluate arbitrary MSBuild logic.

Platform assembly selection uses managed identity names and versions and records individual platform hashes. The inventory rejects conflicting bytes for a duplicate package file and unexpected project declarations. Metadata can remain unresolved even when the real build succeeds. The scope verifier checks the supplied project inventory, proxy labels, closure and membership. It does not recompile source or reconstruct compiler messages. Pair it with an independent execution and the graph, dependency, licence, binary and asset reviews.

## Calibration observation

For `248899e1eb353fd8960ad0964a8f97c4773d67e5` the two scans covered 2,129 C# files and four reference revisions in the order listed in the lineage review. The bound pass used 64 restored projects, 276 package reference paths and 308 platform assemblies. The remaining five tool and template projects used the platform-only mode. One group had no project owner. The bound pass reported 133,885 API bindings, 670 invalid operations and 393 compiler error observations in its approximate contexts. The plain pass reported 82,889 bindings and 57,989 invalid operations. Both detected 2,407 matching body occurrences across all scopes. The bound pass marked 1,197 files unverified. One unresolved project edge, one unresolved source-link expression and one file with disabled text remain. These figures describe a historical test input. Every later candidate needs a new run.
