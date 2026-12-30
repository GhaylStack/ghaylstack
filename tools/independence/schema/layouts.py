"""Enumerate physical layouts reachable through the declared provider transitions.

A dropped PostgreSQL column leaves an invisible gap. A later ADD appends the
column and does not restore its old ordinal. Each guard must match one complete
reachable layout. Sorting columns or accepting arbitrary permutations would
mask drift. This generator never opens a connection or edits a migration.
"""
from collections import deque
from copy import deepcopy
import json

from shape import state


def _require(value):
    if not value:
        raise ValueError("Invalid provider state transition")


def _stamp(snapshot):
    # Preserve order only for column names. All definitions use canonical keys.
    visible = {name: list(table["columns"]) for name, table in snapshot.items()}
    return json.dumps([visible, snapshot], sort_keys=True, separators=(",", ":"))


def _cross(before, expected, effects):
    """Apply physical position and default semantics to the target contract."""
    current = {name: dict(t["columns"]) for name, t in before.items()}
    for action in effects:
        kind = action["kind"]
        if kind not in ("column", "renameColumn", "table"):
            continue
        name = action["table"]
        new = action["after"]
        if kind == "table":
            _require((name in current) == (new is None))
            if new is None:
                del current[name]
            else:
                current[name] = {col: new["columns"][col] for col in action["columnOrder"]}
            continue
        columns = current[name]
        field = action["name"]
        _require((field in columns) == (action["before"] is not None))
        if new is None:
            del columns[field]
        elif kind == "renameColumn":
            renamed = action["newName"]
            _require(renamed not in columns)
            current[name] = {renamed if c == field else c: columns[c] for c in columns}
        else:
            # Type and nullability changes preserve the ordinal. The forward
            # tenant-name transition explicitly clears a reverse-only default.
            columns[field] = new

    _require(expected.keys() == current.keys())
    result = deepcopy(expected)
    for table, columns in current.items():
        reference = expected[table]["columns"]
        _require(columns.keys() == reference.keys())
        for col in columns:
            if columns[col] == reference[col]:
                continue
            allowed = {("tenant.Tenants", "Name"): "", ("chat.ChannelMembers", "IsMuted"): False}
            key = (table, col)
            _require(key in allowed and "default" not in reference[col])
            _require(columns[col] == {**reference[col], "default": allowed[key]})
        result[table]["columns"] = columns
    return result


def alternatives(owner):
    """Return exact additional layouts for each prefix, excluding the canonical one."""
    ids = owner["ids"]
    canonical = [state(owner, i) for i in range(len(ids) + 1)]
    pending = deque(enumerate(canonical))
    visited = [{_stamp(layout)} for layout in canonical]
    layouts = [[] for _ in canonical]
    while pending:
        prefix, origin = pending.popleft()
        for direction, delta in (("up", 1), ("down", -1)):
            destination = prefix + delta
            if not 0 <= destination <= len(ids):
                continue
            step = ids[min(prefix, destination)]
            effects = owner["transitions"][step][direction]
            layout = _cross(origin, canonical[destination], effects)
            stamp = _stamp(layout)
            if stamp in visited[destination]:
                continue
            visited[destination].add(stamp)
            _require(len(visited[destination]) <= 8)
            layouts[destination].append(layout)
            pending.append((destination, layout))
    _require(not layouts[0] and not layouts[-1])
    return layouts
