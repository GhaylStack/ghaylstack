# C# source lineage and similarity

**Audit finding for the pinned starter — NOT INDEPENDENT.** The initial repository explicitly attributes its base to the upstream .NET starter. Product code at `8ba1565bdec4e6360fae0c0ca2978efc185b7490` still shares long, distinctive implementations with the upstream. This finding applies to that snapshot. Re-run on the actual candidate, including newly added source and separately generated projects. This report issues no release approval or numerical quality score.

## Lineage from Git

The first reachable [import](https://github.com/GhaylStack/ghaylstack/commit/2b90185e8e255a051c1131efc5fde0c5a87ae735) already holds 1,965 C# paths. Its [template description](https://github.com/GhaylStack/ghaylstack/blob/2b90185e8e255a051c1131efc5fde0c5a87ae735/.template.config/template.json) and [third-party notices](https://github.com/GhaylStack/ghaylstack/blob/2b90185e8e255a051c1131efc5fde0c5a87ae735/THIRD-PARTY-NOTICES.md) identify the upstream starter. The retained MIT text names its contributors. The local tool manifest mentions CLI `10.0.0-rc.1`. That tool pin alone does not identify the exact source commit.

The reference repository was [fullstackhero/dotnet-starter-kit](https://github.com/fullstackhero/dotnet-starter-kit). The following order breaks ties when reference signatures coincide.

| Reference | Commit | C# paths |
| --- | --- | ---: |
| v10.0.2 | `723293c7a1337f7eb968e7f68afb6df7e8dadbf7` | 1,777 |
| v10.0.1 | `44b952ef9585421c110b01703cd71e9a0f91de02` | 1,777 |
| 10.0.0 | `44412b23675b76fc38ddc8eefba93f60f0127be0` | 1,544 |
| main at collection | `7d4ba8fb6d86f9c20b6419e6b48ff47f94a9cdb7` | 1,777 |

Across 94 first-parent revisions from `10.0.0` through the collected main, the strongest C# overlap before the local import occurred at `v10.0.2`. That version shares 467 distinct raw Git blobs with the initial import, including 79 C# and 171 JS or TS blobs. The later upstream main postdates the import and changed two web lockfiles and the package props file. Its C# overlap is tied. No exact ancestry link between repositories is asserted.

The text comparison removed an initial UTF-8 BOM, converted CRLF to LF, then replaced the supplied case-sensitive aliases with one literal placeholder, longest first. It preserved other content, including comments and indentation. This produced 1,656 shared distinct C# texts out of 1,955 initial local texts and 1,767 upstream `v10.0.2` texts. Paths can share the same content. Text normalization can also equate different identifiers or comments. Manual and syntax review are required.

At the starter audit commit, 1,414 of the 2,000 tracked C# paths still yield an upstream `v10.0.2` text under that normalization. Another 251 link to a matching initial file through 242 edits and 9 rename candidates with edits. The remaining 335 need other evidence. The Git pass used a 50% rename threshold. Deletion and reintroduction at the same path, similarity-based renames and multi-file refactors limit historical inference.

## File and body evidence

The [audit utility](../../tools/independence/roslyn/) reads raw Git blobs. It never checks out or executes an upstream build. For each selected commit, it emits a C# JSON Lines inventory and a second inventory of XML project declarations. Roslyn parses every tracked ordinary `.cs` blob at the chosen revision. It performs the following comparisons.

1. **BYTES** compares SHA-256 over the exact blob contents.
2. **TOKENS** compares SHA-256 over length-prefixed pairs of compiler token kind and spelling, excluding trivia.
3. **ALPHA** replaces each distinct identifier by its first-occurrence ordinal within the comparison unit. Repeated identifiers keep their ordinal. Literal values and punctuation remain significant. This also normalizes referenced member names. A different API can still produce this signal.
4. **TREE** hashes the entire syntax tree in preorder using kind, child count and missing-node state. Tree identity ignores identifier and literal contents.
5. **NEAR** uses distinct rolling windows of 9 lexical tokens, 17 syntax entries and 6 semantic operations. Each channel uses the Sørensen–Dice coefficient. Semantics contribute 20% when each file has a bound API, at least one operation window and at most one invalid operation per three operations. The lexical and structural channels split the remaining weight equally. The triage threshold is 0.65 with at least 60 tokens on both sides. These are heuristic search settings. They have no interpretation as a probability or engineering score.
6. **BODY** identifies an exact identifier-canonical match for an executable body of at least 40 tokens when the stronger whole-file signals are absent. Body records cover methods, constructors, operators, accessors, property and indexer expressions, local functions, lambdas and individual top-level statements. Nested bodies can overlap. Counts are occurrences.
7. **UNVERIFIED** means no signal met those rules. It gives no assurance of independent authorship. Review all matched files too.

The tool reports the strongest file tier, breaking ties by weighted Dice. The first reference wins any remaining tie. Search windows use non-cryptographic 64-bit hashes. Whole-sequence digests use SHA-256. Distinct reference signatures are indexed by raw SHA-256 plus the semantic digest. All reference paths still appear in the inventories. Body hits include one origin and the number of matching indexed occurrences. Review the reference records directly for equivalent origins.

Semantic analysis uses Roslyn `IOperation` trees, including operation kind, special type, operator or branch kind and bound method, property, field or constructor metadata where available. The synthetic compilation combines one repository snapshot with common global imports and the installed .NET and ASP.NET runtime assemblies. This omits project-specific symbols, third-party references, analyzers and source generators. It can introduce name collisions. At the starter pin, 54,286 API occurrences bound and 38,637 of 417,773 operations were invalid. There were 1,275 best-file pairs with usable semantic Dice. All 2,000 tracked C# paths parsed without syntax errors or disabled regions. No comparison here establishes semantic equivalence.

The starter inventory included 64 project files including the template. It found no invalid XML or unresolved literal project-reference paths. Static declarations cover project edges, package references, central package versions and framework references. Build conditions are unevaluated. Transitive NuGet resolution, binary provenance, source-generator output, frontends and packaged resources require separate evidence.

## Starter breakdown

**Text** counts normalized full-file matches to `v10.0.2`. **Prior** counts additional files linked to a matching import. The seven one-letter columns are mutually exclusive Roslyn signals across all four references. B means BYTES, T means TOKENS, A means ALPHA, S means TREE, N means NEAR, M means BODY and U means UNVERIFIED. The final two columns count matching and eligible body occurrences across all files.

| Directory under `src` | Files | Text | Prior | B | T | A | S | N | M | U | Hits | Bodies |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| BuildingBlocks/Caching | 5 | 2 | 1 | 0 | 0 | 2 | 2 | 1 | 0 | 0 | 2 | 8 |
| BuildingBlocks/Core | 28 | 23 | 1 | 0 | 0 | 25 | 0 | 1 | 0 | 2 | 2 | 2 |
| BuildingBlocks/Eventing | 22 | 21 | 0 | 1 | 0 | 20 | 1 | 0 | 0 | 0 | 34 | 34 |
| BuildingBlocks/Eventing.Abstractions | 9 | 9 | 0 | 0 | 0 | 9 | 0 | 0 | 0 | 0 | 0 | 0 |
| BuildingBlocks/Jobs | 10 | 6 | 3 | 0 | 0 | 9 | 1 | 0 | 0 | 0 | 18 | 18 |
| BuildingBlocks/Mailing | 7 | 6 | 1 | 0 | 0 | 6 | 0 | 1 | 0 | 0 | 14 | 15 |
| BuildingBlocks/Persistence | 23 | 22 | 0 | 0 | 0 | 22 | 0 | 1 | 0 | 0 | 32 | 32 |
| BuildingBlocks/Quota | 11 | 11 | 0 | 0 | 0 | 11 | 0 | 0 | 0 | 0 | 26 | 26 |
| BuildingBlocks/Shared | 25 | 19 | 4 | 0 | 0 | 20 | 2 | 1 | 0 | 2 | 1 | 2 |
| BuildingBlocks/Storage | 13 | 9 | 3 | 0 | 0 | 9 | 1 | 3 | 0 | 0 | 35 | 38 |
| BuildingBlocks/Web | 61 | 48 | 8 | 0 | 0 | 52 | 3 | 4 | 0 | 2 | 99 | 115 |
| Host/GhaylStack.Api | 3 | 1 | 0 | 0 | 0 | 0 | 0 | 2 | 0 | 1 | 4 | 8 |
| Host/GhaylStack.AppHost | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 1 | 0 | 2 | 17 |
| Host/GhaylStack.DbMigrator | 5 | 1 | 0 | 0 | 0 | 0 | 0 | 5 | 0 | 0 | 26 | 32 |
| Host/GhaylStack.Migrations.PostgreSQL | 131 | 119 | 0 | 0 | 0 | 0 | 0 | 120 | 0 | 11 | 505 | 705 |
| Host/GhaylStack.PdfWorker | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 1 | 0 | 2 |
| Modules/Auditing | 86 | 80 | 6 | 0 | 0 | 84 | 1 | 1 | 0 | 0 | 106 | 107 |
| Modules/Billing | 121 | 103 | 1 | 0 | 0 | 104 | 0 | 10 | 0 | 7 | 90 | 105 |
| Modules/Catalog | 124 | 121 | 2 | 0 | 0 | 123 | 0 | 1 | 0 | 0 | 96 | 97 |
| Modules/Chat | 129 | 126 | 3 | 0 | 0 | 128 | 0 | 0 | 0 | 1 | 93 | 94 |
| Modules/Files | 71 | 59 | 5 | 1 | 0 | 60 | 3 | 6 | 0 | 1 | 47 | 52 |
| Modules/Identity | 300 | 253 | 39 | 0 | 0 | 277 | 4 | 14 | 0 | 5 | 268 | 308 |
| Modules/Multitenancy | 92 | 85 | 3 | 0 | 0 | 86 | 2 | 3 | 0 | 1 | 93 | 98 |
| Modules/Notifications | 36 | 29 | 2 | 0 | 0 | 31 | 0 | 2 | 0 | 3 | 22 | 27 |
| Modules/Organizations | 68 | 0 | 0 | 0 | 0 | 2 | 1 | 0 | 0 | 65 | 0 | 77 |
| Modules/Reporting | 19 | 0 | 0 | 0 | 0 | 2 | 0 | 0 | 0 | 17 | 0 | 32 |
| Modules/Tickets | 86 | 40 | 0 | 0 | 0 | 40 | 0 | 14 | 0 | 32 | 24 | 77 |
| Modules/Webhooks | 40 | 37 | 2 | 0 | 0 | 40 | 0 | 0 | 0 | 0 | 29 | 29 |
| Modules/Workflows | 50 | 0 | 0 | 0 | 0 | 2 | 1 | 0 | 0 | 47 | 0 | 58 |
| Tests | 395 | 182 | 163 | 33 | 3 | 250 | 40 | 40 | 3 | 26 | 2138 | 2355 |
| ThirdParty | 16 | 0 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 15 | 0 | 20 |
| Tools | 12 | 2 | 4 | 0 | 0 | 2 | 2 | 7 | 0 | 1 | 13 | 48 |
| **Total** | **2,000** | **1,414** | **251** | **35** | **3** | **1,416** | **65** | **237** | **4** | **240** | **3,819** | **4,638** |

The two methods of counting overlap. For example, three small historical migrations match normalized text despite falling below the syntax threshold. Five edited or renamed paths with import matches also fall into U. One is the role-claim class with a stored-name mapping. Absence of a syntax signal cannot clear a component.

## Manual review and corrective work

The following samples were compared against Git objects, initial-to-current diffs and the reference trees. They establish actionable findings. They do not constitute adjudication of every hit.

| Surface | Evidence and disposition |
| --- | --- |
| Byte-identical files | 33 are tests. The other two are short `AssemblyInfo.cs` declarations under Eventing and Files. Their friend-assembly attributes are common infrastructure. They carry far less authorship evidence than matching long executable bodies. Retain test behavior while defining independent acceptance cases. |
| Core and event delivery | `RedisKeyPrefix.cs` and `OutboxDispatcher.cs` match the alias-normalized import, have identical identifier-canonical signatures and operation Dice 1. Preserve key-ring lookup, cache separation, event dispatch and failure behavior through specifications and independent tests. |
| Identity and isolation | Both `PathAwareAuthorizationHandler.cs` and `RequiredPermissionAuthorizationHandler.cs` have exact normalized text, identical canonical signatures and operation Dice 1. `TenantService.cs` has 12 matching bodies. Preserve authorization conjunctions, tenant boundaries and denial outcomes. `TokenService.cs` has an initial text match and later refresh-token changes, with weighted Dice 0.923637. Preserve the versioned refresh contract and existing credentials. |
| Realtime | `PresenceTracker.cs` has three matching bodies. `HeroRealtimeExtensions.cs` retains two matching bodies and weighted Dice 0.928345. The post-import disconnect-on-expiry behavior must survive replacement. Coordinate any backplane channel migration across nodes. |
| Storage | `LocalStorageService.cs` has seven matching bodies. `StorageUploadKeys.cs` has an initial text match and weighted Dice 0.914566 after the stored-type mapping change. Preserve historical attachment access and reject unowned deletion targets. Keep historical type names at the compatibility boundary. |
| Caching and module discovery | `ObservableHybridCache.cs` changed telemetry disclosure and the no-listener fast path. Its original full-text match and later weighted Dice 0.708841 establish a modified lineage. `ModuleLoader.cs` changed lock and attribute types while retaining a matching body. Preserve fast-path allocation behavior, service ordering and conflict handling. |
| Webhooks and CLI | `WebhookDispatcher.cs` matches normalized text, an executable body and operation Dice 1. Preserve delivery and tenant-specific signing semantics. `ProcessRunner.cs` has three matching bodies and changed process argument handling. `NewCommand.cs` has two matching bodies. Verify paths containing spaces and argument separation. |
| Organizations, Reporting and Workflows | These module names are absent from the upstream `v10.0.2` tree. Six 14-token marker/resource types collide with upstream markers after canonicalization. The Organizations and Workflows database initializers share the Catalog initializer's tree and matching migration structure. Generic conventions are plausible. Keep these components UNVERIFIED pending independent source evidence. |
| Historical data and generated files | The PostgreSQL migration project has 119 normalized text matches. Preserve every applied migration, including no-op schema transitions, and the associated legal notices. Isolate historical upgrade tooling from the release runtime. Check a newly generated installation separately. |
| External source | A 15-token Finbuckle `AssemblyInfo.cs` has the same tree as an Eventing friend-assembly declaration, with a different assembly target. Its own copyright and [import record](../../src/ThirdParty/Finbuckle/PROVENANCE.md) point to a distinct dependency. Keep the license, verify import hashes and distinguish local modifications in the SBOM. |

## Related public repositories

The [repository census](repositories.md) supplies the candidate pins. The following counts compare each tip directly to the four upstream trees. No application is cleared by an absence of C# paths. The profile, site, Frames and Pilot snapshots each contained zero tracked C# paths.

| Public repository | Files | B | T | A | S | N | M | U | Hits | Bodies |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| ghaylstack | 2000 | 35 | 3 | 1416 | 65 | 237 | 4 | 240 | 3819 | 4638 |
| ghayl-ai | 2098 | 35 | 3 | 1392 | 59 | 246 | 5 | 358 | 3817 | 5256 |
| ghayl-assets | 2007 | 35 | 3 | 1418 | 58 | 232 | 5 | 256 | 3809 | 4648 |
| ghayl-docs | 2013 | 35 | 3 | 1409 | 58 | 239 | 5 | 264 | 3804 | 4678 |
| ghayl-fleet | 2168 | 35 | 3 | 1434 | 60 | 216 | 2 | 418 | 3868 | 5855 |
| ghayl-flow | 2019 | 35 | 3 | 1417 | 56 | 232 | 5 | 271 | 3809 | 4703 |
| ghayl-geo | 2013 | 35 | 3 | 1413 | 57 | 237 | 6 | 262 | 3808 | 4658 |
| ghayl-insight | 2006 | 35 | 3 | 1414 | 58 | 234 | 6 | 256 | 3801 | 4661 |
| ghayl-projects | 2008 | 35 | 3 | 1418 | 57 | 232 | 6 | 257 | 3813 | 4669 |
| ghayl-shield | 2006 | 35 | 3 | 1415 | 58 | 235 | 5 | 255 | 3805 | 4673 |
| ghayl-studio | 2010 | 35 | 3 | 1417 | 57 | 232 | 5 | 261 | 3809 | 4672 |

## Reproduce and inspect

Use the pinned .NET 11 SDK, Python 3.10+ and recent Git with full local histories. Run from the checkout containing these audit tools. The paths below assume the starter and external reference are sibling checkouts. Choose a new output directory per run and keep raw records on access-controlled storage. No external package restore is required for the scanner beyond installed SDK and runtime packs.

```sh
dotnet build tools/independence/roslyn -c Release -warnaserror
dotnet run --no-build -c Release --project tools/independence/roslyn -- self-test
dotnet run --no-build -c Release --project tools/independence/roslyn -- scan ../audit-output ../dotnet-starter-kit 723293c7a1337f7eb968e7f68afb6df7e8dadbf7,44b952ef9585421c110b01703cd71e9a0f91de02,44412b23675b76fc38ddc8eefba93f60f0127be0,7d4ba8fb6d86f9c20b6419e6b48ff47f94a9cdb7 ../ghaylstack 8ba1565bdec4e6360fae0c0ca2978efc185b7490
python -B tools/independence/roslyn/rank_history.py ../ghaylstack 2b90185 ../dotnet-starter-kit 10.0.0 7d4ba8fb ../history.csv --local-alias GhaylStack --reference-alias FSH.Starter --reference-alias FSH
python -B tools/independence/roslyn/trace_lineage.py ../ghaylstack 8ba1565 2b90185 ../dotnet-starter-kit v10.0.2 ../trace.jsonl --local-alias GhaylStack --reference-alias FSH.Starter --reference-alias FSH
python -B tools/independence/roslyn/verify_records.py ../audit-output ../expected.json
```

Append `REPOSITORY COMMIT` pairs after the first candidate for additional trees. The verifier expects an independent JSON manifest with `reference` and `candidate` maps keyed by full commit IDs and valued by local repository directories relative to the command's working directory. Use exactly the requested pins. It recomputes source and project blob SHA-256 from Git, checks coverage, validates referenced origins and exact body hits, and reconciles summary counts. It does not recompute Roslyn features or assert that every match has been reviewed. Re-run the scanner from trusted tools and compare its outputs.

The pinned public tips account for 22,348 C# paths and 41,962 matching body occurrences among 53,111 eligible occurrences, counting each repository separately. Results were generated with .NET SDK 11.0.101, runtime 11.0.1 and Roslyn 5.12.0.0. The four reference snapshots produced 2,212 distinct indexed signatures. The Release build completed with warnings treated as errors and 14 calibration assertions passed. The verifier reconciled the supplied Git pins, files, digests, clone references and totals. Four negative controls rejected changed raw, identifier-canonical, tree and method-origin records. A second scan from nested Git directories produced identical hashes for all ten JSON Lines files covering the starter pin and four references.

| Evidence from the Windows run | SHA-256 |
| --- | --- |
| Starter C# inventory | `0daca92eb839717daca9f9bc2ec035767108b841eaf9932483fd48a13667e531` |
| Starter project graph | `ab47771f08ded7437ecfad0ef1993bbe78955328657e96f7d55f472675b7eb85` |
| History ranking | `84315fa4b6c9cd0aff79a483549d18724e27bcc0c9f0cb8b7474aad76fbbc9c6` |
| Path lineage | `e050a1f0f0e40c43319d1fff91a0e8eecae22dda114ef5357f0d1463deeeb862` |

Record line endings and runtime binding can change output hashes across platforms. The blob fingerprints refer to unfiltered Git contents.

The original history, notice files and source import records must stay intact. Any release decision also requires resolution of unverified sources, independent acceptance tests and a final audit of the exact candidate and distribution contents. Obtain independent legal review before changing license terms.
