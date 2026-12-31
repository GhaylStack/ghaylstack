# Dependency observations for the starter

Source revision `c40b144ac73e35db08a4bc72855c667e62389dd1`

The inventories cover restored projects and package locks before template selection.
They include development and test dependencies. A generated project may contain
a subset and can resolve different versions after an update. Recheck the actual
packages, images, binaries and assets before distributing a project.

The review at `eb6ae24da5e0fa9416495c9b8b40553a80da23d4` already included
the test-only SQLite provider in Files.Tests. Catalog.Tests, Chat.Tests and
Notifications.Tests now also use that provider. Each project adds eight package
occurrences and resolves Microsoft.Extensions.DependencyModel at 11.0.1
instead of 11.0.0. Ten NuGet rows changed in their project lists. The set of
package names and versions across the solution stayed the same.

Compared with the inventories at `469a98fc81982d1b9c2e7915a247d30be7ab01bb`,
the NuGet file is unchanged. Five npm entries changed. Admin, Dashboard and
Mobile moved their top-level `ws` installation from 7.5.14 to 7.5.16. Mobile
also moved Expo's nested `ws` from 8.23.2 to 8.23.4 and `js-yaml` from 4.3.2
to 4.3.3. All five entries still declare MIT. Installation location does
not establish a direct dependency.

Use the raw Git blobs for the following SHA-256 comparisons. Checkout settings
can change line endings. Run `git cat-file blob <object>` and hash its binary
output without decoding it or adding a newline.

| File | Git object | SHA-256 |
| --- | --- | --- |
| nuget-licenses.csv | `22ee15969de7c9a4197069b8103ac174ef9868d9` | `ca0c9def040d564c0981d73af03d3cec2bb8be147b9f967368b6db9cd77170f8` |
| npm-licenses.csv | `b170c2405a5293f269a903d48d5d64dc8aac3be4` | `790c280116a48076c24ddc849d0af94bec68f37f5af1ea3cf216ef639613acc0` |

| Inventory | What each row represents | Evidence limits |
| --- | --- | --- |
| [NuGet](nuget-licenses.csv) | A restored package name and version in the source projects, its requested relationship and the projects that reference it | The hash comparison checks the local package against the restore record. A file declaration points to a path inside the package. |
| [npm](npm-licenses.csv) | An application, lockfile location, package and version | Integrity is the lockfile value. Optional and bundled entries may lack individual digests. |

The observed 298 NuGet identities all have matching package content hashes.
Seven have no package license expression or file declaration. Preserve the
[legacy evidence](../legacy-licenses.json) and review the original sources for
each exact version. The npm files record 1,501 occurrences across the three
applications. Twelve bundled, optional development entries lack their own
integrity field. The enclosing archive and the actual bundled contents need
separate verification. Empty fields remain visible.

Keep the [historical NuGet](../nuget-licenses.csv) and [historical npm](../npm-licenses.csv)
records, [package license texts](../packages/) and [original notices](../../THIRD-PARTY-NOTICES.md)
together. Review all redistribution conditions and any source offers before release.
The inventory alone cannot establish permission to change a license.

## Reproduction

In a checkout with Git history, run
`python -B -m unittest discover -s tools/independence/gate -p test_inventory.py`.
This checks both inventories against the source and the current commit. It
also detects changes to the client package manifests, locks and central NuGet
version declarations. Recollect the graph for every distribution.

In the full development repository, restore the source projects and separately
maintained tooling against the selected revision. Run
`python -B tools/independence/compliance/audit.py --help` for the checkout,
restore directory, package cache and output arguments. The collector compares
the two observed CSVs to this directory and retains the historical differences
in a separate file. Review all differences and gaps. Use `--check` to verify the
evidence bytes on replay. A replay can reproduce an incomplete result.
