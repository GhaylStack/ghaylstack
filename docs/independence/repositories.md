# Repository evidence before reimplementation

The audit anchor is `ghaylstack` commit `8ba1565bdec4e6360fae0c0ca2978efc185b7490`.
The [public manifest](../../tools/independence/census/baseline.json) fixes 15 repository tips by full commit ID. Their trees contain 37,030 tracked paths with 244,287,360 bytes of Git blob content, counting repeated paths. This is a historical reference snapshot for comparison. Recheck the organization inventory and every release pin before making a certification decision.

## Public scope and observed overlap

The last two columns compare C# files at identical relative paths against the anchor. The first counts matching SHA-256 digests of the original bytes. The second counts **additional** matches when each repository's single solution stem is replaced with a common placeholder in the bytes. Tests, vendored files and generated metadata are included. A dash marks the anchor or a repository without corresponding C# paths.

| Repository | Commit prefix | Reachable commits | Tracked paths | Build or verification surface | Exact C# | Solution substitution only |
| --- | --- | ---: | ---: | --- | ---: | ---: |
| ghaylstack | 8ba1565bdec4 | 75 | 3,198 | GhaylStack, admin, dashboard, mobile, CLI and template | — | — |
| ghayl-ai | 370fc9981d22 | 150 | 3,477 | GhaylAI and both web clients | 106 | 1,634 |
| ghayl-assets | 423a2c7d4815 | 84 | 3,240 | GhaylAssets, root npm and both web clients | 108 | 1,722 |
| ghayl-docs | b37e51cfb312 | 99 | 3,247 | GhaylDocs, root npm and both web clients | 108 | 1,698 |
| ghayl-fleet | 5c83835acc46 | 210 | 3,591 | GhaylFleet, both web clients and mobile | 105 | 1,665 |
| ghayl-flow | 66cf80a70beb | 91 | 3,246 | GhaylFlow, root npm and both web clients | 108 | 1,693 |
| ghayl-geo | 886f62afbe2c | 93 | 3,253 | GhaylGeo, root npm and both web clients | 108 | 1,714 |
| ghayl-insight | 1cb96d29f85b | 94 | 3,236 | GhaylInsight, root npm and both web clients | 108 | 1,713 |
| ghayl-projects | 205347256220 | 101 | 3,252 | GhaylProjects, root npm and both web clients | 108 | 1,720 |
| ghayl-shield | 12bc19a1b45f | 97 | 3,234 | GhaylShield, root npm and both web clients | 108 | 1,718 |
| ghayl-studio | a728af52ef56 | 87 | 3,239 | GhaylStudio, root npm and both web clients | 108 | 1,714 |
| ghayl-pilot | c807b73269f8 | 11 | 78 | Root npm and stack browser contracts | — | — |
| ghayl-frames | ee104f066bbb | 10 | 90 | Root npm and Frames workflow | — | — |
| GhaylStack.github.io | ae3cfccb822e | 119 | 560 | Static pages, Frames workflow and legal material | — | — |
| .github | cf379abb7578 | 39 | 89 | Organization profile workflow and lab assets | — | — |

For the .NET products, the solution entry is `src/<solution>.slnx`. Client package manifests live under `clients/{admin,dashboard,mobile}/package.json` where present. The census enumerates each project, package manifest and deployment build path. These observations do not claim a successful build.

## Implications for engineering

* **History starts late.** The anchor root `2b90185e8e255a051c1131efc5fde0c5a87ae735` already contains 2,946 paths. Of the current paths, 2,888 first appeared there and 2,308 show no later first-parent change. The initial import cannot establish original authorship. Keep those paths UNVERIFIED until other evidence establishes their origin.
* **Separate application copies need separate verification.** The ten sibling .NET products have 1,075 exact C# matches and 16,991 additional solution-substitution matches. Even excluding paths tagged as tests, migrations, generated or vendored in each sibling, the counts are 20 and 14,105. For example, `src/BuildingBlocks/Core/Abstractions/IAppUser.cs` is last touched at `2b90185` in the anchor and `c2bda37` in ghayl-ai. Inspection shows the namespace substitution. A shared interface alone cannot prove derivation. Require domain-specific contract and tenant-isolation tests per consumer before adopting changes. This comparison establishes neither the direction of copying nor any particular external source.
* **Client persistence matters.** The browser fixture at `ghayl-pilot/stack/pilot.spec.ts:49` initializes the previous local-storage theme key. Check actual persisted preferences and both new and transitional reads in the affected consumers. Retain the license and notice text detected in the profile and website repositories.
* **Assets need provenance too.** The anchor has 199 asset paths, 155 files with a binary hint, 77 generated hints and 132 migration paths. Tags overlap. The Reporting project embeds two WOFF2 files and one PNG from its Assets directory. Check redistribution terms for each, including the adjacent OFL notice. Two showcase SVGs and a dashboard test contain inline data URIs. Classify their contents before distribution. A generated marker does not grant an exemption. Preserve migration logic and historical notices.

## Reproduce the evidence

Use Python 3.10+ and a recent Git with full local checkouts named by repository slug, including the hidden `.github` directory. From the checkout containing this tool, run the following with an unused output directory outside the checkout.

```sh
python -B -m unittest discover -s tools/independence/census -v
python tools/independence/census/census.py --repos ../repos --manifest tools/independence/census/baseline.json --out ../census-run
```

The public `summary.json` for the pinned run has SHA-256 `83f08e6a8228b71385d64703ab6d99f3abbbf2234b54f23c0d0d7364583097d8`. It records per-repository inventory digests, tag totals, build candidates, history and reference overlap. Each JSONL row records path, mode, object ID and kind, byte size, blob fingerprint when available, first and latest observed first-parent path changes and optional matching paths. The Git tree is read without checkout filters, executing project code or dereferencing symlinks. A rename is a disappearance and an addition. Merge diffs compare against the first parent. Side-branch changes reach this path history only when integrated.

Use a trusted repository listing with correctly classified visibility for a fresh run. Omitting a commit resolves local HEAD and writes a replayable pin. Keep all restricted output on authorized storage. The public output uses the public anchor only and never lists restricted peers. The exit code is nonzero on missing checkouts, shallow history, Git links or LFS pointer stubs. Validate both the supplied repository list and the resulting pins independently. A successful census only establishes inventory coverage for the supplied snapshots. It does not clear archive payloads, legal obligations, dependency graphs, runtime behavior or external-source similarity.
