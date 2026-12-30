# Dependency observations for the starter

The two inventories were reconciled against the restored projects and package locks at
`eb6ae24da5e0fa9416495c9b8b40553a80da23d4`, before selecting template options.
This check includes the test-only SQLite provider used by Files.Tests. The earlier
source snapshot at `c8780ec07052d93353fd1e8463885aa9fc0d9f75` predates that dependency.
They include development and test dependencies. A generated project may contain
a subset and can resolve different versions after an update. Recheck the actual
packages, images, binaries and assets before distributing a project.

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
