"""Isolated CLI acceptance.

Supply a built apphost, an empty scratch parent and a local package cache.
Fixture compilation uses the public NuGet advisory source. Invocations run
against isolated test tools. Test real template packages separately.
"""
from __future__ import annotations

import argparse
import base64
import json
import os
from pathlib import Path
import shutil
import stat
import subprocess
from tempfile import TemporaryDirectory


HERE = Path(__file__).resolve().parent
WIN = os.name == "nt"
SUFFIX = ".exe" if WIN else ""
LOCAL = "appsettings.Development.local.json"
STARTER = "GhaylStack.NET.StarterKit"


def check(value, context):
    if not value:
        raise AssertionError(context)


def executable(program):
    found = shutil.which(program)
    check(found, f"Missing test prerequisite {program}")
    return Path(found).resolve()


def execute(arguments, cwd, environment, stdin=""):
    return subprocess.run(
        arguments, cwd=cwd, env=environment, input=stdin, text=True, encoding="utf-8",
        capture_output=True, timeout=60, check=False,
    )


def build_tools(root, cache, sdk, env):
    folder = root / "fixture"
    out = root / "tool bin"
    folder.mkdir()
    out.mkdir()
    (folder / "Directory.Build.props").write_text("<Project/>", encoding="utf-8")
    (folder / "Directory.Packages.props").write_text("<Project/>", encoding="utf-8")
    (folder / "Fixture.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
        '<TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType>'
        '<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>'
        '</PropertyGroup></Project>', encoding="utf-8",
    )
    (folder / "NuGet.Config").write_text(
        '<configuration><packageSources><clear/></packageSources>'
        '<auditSources><clear/><add key="NuGetAudit" value="https://api.nuget.org/v3/index.json"/>'
        '</auditSources></configuration>', encoding="utf-8")
    shutil.copyfile(HERE / "ProbeTool.cs", folder / "Program.cs")
    result = execute(
        [sdk, "build", "Fixture.csproj", "-c", "Release", "-m:1", "--source", cache,
         "-o", out, "-p:RestoreConfigFile=" + str(folder / "NuGet.Config"),
         "-p:NuGetAudit=true", "-p:NuGetAuditMode=all", "-p:NuGetAuditLevel=low",
         "-p:UseSharedCompilation=false", "-warnaserror"],
        folder, env,
    )
    if result.returncode != 0:
        raise RuntimeError("Test fixture build failed.\n" + result.stdout + result.stderr)
    for command in ("dotnet", "docker", "npm"):
        shutil.copy2(out / ("Fixture" + SUFFIX), out / (command + SUFFIX))
    return out


def prepare(root, cache, git):
    sdk = executable("dotnet")
    home = root / "home"
    home.mkdir()
    env = {
        key: os.environ[key] for key in ("SystemRoot", "WINDIR", "ProgramFiles", "ProgramFiles(x86)",
            "ComSpec", "PATHEXT", "PROCESSOR_ARCHITECTURE", "LANG") if key in os.environ
    }
    env.update(
        HOME=str(home), USERPROFILE=str(home), APPDATA=str(home), LOCALAPPDATA=str(home),
        PROGRAMDATA=str(home), TMPDIR=str(root), TMP=str(root), TEMP=str(root),
        DOTNET_ROOT=str(sdk.parent), DOTNET_CLI_HOME=str(home), DOTNET_NOLOGO="1",
        DOTNET_GENERATE_ASPNET_CERTIFICATE="false", DOTNET_CLI_TELEMETRY_OPTOUT="1",
        DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true", NUGET_PACKAGES=str(cache),
        MSBUILDDISABLENODEREUSE="1", PATH=str(sdk.parent), GHAYL_NO_UPDATE_CHECK="1",
        GIT_AUTHOR_NAME="CLI acceptance", GIT_COMMITTER_NAME="CLI acceptance",
        GIT_AUTHOR_EMAIL="cli@example.invalid", GIT_COMMITTER_EMAIL="cli@example.invalid",
        GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=str(home / "git-config"),
        GIT_TERMINAL_PROMPT="0", NO_COLOR="1",
    )
    tools = build_tools(root, cache, sdk, env)
    env["PATH"] = os.pathsep.join([str(tools), str(git.parent)])
    check((tools / ("dotnet" + SUFFIX)).is_file(), "Offline test tool is missing")
    return env


