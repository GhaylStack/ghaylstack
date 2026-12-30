"""Offline deployment file converter. Uses no shell, environment or external services."""

import codecs
import json
import os
from pathlib import Path
import re
import secrets
import stat
import sys
from urllib.parse import urlsplit


COMPOSE = frozenset("""
    ADMIN_INACTIVITY_IDLE_MS ADMIN_PORT ADMIN_URL API_PORT API_URL
    DASHBOARD_INACTIVITY_IDLE_MS DASHBOARD_PORT DASHBOARD_URL DEFAULT_LANGUAGE
    DEFAULT_TENANT INACTIVITY_WARNING_MS MAILPIT_PORT MAIL_FROM REDIS_KEY_PREFIX
    S3_PORT S3_PUBLIC_URL SMTP_HOST SMTP_PASSWORD SMTP_PORT SMTP_SECURITY SMTP_USERNAME
""".split())
CURRENT_ONLY = frozenset("""
    ACME_EMAIL ADMIN_DOMAIN API_DOMAIN DASHBOARD_DOMAIN EDGE_SUBNET PROXY_IP
    REALTIME_CHANNEL S3_DOMAIN
""".split())
WEB = {
    "API_URL": "apiBase",
    "DEFAULT_TENANT": "defaultTenant",
    "DEFAULT_LANGUAGE": "defaultLanguage",
    "INACTIVITY_IDLE_MS": "inactivityIdleMs",
    "INACTIVITY_WARNING_MS": "inactivityWarningMs",
}
PORTALS = {"admin": {**WEB, "DASHBOARD_URL": "dashboardUrl"}, "dashboard": WEB}
REQUIRED = {
    "compose": {"API_URL", "ADMIN_URL", "DASHBOARD_URL", "S3_PUBLIC_URL"},
    "api-only": {"ADMIN_URL", "DASHBOARD_URL", "S3_PUBLIC_URL"},
    "admin": {"API_URL", "DASHBOARD_URL"},
    "dashboard": {"API_URL"},
}
TEMPLATES = {"admin-template": "admin", "dashboard-template": "dashboard"}
MAX_BYTES = 1024 * 1024


class Rejected(Exception):
    """Closed diagnostics. Never include an input name, path, value or parser error."""


def require(condition, message="Invalid input."):
    if not condition:
        raise Rejected(message)


# Match one physical assignment. Only single quotes allow literal dollar signs.
# Keep whitespace, quote style, comments, BOM, final newline and original endings.
ASSIGNMENT = re.compile(
    r"[ \t]*(?P<key>[A-Za-z_][A-Za-z0-9_]*)[ \t]*=[ \t]*(?P<rhs>.*)"
)
LITERAL = re.compile(
    r"""(?:'(?P<single>[^'\\\x60]*)'|"(?P<double>[^"\\$\x60]*)"|"""
    r"""(?P<plain>[^ \t'"\\$\x60#;&|<>()]*))"""
    r"(?:[ \t]+#[^\r\n]*)?"
)


def valid_origin(value):
    try:
        url = urlsplit(value)
        return (
            url.scheme in ("http", "https") and url.hostname and url.username is None
            and (url.port is None or url.port > 0) and not url.netloc.endswith(":")
            and url.path in ("", "/") and not any(c in value for c in "?#\\\"")
            and not any(c.isspace() for c in value)
        )
    except ValueError:
        return False


