"""Exercise a local candidate feed on a disposable native Linux Docker host."""

import hashlib
import http.client
import json
import os
from pathlib import Path
import re
import secrets
import signal
import socket
import ssl
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET
import zipfile

from native_restore import docker, lines, need, verify_restore

VERSION = "1.1.0"
PORTS = (7030, 5173, 5174)
VOLUMES = ("postgres18-alpine-data", "redis-data", "rustfs-data")


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def package(feed, name, sha):
    path = feed / f"{name}.{VERSION}.nupkg"
    with zipfile.ZipFile(path) as archive:
        meta = ET.fromstring(archive.read(name + ".nuspec"))
        need(
            meta.findtext(".//{*}id") == name
            and meta.findtext(".//{*}version") == VERSION,
            "unexpected package identity",
        )
        need(
            meta.find(".//{*}repository").get("commit") == sha,
            "unexpected package source",
        )
        if name == "GhaylStack.CLI":
            deps = json.loads(
                archive.read("tools/net11.0/any/GhaylStack.CLI.deps.json")
            )
            need(
                f"{name}/{VERSION}" in deps["libraries"],
                "stale CLI dependency metadata",
            )
    print(path.name, digest(path))
    return path


def listening(port):
    try:
        with socket.create_connection(("localhost", port), timeout=2):
            return True
    except OSError:
        return False


def request(port, path, tls, body=None, headers=None):
    # Direct loopback only. Never follow a redirect with synthetic credentials.
    conn = (
        http.client.HTTPSConnection("localhost", port, context=tls, timeout=12)
        if port == 7030
        else http.client.HTTPConnection("localhost", port, timeout=12)
    )
    try:
        conn.request("POST" if body else "GET", path, body=body, headers=headers or {})
        response = conn.getresponse()
        return response.status, response.read()
    finally:
        conn.close()


def ready(proc, tls, ports=PORTS):
    deadline = time.monotonic() + 1800
    previous = None
    while time.monotonic() < deadline:
        need(proc.poll() is None, "g run exited before readiness")
        result = {}
        for port in ports:
            try:
                result[port], body = request(
                    port, "/health/ready" if port == 7030 else "/login", tls
                )
                if (
                    port != 7030
                    and result[port] == 200
                    and b"<html" not in body.lower()
                ):
                    result[port] = "unexpected content"
            except (OSError, http.client.HTTPException) as exc:
                result[port] = type(exc).__name__
        if previous != result:
            print("Loopback readiness", result)
            previous = result
        if all(status == 200 for status in result.values()):
            return
        time.sleep(5)
    raise RuntimeError("readiness timeout")


def demo_password(app):
    host = (app / "src/Host/Trial.One.AppHost/AppHost.cs").read_text()
    return re.search(r'"Seed__DemoPassword", "([^"]+)"', host).group(1)


def sign_in(app, tls):
    password = demo_password(app)
    for tenant, client in [("root", "admin"), ("acme", "dashboard")]:
        status, body = request(
            7030,
            "/api/v1/identity/token/issue",
            tls,
            json.dumps({"email": f"admin@{tenant}.com", "password": password}),
            {"Content-Type": "application/json", "tenant": tenant, "x-ghayl-app": client},
        )
        need(
            status == 200 and json.loads(body).get("accessToken"),
            f"{client} sign-in failed ({status})",
        )
        print(client, "synthetic API sign-in HTTP 200")


def stop(proc):
    need(proc.poll() is None, "launcher exited unexpectedly")
    os.killpg(proc.pid, signal.SIGINT)
    try:
        code = proc.wait(timeout=90)
    except subprocess.TimeoutExpired:
        os.killpg(proc.pid, signal.SIGKILL)
        proc.wait()
        raise RuntimeError("launcher shutdown timed out") from None
    print("g run SIGINT exit", code)
    need(code in (0, 130, -signal.SIGINT), "unexpected launcher exit")


