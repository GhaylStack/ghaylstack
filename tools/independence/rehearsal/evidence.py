"""Comparison rules for the unchanged database contract. No live inputs or connections."""

from collections import defaultdict
from dataclasses import dataclass
from hashlib import sha256
import json
from pathlib import Path
import re


class RehearsalError(Exception):
    """Diagnostic messages must be safe for a public build log."""


def require(condition, message):
    if not condition:
        raise RehearsalError(message)


def digest(data):
    return sha256(data).hexdigest()


def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(",", ":")).encode()


def migrations(root):
    directory = Path(root) / "src/Host/GhaylStack.Migrations.PostgreSQL"
    ids = []
    for path in directory.rglob("*.Designer.cs"):
        names = re.findall(r'\[Migration\("([^"]+)"\)\]', path.read_text(encoding="utf-8-sig"))
        require(len(names) == 1 and path.name == names[0] + ".Designer.cs", "Invalid migration metadata")
        require((path.parent / (names[0] + ".cs")).is_file(), "Missing migration implementation")
        ids.extend(names)
    require(ids and len(ids) == len(set(ids)), "Missing or duplicate migration IDs")
    return sorted(ids)


def read_snapshot(data, expected):
    groups = defaultdict(list)
    for line in data.splitlines():
        row = json.loads(line)
        require(row[0] in {"engine", "violation", "migration", "ddl", "table", "sequence"}, "Unknown result")
        groups[row[0]].append(row[1:])

    require(len(groups["engine"]) == 1, "Missing database identity")
    engine = groups["engine"][0]
    require(len(engine) == 5 and engine[:3] == ["180007", "i", "en-US-u-ka-shifted"]
            and engine[3] and engine[4] == "UTF8", "Unexpected PostgreSQL or ICU configuration")
    require(sorted(groups["violation"]) == [
        ["invalid indexes", 0], ["tenant role mismatch", 0], ["unvalidated constraints", 0]
    ], "Constraint, index or tenant relationship failed")
    require(sorted(groups["migration"]) == [[name] for name in expected], "Applied migration set differs from source")
    require({"column", "index", "constraint", "extension"} <= {x[0] for x in groups["ddl"]}, "Incomplete DDL")

    tables = {}
    for table, count, hashes in groups["table"]:
        require(table not in tables and len(hashes) == count and
                all(re.fullmatch("[a-f0-9]{64}", h) for h in hashes), "Invalid table evidence")
        tables[table] = (count, digest(canonical(sorted(hashes))))

    minimum = {
        "tenant.Tenants": 3, "identity.Users": 4, "identity.Roles": 6, "identity.UserRoles": 3,
        "identity.RoleClaims": 1, "files.FileAssets": 3, "audit.AuditRecords": 3,
        "webhooks.Subscriptions": 3, "public.__EFMigrationsHistory": len(expected),
    }
    counts = {name: tables.get(name, (0,))[0] for name in minimum}
    require(counts["tenant.Tenants"] == 3 and all(counts[k] >= v for k, v in minimum.items()),
            "Missing or empty required fixture")
    groups.pop("table")
    metadata = {kind: digest(canonical(sorted(entries, key=canonical))) for kind, entries in groups.items()}
    return {"tables": tables, "metadata": metadata, "counts": counts}


@dataclass(frozen=True, repr=False)
class Backup:
    database: bytes
    external: bytes
    database_hash: str
    external_hash: str

    @classmethod
    def capture(cls, database, external):
        require(database.startswith(b"PGDMP"), "Expected a PostgreSQL custom archive")
        external_counts(external)
        return cls(database, external, digest(database), digest(external))

    def verify(self):
        require(digest(self.database) == self.database_hash and digest(self.external) == self.external_hash,
                "Backup digest mismatch")


def external_counts(data):
    copy = json.loads(data)
    require(isinstance(copy.get("Ring"), list) and copy["Ring"] and all(copy["Ring"]), "Missing key ring")
    assets = copy.get("Assets", [])
    require(len(assets) == 3 and all(a["Bytes"] and a["Type"] for a in assets)
            and len({a["Key"] for a in assets}) == 3, "Missing or duplicate object")
    return {"keys": len(copy["Ring"]), "objects": len(assets)}


def compare(expected, actual):
    require(expected["metadata"] == actual["metadata"], "DDL, sequence state or migration drift")
    require(expected["tables"] == actual["tables"], "Table count, membership or row digest drift")
    require(expected["external"] == actual["external"], "File or key-ring drift")


def report(phase, snapshot):
    # Only known table names, counts and aggregate digests may reach a public log.
    print(phase, json.dumps({
        **snapshot["counts"], **snapshot["external_counts"],
        "tables": len(snapshot["tables"]),
        "rows": sum(item[0] for item in snapshot["tables"].values()),
        "rows_sha256": digest(canonical(snapshot["tables"])),
        "metadata_sha256": digest(canonical(snapshot["metadata"])),
        "external_sha256": snapshot["external"],
    }, sort_keys=True), flush=True)