def convert_env(text, profile):
    allowed = PORTALS.get(profile, COMPOSE)
    seen = set()
    output = []
    for number, raw in enumerate(text.split("\n"), 1):
        line = raw.removesuffix("\r")
        if not line.strip(" \t") or line.lstrip(" \t").startswith("#"):
            output.append(raw)
            continue
        match = ASSIGNMENT.fullmatch(line)
        require(match, f"Line {number} requires one literal assignment.")
        literal = LITERAL.fullmatch(match["rhs"].rstrip(" \t"))
        require(literal, f"Line {number} requires a single literal value.")
        key = match["key"]
        prefix, _, suffix = key.partition("_")
        if prefix.upper() in ("FSH", "GHAYL"):
            require(prefix in ("FSH", "GHAYL") and (
                suffix in allowed or
                (profile not in PORTALS and prefix == "GHAYL" and suffix in CURRENT_ONLY)
            ), f"Line {number} has an unsupported deployment setting.")
            key = "GHAYL_" + suffix
            value = literal["single"] or literal["double"] or literal["plain"] or ""
            if suffix == "DEFAULT_TENANT":
                require('"' not in value and "\t" not in value, f"Line {number} has an invalid tenant.")
            if suffix == "DEFAULT_LANGUAGE":
                require(re.fullmatch(r"(?:ar|en)(?:-[a-z0-9]{1,8})*", value, re.I | re.ASCII),
                        f"Line {number} has an invalid language.")
            if suffix.endswith("_URL") and (value or suffix in REQUIRED[profile]):
                require(valid_origin(value), f"Line {number} needs a public origin.")
            if suffix.endswith("_PORT") and value:
                require(re.fullmatch("[0-9]{1,5}", value) and 0 < int(value) <= 65535,
                        f"Line {number} has an invalid port.")
            if suffix.endswith("_MS") and value:
                require(re.fullmatch("[1-9][0-9]*", value), f"Line {number} has an invalid duration.")
            if suffix == "REDIS_KEY_PREFIX":
                require(not re.search(r"[{}\s]", value), f"Line {number} has an invalid namespace.")
            raw = raw[:match.start("key")] + key + raw[match.end("key"):]
        # Collisions also include case variants on case-insensitive hosts.
        require(key.upper() not in seen, f"Line {number} duplicates or conflicts with an earlier setting.")
        seen.add(key.upper())
        output.append(raw)
    require(all("GHAYL_" + name in seen for name in REQUIRED[profile]),
            "Missing a required public origin for this deployment.")
    return "\n".join(output)


PLACEHOLDER = re.compile(r"\$(?:\{((?:GHAYL|FSH)_[A-Z0-9_]+)\}|((?:GHAYL|FSH)_[A-Z0-9_]+))")


def unique_object(pairs):
    require(len(dict(pairs)) == len(pairs), "Template contains a duplicate field.")
    return dict(pairs)


def invalid_constant(_):
    raise Rejected("Template contains a non-JSON number.")


def convert_template(text, profile):
    """Inspect the runtime shape without rendering any portal values."""
    contract = PORTALS[TEMPLATES[profile]]
    expected = {}
    output = []
    probe = []
    position = 0
    for match in PLACEHOLDER.finditer(text):
        key = match[1] or match[2]
        suffix = key.partition("_")[2]
        require(suffix in contract and contract[suffix] not in expected,
                "Template contains an unknown or conflicting placeholder.")
        literal = text[position:match.start()]
        output.extend((literal, match[0].replace("FSH_", "GHAYL_", 1)))
        # A unique marker distinguishes the two numeric positions and quoted strings.
        marker = secrets.token_hex(16)
        if suffix.endswith("_MS"):
            marker = int(marker, 16)
        expected[contract[suffix]] = marker
        probe.extend((literal, str(marker)))
        position = match.end()
    require(len(expected) == len(contract) == text.count("$"),
            "Template has missing or ambiguous placeholders.")
    output.append(text[position:])
    probe.append(text[position:])
    model = json.loads("".join(probe), object_pairs_hook=unique_object, parse_constant=invalid_constant)
    require(isinstance(model, dict) and all(model.get(k) == v for k, v in expected.items()),
            "Template fields must match the portal contract.")
    return "".join(output)


def convert(data, profile):
    require(0 < len(data) <= MAX_BYTES, "File size outside the supported range.")
    bom = codecs.BOM_UTF8 if data.startswith(codecs.BOM_UTF8) else b""
    text = data[len(bom):].decode("utf-8")
    require(not re.search(r"\r(?!\n)|[\x00-\x08\x0b\x0c\x0e-\x1f\x7f-\x9f\ufeff\u2028\u2029]", text),
            "Unsupported characters or line endings.")
    if profile in TEMPLATES:
        result = convert_template(text, profile)
    else:
        require(profile in REQUIRED, "Choose a deployment profile.")
        result = convert_env(text, profile)
    encoded = bom + result.encode("utf-8")
    require(len(encoded) <= MAX_BYTES, "Converted file exceeds the size limit.")
    return encoded


