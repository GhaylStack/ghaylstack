"""Shared strict JSON and evidence contract primitives for the release gate."""
import hashlib
import json
import math
import re

HEX = re.compile(r"[a-f0-9]{64}")


class Incomplete(ValueError):
    """A required observation or independently approved policy is missing."""


class Failed(ValueError):
    """Observed evidence contradicts a mandatory criterion."""


def require(condition, field):
    if not condition:
        raise Incomplete(field)


def passed(condition, field):
    if not condition:
        raise Failed(field)


def count(n):
    return type(n) is int and n >= 0


def digest(s):
    return isinstance(s, str) and bool(HEX.fullmatch(s)) and s != "0"*64


def label(s):
    return isinstance(s, str) and bool(s.strip()) and s == s.strip() and s.isprintable()


def canonical(value):
    return json.dumps(value, sort_keys=True, allow_nan=False, ensure_ascii=False, separators=(",", ":")).encode()


def checksum(value):
    return hashlib.sha256(canonical(value)).hexdigest()


def strict_json(raw):
    def pairs(values):
        out = {}
        for key, value in values:
            require(key not in out, "duplicate JSON key")
            out[key] = value
        return out

    def refuse(_):
        raise Incomplete("non-finite JSON number")

    def finite(value):
        result = float(value)
        require(math.isfinite(result), "non-finite JSON number")
        return result

    return json.loads(raw, object_pairs_hook=pairs, parse_constant=refuse, parse_float=finite)


def unique_labels(values):
    return isinstance(values, list) and values and all(label(x) for x in values) and len(set(values)) == len(values)


def subject(doc):
    return {k: doc[k] for k in ("repository", "commit", "tree", "baseline")}


def fields(item, names, message):
    require(isinstance(item, dict) and set(item) == set(names.split()), message)


def record_fields(item, names, message):
    fields(item, "repository commit tree baseline schema name " + names, message)