def pause_metadata(entry):
    # Reading the existing marker avoids starting Podman to diagnose a Docker job.
    runtime = Path(os.getenv("XDG_RUNTIME_DIR") or f"/run/user/{os.getuid()}")
    marker = runtime / "libpod/tmp/pause.pid"
    result = {}
    try:
        result["libpod_pause_pid_match"] = marker.read_text().strip() == entry.name
    except OSError:
        result["libpod_pause_pid_match"] = None
    try:
        result["pause_mode"] = b"-P" in (entry / "cmdline").read_bytes().split(b"\0")
    except OSError:
        result["pause_mode"] = None
    return result


def processes(session, app):
    """Report only process metadata. Never emit arguments, environment or raw paths."""
    found = []
    for entry in Path("/proc").glob("[0-9]*"):
        try:
            if entry.stat().st_uid != os.getuid():
                continue
            fields = (entry / "stat").read_text().rsplit(")", 1)[1].split()
            same_session = int(fields[3]) == session
            in_tree = (entry / "cwd").resolve().is_relative_to(app)
            if not (same_session or in_tree):
                continue
            executable = (entry / "exe").resolve()
            name = (entry / "comm").read_text().strip()
            children = set()
            for task in (entry / "task").glob("*/children"):
                children.update(task.read_text().split())
            found.append(
                {
                    "pid": int(entry.name),
                    "parent": int(fields[1]),
                    "state": fields[0],
                    "session": int(fields[3]),
                    "same_session": same_session,
                    "generated_cwd": in_tree,
                    "name": name
                    if re.fullmatch(r"[a-zA-Z0-9._-]{1,16}", name)
                    else "other",
                    "nuget_tool": ".nuget" in executable.parts,
                    "system_tool": executable.is_relative_to("/usr"),
                    "children": len(children),
                    **(pause_metadata(entry) if name == "catatonit" else {}),
                }
            )
        except OSError:
            continue
    return sorted(found, key=lambda p: p["pid"])


def resources(session, app, baseline):
    current = lines(
        "ps", "-a", "--no-trunc", "--format", "{{.ID}} {{.State}} {{.Names}}"
    )
    containers = []
    for row in current:
        cid, state, name = row.split()
        if cid not in baseline:
            kind = name.split("-", 1)[0]
            containers.append(
                (
                    cid[:12],
                    state,
                    kind
                    if kind
                    in {"postgres", "redis", "rustfs", "mailpit", "buildx_buildkit"}
                    else "other",
                )
            )
    return {
        "processes": processes(session, app),
        "containers": sorted(containers),
        "listeners": [
            p for p in (*PORTS, 5030, 15888, 15036, 4317, 23045, 22203) if listening(p)
        ],
    }


def verify_shutdown(session, app, baseline):
    deadline = time.monotonic() + 120
    previous = None
    while True:
        current = resources(session, app, baseline)
        if current != previous:
            print("Shutdown inventory", current)
            previous = current
        if (
            not current["containers"]
            and not current["listeners"]
            and all(p["state"] == "Z" for p in current["processes"])
        ):
            return
        need(
            time.monotonic() < deadline,
            "session processes, containers or listeners remain",
        )
        time.sleep(2)


def exercise(root, app, g, env, tls, backend_probe=None):
    prefix = "r3s01-" + secrets.token_hex(5)
    label = "ghayl.native=" + prefix
    volumes = {prefix + "-" + suffix for suffix in VOLUMES}
    session = None
    baseline = set(lines("ps", "-aq", "--no-trunc"))
    need(not any(map(listening, PORTS)), "loopback port occupied")
    need(volumes.isdisjoint(lines("volume", "ls", "-q")), "volume collision")
    try:
        for volume in volumes:
            docker("volume", "create", "--label", label, volume)
        env.update(
            LocalResources__Prefix=prefix,
            LocalResources__Lifetime="Session",
            MSBUILDDISABLENODEREUSE="1",
            UseSharedCompilation="false",
        )
        with (root / "private.log").open("ab") as log:
            proc = subprocess.Popen(
                [g, "run", app],
                cwd=app,
                env=env,
                start_new_session=True,
                stdout=log,
                stderr=subprocess.STDOUT,
            )
            session = proc.pid
            try:
                if backend_probe is None:
                    ready(proc, tls)
                    sign_in(app, tls)
                    verify_restore(prefix)
                else:
                    ready(proc, tls, (7030,))
                    backend_probe(app, tls)
                print("Before SIGINT", resources(session, app, baseline))
            finally:
                stop(proc)
    finally:
        verify_shutdown(session, app, baseline)
        owned = set(lines("volume", "ls", "-q", "--filter", "label=" + label))
        for volume in volumes & owned:
            docker("volume", "rm", volume)
        need(volumes.isdisjoint(lines("volume", "ls", "-q")), "session volumes remain")
        print("Verified scoped shutdown, listeners, containers and volume cleanup")