def plain(info):
    return not (stat.S_ISLNK(info.st_mode) or
                getattr(info, "st_file_attributes", 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT)


def file_paths(names):
    paths = []
    for name in names:
        candidate = Path(name)
        require(candidate.name and ".." not in candidate.parts, "Invalid path.")
        if os.name == "nt":
            require(sys.version_info >= (3, 13), "Windows requires Python 3.13 or later.")
            require(not candidate.drive.startswith("\\\\") and
                    all(not os.path.isreserved(p) for p in candidate.parts if p != candidate.anchor),
                    "Use local, regular paths.")
        paths.append(candidate.absolute())
    parent = paths[0].parent
    require(len(set(paths)) == len(paths) and all(p.parent == parent for p in paths),
            "Use distinct files in one private directory.")
    for folder in (*reversed(parent.parents), parent):
        info = folder.lstat()
        require(plain(info) and stat.S_ISDIR(info.st_mode), "Linked directories are unsupported.")
    if os.name == "posix":
        require(info.st_uid == os.geteuid() and not info.st_mode & 0o077,
                "Use an operator-owned private directory.")
    return paths


def read_private(path):
    info = path.lstat()
    require(plain(info) and stat.S_ISREG(info.st_mode) and info.st_nlink == 1,
            "Use a single regular, unlinked input.")
    if os.name == "posix":
        require(info.st_uid == os.geteuid() and stat.S_IMODE(info.st_mode) in (0o400, 0o600),
                "Input must be owner-only and readable.")
    flags = os.O_RDONLY | getattr(os, "O_NOFOLLOW", 0) | getattr(os, "O_NONBLOCK", 0)
    flags |= getattr(os, "O_BINARY", 0)
    with os.fdopen(os.open(path, flags), "rb") as stream:
        require(os.path.samestat(info, os.fstat(stream.fileno())), "Input changed.")
        data = stream.read(MAX_BYTES + 1)
        after = os.fstat(stream.fileno())
        require(len(data) == info.st_size == after.st_size <= MAX_BYTES and
                after.st_mtime_ns == info.st_mtime_ns and after.st_nlink == 1,
                "Input changed or exceeds the size limit.")
    return data, stat.S_IMODE(info.st_mode)


def publish(path, data, mode):
    # The private directory supplies inherited access rights on Windows (Python 3.13+).
    # Publish only a complete file. A hard link cannot replace an existing name.
    stage = path.parent / (".env-stage-" + secrets.token_hex(16))
    stage.mkdir(mode=0o700)
    temporary = stage / "data"
    try:
        with temporary.open("xb") as stream:
            if os.name == "posix":
                os.fchmod(stream.fileno(), mode)
            require(stream.write(data) == len(data), "Incomplete output.")
            stream.flush()
            os.fsync(stream.fileno())
        os.link(temporary, path)
    finally:
        temporary.unlink(missing_ok=True)
        stage.rmdir()


USAGE = """Usage: python -I -B convert.py ACTION PROFILE FILES
  check    PROFILE ORIGINAL
  convert  PROFILE ORIGINAL NEW
  verify   PROFILE ORIGINAL NEW
  restore  PROFILE ORIGINAL NEW ROLLBACK
Profiles: compose, api-only, admin, dashboard, admin-template, dashboard-template
All files must be distinct siblings in a private local directory."""


def main(args):
    counts = {"check": 3, "convert": 4, "verify": 4, "restore": 5}
    if args == ["--help"]:
        print(USAGE)
        return 0
    try:
        require(args and len(args) == counts.get(args[0]), USAGE)
        action, profile, *names = args
        paths = file_paths(names)
        source, mode = read_private(paths[0])
        target = convert(source, profile)
        if action == "convert":
            publish(paths[1], target, mode)
        elif action in ("verify", "restore"):
            require(read_private(paths[1])[0] == target, "Converted file differs. Stop and reconcile.")
            if action == "restore":
                publish(paths[2], source, mode)
        print("File operation completed.")
        return 0
    except Rejected as error:
        print(str(error), file=sys.stderr)
    except (OSError, ValueError, OverflowError, RecursionError):
        print("Invalid file, unavailable path or existing destination.", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