def private_values(folder, name, transcript):
    api = folder / "src" / "Host" / (name + ".Api")
    file = api / LOCAL
    docker = folder / "deploy/docker/.env"
    signing = json.loads(file.read_text())["JwtOptions"]["SigningKey"]
    check(len(base64.b64decode(signing, validate=True)) == 48, "Invalid signing key size")
    check((api / "appsettings.Development.json").read_text() == "{}", "Tracked settings changed")
    if not WIN:
        for entry in (file, docker):
            check(stat.S_IMODE(entry.stat().st_mode) == 0o600, "Private mode")
    content = docker.read_text()
    check("# keep\nUNRELATED=x=y\n" in content and " # sample" in content, "Example lost content")
    pairs = dict(line.partition(" #")[0].split("=", 1) for line in content.splitlines()
                 if not line.startswith("#") and "=" in line)
    for item, expected in {
        "HANGFIRE_USERNAME": "admin", "RUSTFS_ACCESS_KEY": "rustfsadmin",
        "GHAYL_API_URL": "http://localhost:8080", "GHAYL_ADMIN_URL": "http://localhost:8081",
        "GHAYL_DASHBOARD_URL": "http://localhost:8082", "GHAYL_S3_PUBLIC_URL": "http://localhost:9000",
    }.items():
        check(pairs.get(item) == expected, f"Incorrect {item}")
    values = {signing}
    for item, length in {
        "JWT_SIGNING_KEY": 48, "SEED_ADMIN_PASSWORD": 20, "HANGFIRE_PASSWORD": 20,
        "POSTGRES_PASSWORD": 24, "REDIS_PASSWORD": 24, "RUSTFS_SECRET_KEY": 24,
    }.items():
        v = pairs[item]
        check(len(v) == length and any(c.islower() for c in v) and any(c.isupper() for c in v)
              and any(c.isdigit() for c in v) and any(not c.isalnum() for c in v), f"Entropy shape {item}")
        values.add(v)
    check(len(values) == 7 and not any(v in transcript for v in values), "Private output or value reuse")
    return values