def run(root, feed, sha, backend_probe=None):
    cli = package(feed, "GhaylStack.CLI", sha)
    template = package(feed, "GhaylStack.NET.StarterKit", sha)
    app = root / "Test App"
    g = root / "bin/g"
    env = dict(
        os.environ, DOTNET_CLI_HOME=str(root / "profile"), GHAYL_NO_UPDATE_CHECK="1"
    )
    isolated = dict(
        env,
        NUGET_PACKAGES=str(root / "packages"),
        NUGET_HTTP_CACHE_PATH=str(root / "http"),
    )
    # Restrict only candidate installation to the local feed. Generated projects restore
    # their ordinary dependencies separately, outside the installation directory.
    install = root / "install"
    install.mkdir()
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="candidate", value=str(feed))
    ET.ElementTree(config).write(install / "NuGet.Config")

    def command(*argv, cwd=install, local=False):
        print("Running", Path(argv[0]).name, argv[1])
        with (root / "private.log").open("ab") as log:
            subprocess.run(
                argv,
                cwd=cwd,
                env=isolated if local else env,
                check=True,
                stdout=log,
                stderr=subprocess.STDOUT,
                timeout=900,
            )

    command(
        "dotnet",
        "tool",
        "install",
        "GhaylStack.CLI",
        "--version",
        VERSION,
        "--configfile",
        "NuGet.Config",
        "--no-cache",
        "--tool-path",
        g.parent,
        local=True,
    )
    command("dotnet", "new", "install", template, local=True)
    for artifact in (cli, template):
        need(
            any(
                p.name.lower() == artifact.name.lower()
                and digest(p) == digest(artifact)
                for p in root.rglob("*.nupkg")
            ),
            "installed package digest mismatch",
        )
    options = () if backend_probe is None else ("--no-frontend",)
    command(
        g, "new", "Trial.One", "-o", app, "--skip-install", "--git", "false",
        *options, local=True,
    )
    command(g, "run", "--dry-run", cwd=app)
    if backend_probe is None:
        for client in ("admin", "dashboard"):
            command("npm", "ci", "--prefix", "clients/" + client, cwd=app)

    cert = root / "localhost.crt"
    command(
        "dotnet",
        "dev-certs",
        "https",
        "--export-path",
        cert,
        "--format",
        "PEM",
        cwd=app,
    )
    command("dotnet", "dev-certs", "https", "--check", cwd=app)
    env["NODE_EXTRA_CA_CERTS"] = str(cert)
    exercise(root, app, g, env, ssl.create_default_context(cafile=str(cert)), backend_probe)


if __name__ == "__main__":
    os.umask(0o077)
    signal.signal(signal.SIGTERM, lambda *_: sys.exit(143))
    with tempfile.TemporaryDirectory(
        prefix="native-", dir=os.getenv("RUNNER_TEMP")
    ) as work:
        root = Path(work)
        try:
            run(root, Path(sys.argv[1]).resolve(), sys.argv[2])
        except Exception as exc:
            # Raw service output may contain dashboard credentials or connection strings.
            print(
                "Failure",
                type(exc).__name__,
                str(exc) if isinstance(exc, RuntimeError) else "",
            )
            log = root / "private.log"
            if log.exists():
                codes = re.findall(
                    rb"\b(?:NU|MSB|NETSDK|CS|CA|TS)\d{3,5}\b", log.read_bytes()
                )
                print("Build diagnostic codes", sorted(set(codes))[:30])
            sys.exit(1)
        print("PASS native Linux Engine acceptance", sys.argv[2])
