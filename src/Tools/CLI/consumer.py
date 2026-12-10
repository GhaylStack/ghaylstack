"""Exercise a packed CLI and template in a fresh, local-only consumer environment."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import socket
import subprocess
import tempfile
from xml.etree import ElementTree as ET
from zipfile import ZipFile


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def package(feed, name, version):
    path = feed / f"{name}.{version}.nupkg"
    with ZipFile(path) as archive:
        manifest = ET.fromstring(archive.read(f"{name}.nuspec"))
        for field, expected in (("id", name), ("version", version)):
            require(manifest.findtext(f".//{{*}}{field}") == expected, f"Unexpected {field} in {path}")
    print(f"SHA256 {digest(path)}  {path}", flush=True)
    return path


def test(feed, version, root, build_generated=False):
    cli = package(feed, "GhaylStack.CLI", version)
    template = package(feed, "GhaylStack.NET.StarterKit", version)
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="candidate", value=str(feed))
    ET.ElementTree(config).write(root / "NuGet.Config", encoding="utf-8")
    env = dict(os.environ, DOTNET_CLI_HOME=str(root / "home"), NUGET_PACKAGES=str(root / "packages"),
               NUGET_HTTP_CACHE_PATH=str(root / "http"), DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true", DOTNET_CLI_UI_LANGUAGE="en",
               DOTNET_GENERATE_ASPNET_CERTIFICATE="false", GHAYL_NO_UPDATE_CHECK="1")
    env.update(GIT_CONFIG_GLOBAL=os.devnull, GIT_CONFIG_NOSYSTEM="1",
               GIT_AUTHOR_NAME="Consumer", GIT_AUTHOR_EMAIL="consumer@example.invalid",
               GIT_COMMITTER_NAME="Consumer", GIT_COMMITTER_EMAIL="consumer@example.invalid")
    g = root / "bin" / ("g.exe" if os.name == "nt" else "g")

    def run(*args, cwd=root, failure=False, contains=None):
        result = subprocess.run(args, cwd=cwd, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                text=True, encoding="utf-8", errors="replace", timeout=600)
        print(*args, f"-> {result.returncode}", flush=True)
        require((result.returncode != 0) == failure, result.stdout)
        if contains:
            require(contains in result.stdout, result.stdout)
        require("Installing GhaylStack.NET.StarterKit@" not in result.stdout, "Unexpected template fallback")
        return result.stdout

    run("dotnet", "tool", "install", "GhaylStack.CLI", "--version", version, "--tool-path", g.parent,
        "--configfile", root / "NuGet.Config", "--no-cache")
    run(g, "--version", contains=version)
    run("dotnet", "new", "install", template)
    run("dotnet", "new", "uninstall", contains=version)
    # Verify the package actually copied into each isolated store.
    for artifact in (cli, template):
        copies = [p for p in root.rglob("*.nupkg") if p.name.lower() == artifact.name.lower()]
        require(any(digest(p) == digest(artifact) for p in copies), f"Missing installed bytes for {artifact.name}")

    run(g, "new", "Preview", "--dry-run")
    require(not (root / "Preview").exists(), "Dry run created output")
    run(g, "new", "Invalid Name", failure=True)
    run(g, "run", "missing", "--dry-run", failure=True, contains="does not exist")
    run(g, "run", "--dry-run", failure=True, contains="Not a generated")
    keys = []
    apphost_ids = set()
    inventories = {}
    for name, folder, aspire, web, mobile in [
        ("Trial.One", "Custom folder", True, True, False),
        ("Trial.Two", "Second", True, True, True),
        ("Service", "Service", True, False, False),
        ("Minimal", "Minimal", False, False, False),
        ("External", "External", False, True, False),
    ]:
        app = root / folder
        flags = ([] if aspire else ["--no-aspire"]) + ([] if web else ["--no-frontend"])
        if mobile:
            flags.append("--mobile")
        if name != "Trial.One":
            flags.extend(["--git", "false"])
        run(g, "new", name, "-o", folder, "--skip-install", *flags)
        files = {p.relative_to(app).as_posix() for p in app.rglob("*") if p.is_file() and ".git" not in p.parts}
        inventories[name] = files
        for required in (f"src/{name}.slnx", "LICENSE", "NOTICE", "START-HERE.md", "deploy/docker/.env"):
            require(required in files, f"{name} missing {required}")
        for prefix, expected in [(f"src/Host/{name}.AppHost/", aspire), ("clients/admin/", web),
                                 ("clients/dashboard/", web), ("clients/mobile/", mobile)]:
            require(any(p.startswith(prefix) for p in files) == expected, f"{name} unexpected {prefix} inventory")
        settings = f"src/Host/{name}.Api/appsettings.Development.json"
        local = f"src/Host/{name}.Api/appsettings.Development.local.json"
        key = json.loads((app / local).read_text(encoding="utf-8"))["JwtOptions"]["SigningKey"]
        require(len(key) >= 48 and key not in keys and key not in (app / settings).read_text(encoding="utf-8-sig"),
                "Expected unique signing key outside tracked settings")
        keys.append(key)
        private = {local, "deploy/docker/.env"}
        if os.name != "nt":
            require(all((app / p).stat().st_mode & 0o077 == 0 for p in private), "Private file permissions")
        if name == "Trial.One":
            ignored = set(run("git", "check-ignore", *sorted(private), cwd=app).splitlines())
            require(ignored == private, "Generated materials must stay ignored")
            for command in (["ls-files"], ["ls-tree", "-r", "--name-only", "HEAD"]):
                tracked = set(run("git", *command, cwd=app).splitlines())
                require(settings in tracked and tracked.isdisjoint(private), "Unsafe generated Git index or commit")
        if aspire:
            project = app / f"src/Host/{name}.AppHost/{name}.AppHost.csproj"
            secrets_id = ET.parse(project).findtext(".//UserSecretsId", "").strip().casefold()
            require(secrets_id and secrets_id not in apphost_ids, "Expected a distinct AppHost UserSecretsId")
            apphost_ids.add(secrets_id)
        expected = "run-local.ps1" if aspire and os.name == "nt" else name + (".AppHost.csproj" if aspire else ".Api.csproj")
        run(g, "run", folder, "--dry-run", contains=expected)
        run(g, "run", "--dry-run", cwd=app, contains=expected)
        print(f"{name}: {len(files)} files", flush=True)

    def normalized(name):
        return {re.sub(r"trial[._-]?(one|two)", "trial", p.lower())
                for p in inventories[name] if not p.startswith("clients/mobile/")}

    require(normalized("Trial.One") == normalized("Trial.Two"), "Default inventories differ outside mobile")

    if build_generated:
        app = root / "Custom folder"
        solution = app / "src/Trial.One.slnx"
        # A build server can keep task DLLs open after the isolated Windows consumer exits.
        run("dotnet", "restore", solution, "--source", "https://api.nuget.org/v3/index.json",
            "--disable-build-servers", "-warnaserror", cwd=app)
        run("dotnet", "build", solution, "-c", "Release", "--no-restore", "--disable-build-servers",
            "-p:UseSharedCompilation=false", "-warnaserror", cwd=app)
    run(g, "new", "Trial.One", "-o", "Custom folder", failure=True, contains="not empty")
    app = root / "Custom folder"
    extra = app / "src/Host/Extra.AppHost"
    extra.mkdir()
    run(g, "run", app, "--dry-run", failure=True, contains="ambiguous AppHost")
    extra.rmdir()
    profile = app / "src/Host/Trial.One.AppHost/Properties/launchSettings.json"
    settings = json.loads(profile.read_text(encoding="utf-8-sig"))
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        listener.listen()
        port = listener.getsockname()[1]
        settings["profiles"]["https"]["applicationUrl"] = f"https://localhost:{port}"
        profile.write_text(json.dumps(settings), encoding="utf-8")
        output = run(g, "run", app, failure=True, contains=f"Port {port} is occupied")
        require(str(os.getpid()) in output, "Listener PID missing")
        require(listener.getsockopt(socket.SOL_SOCKET, socket.SO_ACCEPTCONN), "Listener interrupted")
        print(f"Port {port} identified live PID {os.getpid()}", flush=True)
    if os.name == "nt":
        # Real launcher, unreachable local Docker endpoint. No certificate or service changes.
        env.pop("DOCKER_CONTEXT", None)
        system32 = Path(os.environ["SystemRoot"]) / "System32"
        powershell = system32 / "WindowsPowerShell/v1.0/powershell.exe"
        # Reserve a loopback port without listening. Missing named pipes can retry for minutes.
        with socket.socket() as unavailable:
            unavailable.bind(("127.0.0.1", 0))
            env["DOCKER_HOST"] = f"tcp://127.0.0.1:{unavailable.getsockname()[1]}"
            run(powershell, "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", app / "run-local.ps1",
                "-CheckOnly", failure=True, contains="Cannot reach Docker")
        env["PATH"] = str(system32)
        run(powershell, "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", app / "run-local.ps1",
            "-CheckOnly", failure=True, contains="dotnet.exe was not found")
    print("PASS local package installation, scaffold variants, project selection and live port collision")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("feed", type=Path)
    parser.add_argument("version")
    parser.add_argument("--build-generated", action="store_true",
                        help="Audit restore and compile the default generated solution")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="g-test-") as directory:
        test(args.feed.resolve(), args.version, Path(directory), args.build_generated)