def suite(cli, root, env, git):
    runs = 0
    version = ""
    name = "Orbit.Shop"

    def run(*args, code=0, scenario="normal", stdin="", cwd=root, extra=None):
        nonlocal runs
        runs += 1
        local = dict(env, CASE_NAME=scenario, CASE_ROOT=str(root), CASE_VERSION=version)
        local.update(extra or {})
        trace = root / "trace.jsonl"
        offset = trace.stat().st_size if trace.exists() else 0
        result = execute([cli, *args], cwd, local, stdin)
        check(result.returncode == code, f"{runs}: {scenario} {args} expected exit {code}, got {result.returncode}")
        calls = [json.loads(line) for line in trace.read_bytes()[offset:].splitlines()] if trace.exists() else []
        return result.stdout + result.stderr, calls

    version = run("--version")[0].strip()
    check(version and "+" not in version, "Informational version")
    help_text, _ = run("--help")
    for command in ("new", "run", "info", "doctor", "update"):
        check(command in help_text and not run(command, "--help")[1], "Command help")
    output = root / "spaced [green] العربية"
    text, calls = run("new", name, "--mobile", "-o", output, "--git", "false", "--dry-run")
    check(not calls and not output.exists() and str(output) in text and "Git: false" in text, "Dry-run writes")
    text, calls = run("new", "--dry-run", stdin="class\nOrbit.Shop\nn\ny\n")
    check(not calls and "Aspire: false" in text and "Frontend: true" in text, "Interactive prompts")
    for invalid in ("A" * 129, "5x", "my shop", "dir/name", "A..B", "A.", "struct",
                    "NUL", "lpt9", "Com2", "GHaylstack", "system", "nuGET", "غ"):
        check(not run("new", invalid, "--dry-run", code=1)[1], "Name validation")
    for valid in ("A" * 128, "Orbit.A_Reef-01", "Class", "COM0", "LPT10"):
        check(not run("new", valid, "--dry-run")[1], "Valid name rejected")
    for flags in (("--git", "maybe"), ("--git",), ("--non-interactive",),
                  (name, "--unknown"), (name, "--", "--dry-run"), (name, "--dry-run", "false"),
                  (name, "--dry-run=false"), (name, "--dry-run:false"), (name, "-o", "--mobile"),
                  (name, "--output"), (name, "extra")):
        check(not run("new", *flags, code=1)[1], "Invalid flag reached a tool")
    occupied = root / "used"
    occupied.mkdir()
    file = occupied / "kept"
    file.write_text("retained")
    text, calls = run("new", name, "-o", occupied, code=1)
    check("not empty" in text and "--output" in text and not calls, "Occupied folder")
    check(not run("new", name, "-o", file, code=1)[1] and file.read_text() == "retained", "File clobber")
    check("does not exist" in run("run", output, "--dry-run", code=1)[0], "Missing root")
    check("Not a generated" in run("run", occupied, "--dry-run", code=1)[0], "Non-project")

    text, calls = run("new", name, "-o", output, "--mobile", "--git", "false", scenario="mount")
    check([c["tool"] for c in calls] == ["dotnet", "dotnet", "npm", "npm"], "Local mount and npm tools")
    check(calls[0]["args"] == ["new", "uninstall"], "Destructive template operation")
    check(calls[1]["args"] == ["new", "ghaylstack", "-n", name, "-o", str(output),
          "--aspire", "true", "--frontend", "true", "--skipRestore", "true", "--mobile", "true"],
          "Scaffold arguments")
    check(not (output / ".git").exists() and "EXPO_PUBLIC_API_URL" in text, "Git opt-out and mobile")
    for call, client in zip(calls[2:], ("admin", "dashboard")):
        check(call["args"] == ["ci", "--no-audit", "--no-fund"] and
              Path(call["cwd"]) == output / "clients" / client, "Web installation")
    first = private_values(output, name, text)
    api = output / "src/Host" / (name + ".Api")
    apphost = output / "src/Host" / (name + ".AppHost")
    for folder, port in ((api, 7030), (apphost, 15888)):
        profile = folder / "Properties/launchSettings.json"
        profile.parent.mkdir()
        profile.write_text('{"profiles":{"https":{"applicationUrl":"http://localhost:5030;https://localhost:'
                           + str(port) + '","environmentVariables":{"ASPIRE_OTLP_ENDPOINT_URL":'
                           '"https://localhost:8443","OTHER_URL":"http://localhost:9999",},/* comment */},},}')
    tools = Path(env["PATH"].split(os.pathsep)[0])
    metadata = execute([tools / ("Fixture" + SUFFIX), "contracts", cli.with_suffix(".dll") if WIN
                        else Path(str(cli) + ".dll"), output], root, env)
    check(metadata.returncode == 0, f"Version, port or cancellation contract failure {metadata.returncode}")
    for location, args in ((root, [output]), (root, [output.name]), (output, [])):
        text, calls = run("run", *args, "--dry-run", cwd=location)
        check(not calls and f"Project: {output}\n" in text and f'Start: dotnet run --project "{apphost}' in text,
              "Absolute, relative and current launch selection")
    (output / "run-local.ps1").write_text("# fixture only")
    text, calls = run("run", output, "--dry-run")
    check(not calls and (("powershell.exe -NoProfile" in text) == WIN), "Launcher selection")
    (output / "src/Host/Extra.AppHost").mkdir()
    check("ambiguous AppHost" in run("run", output, "--dry-run", code=1)[0], "Extra AppHost")
    (output / "src/Other.slnx").touch()
    check(not run("run", output, "--dry-run", code=1)[1], "Extra solution")

    backend = root / "api only"
    backend.mkdir()
    redirect = root / "other"
    redirect.mkdir()
    text, calls = run("new", name, "--output", backend, "--no-aspire", "--no-frontend", "--mobile",
                      extra={"GIT_DIR": str(redirect), "GIT_WORK_TREE": str(redirect)})
    check(not list(redirect.iterdir()), "Git escaped the generated project")
    check(not first.intersection(private_values(backend, name, text)), "Reused private keys")
    check(len(calls) == 2 and not (backend / "clients/admin").exists(), "Mobile without web")
    check((backend / ".git").is_dir(), "Default Git repository missing")
    for message in ("Git initialization failed", "could not verify the exclusion", "could not stage",
                    "initial commit failed", "Missing src/Host", "existing Git repository"):
        check(message not in text, "Unexpected application warning: " + message)
    for query in (["ls-files"], ["ls-tree", "-r", "--name-only", "HEAD"]):
        inspect = execute([git, *query], backend, env)
        check(inspect.returncode == 0, f"Cannot inspect {query[0]}: {inspect.returncode}")
        check(LOCAL not in inspect.stdout and "deploy/docker/.env\n" not in inspect.stdout, "Private Git path")
        check("appsettings.Development.json" in inspect.stdout, f"Missing public settings in {query[0]}")
    check(execute([git, "branch", "--show-current"], backend, env).stdout.strip() == "main", "Initial branch")
    check(execute([git, "remote"], backend, env).stdout == "", "Unexpected remote")
    text, calls = run("run", backend, code=42, scenario="pipes")
    check(len(calls) == 1 and Path(calls[0]["cwd"]) == backend and "stderr: [test] stderr" in text
          and "[test] stdout" in text and "external services" in text, "Child output or exit")
    launch = backend / "src/Host" / (name + ".Api") / "Properties/launchSettings.json"
    launch.parent.mkdir()
    launch.write_text('{"profiles":{"https":{"applicationUrl":"http://localhost:0",/*comment*/},},}')
    run("run", backend, code=42)
    launch.write_text('{"profiles":')
    check(not run("run", backend, code=1)[1], "Malformed launch profile should prevent start")
    check(not run("run", backend, "--dry-run")[1], "Dry-run probed launch profiles")
    check(not run("run", backend, "--unknown", code=1)[1], "Unexpected run option")

    for case in ("unsafe-git", "unsafe-docker", "no-solution", "generator-error", "template-error", "missing", "false-mount"):
        folder = root / case
        text, calls = run("new", name, "-o", folder, code=1, scenario=case)
        check(not list(folder.rglob(LOCAL)) and not (folder / "deploy/docker/.env").exists() and
              not (folder / ".git").exists() and all(call["tool"] != "npm" for call in calls), case)
        if case == "generator-error":
            check("Generator [error]" in text, "Generator diagnostics")
        if case in ("missing", "template-error", "false-mount"):
            check(f"dotnet new install {STARTER}@{version}" in text, "Template install guidance")
    for case in ("existing", "no-env", "npm-error", "upgrade"):
        folder = root / case
        flags = [] if case == "npm-error" else ["--skip-install"]
        text, calls = run("new", name, "-o", folder, "--git", "false", *flags, scenario=case)
        if case == "existing":
            check(next(folder.rglob(LOCAL)).read_text() == "{}" and
                  (folder / "deploy/docker/.env").read_text() == "# keep", "Overwrote private files")
        if case == "upgrade":
            check(calls[1]["args"] == ["new", "install", f"{STARTER}@{version}"] and
                  calls[2]["args"] == ["new", "uninstall"], "Upgrade was not rechecked")
        if case == "no-env":
            check("docker compose" not in text, "Unexpected Docker directions")
        if case == "npm-error":
            check("Warning" in text and len(calls) == 4, "One failed npm operation should not skip its peer")
        else:
            check(all(call["tool"] != "npm" for call in calls) and "npm ci" in text, "Skipped install")
    for kind, flags, aspire, web in (
        ("full", [], True, True), ("aspire", ["--no-frontend"], True, False),
        ("backend", ["--no-aspire", "--no-frontend"], False, False),
        ("external", ["--no-aspire"], False, True),
    ):
        folder = root / kind
        text, calls = run("new", name, "-o", folder, "--git=false", "--skip-install", *flags)
        check(not (folder / "clients/mobile").exists() and "--mobile" not in calls[1]["args"], kind)
        check((folder / "src/Host" / (name + ".AppHost")).exists() == aspire, kind)
        check(all((folder / "clients" / app).exists() == web for app in ("admin", "dashboard")), kind)
        check(not (folder / ".git").exists() and len(calls) == 2, kind)
        if web and not aspire:
            check("5173" in text and "5174" in text, "Standalone web instructions")
    if WIN:
        shims = root / "npm shim"
        shims.mkdir()
        (shims / "npm.cmd").write_text(r'@"%~dp0..\tool bin\npm.exe" %*' + "\n", encoding="ascii")
        text, calls = run("new", name, "-o", root / "with shim", "--git", "false",
                          extra={"PATH": str(shims) + os.pathsep + env["PATH"]})
        check([c["tool"] for c in calls] == ["dotnet", "dotnet", "npm", "npm"] and "Warning" not in text,
              "Windows npm.cmd support")
    isolated = root / "dotnet-only"
    isolated.mkdir()
    for asset in ("dotnet" + SUFFIX, "Fixture.dll", "Fixture.runtimeconfig.json", "Fixture.deps.json"):
        shutil.copy2(tools / asset, isolated / asset)
    text, calls = run("new", name, "-o", root / "no optional tools", extra={"PATH": str(isolated)})
    check("npm ci" in text and "Git initialization failed" in text and "Created " in text,
          "Missing optional dependencies should allow manual recovery")
    for case in ("normal", "old-sdk", "engine-down", "windows", "missing"):
        required_failure = case in {"old-sdk", "engine-down", "windows"}
        text, calls = run("doctor", scenario=case, code=int(required_failure))
        check("Docker Engine" in text and "15888" in text and (("FAIL" in text) == required_failure), case)
    text, calls = run("doctor", extra={"PATH": str(root / "none")}, code=1)
    check(not calls and "FAIL" in text and "WARN" in text, "Unavailable SDK, Docker and Git")
    for case in ("normal", "tool-error", "template-error"):
        text, calls = run("update", scenario=case, code=int(case != "normal"))
        check([c["args"] for c in calls] == [["tool", "update", "-g", "GhaylStack.CLI"],
                                            ["new", "install", STARTER]], "Independent update attempts")
    print(f"PASS {runs} isolated CLI invocations using {version}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apphost", required=True, type=Path)
    parser.add_argument("--scratch", required=True, type=Path)
    parser.add_argument("--cache", required=True, type=Path)
    args = parser.parse_args()
    cli = args.apphost.resolve(strict=True)
    cache = args.cache.resolve(strict=True)
    scratch = args.scratch.resolve(strict=True)
    check(cli.is_file() and cli.stem.lower() == "ghaylstack.cli", "Use a built CLI apphost")
    git = executable("git")
    with TemporaryDirectory(prefix="cli-", dir=scratch) as work:
        folder = Path(work).resolve(strict=True)
        check(folder.parent == scratch and not folder.is_symlink(), "Scratch location")
        suite(cli, folder, prepare(folder, cache, git), git)


if __name__ == "__main__":
    main()
