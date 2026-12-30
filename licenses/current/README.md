# Dependency observations for the starter

The two inventories cover restored projects and package locks at
`469a98fc81982d1b9c2e7915a247d30be7ab01bb`, before selecting template options.
They include development and test dependencies. A generated project may contain
a subset and can resolve different versions after an update. Recheck the actual
packages, images, binaries and assets before distributing a project.

The review at `eb6ae24da5e0fa9416495c9b8b40553a80da23d4` already included
the test-only SQLite provider in Files.Tests. Catalog.Tests, Chat.Tests and
Notifications.Tests now also use that provider. Each project adds eight package
occurrences and resolves Microsoft.Extensions.DependencyModel at 11.0.1
instead of 11.0.0. Ten NuGet rows changed in their project lists. The set of
package names and versions across the solution stayed the same.

Use the raw Git blobs for the following SHA-256 comparisons. Checkout settings
can change line endings. Run `git cat-file blob <object>` and hash its binary
output without decoding it or adding a newline.

| File | Git object | SHA-256 |
| --- | --- | --- |
| nuget-licenses.csv | `22ee15969de7c9a4197069b8103ac174ef9868d9` | `ca0c9def040d564c0981d73af03d3cec2bb8be147b9f967368b6db9cd77170f8` |
| npm-licenses.csv | `6b5b9c91ba8324f7cd50f8b4441b1e837bade189` | `b26edab1593150f6fe6679126fa091bf54b17b122700ed8ef977f20ce6ccd7cb` |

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

In the full development repository, restore the source projects and separately
maintained tooling against the selected revision. Run
`python -B tools/independence/compliance/audit.py --help` for the checkout,
restore directory, package cache and output arguments. The collector compares
the two observed CSVs to this directory and retains the historical differences
in a separate file. Review all differences and gaps. Use `--check` to verify the
evidence bytes on replay. A replay can reproduce an incomplete result.
