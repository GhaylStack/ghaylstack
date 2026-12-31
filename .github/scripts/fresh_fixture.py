"""Private fresh-install fixture check for a reviewed public commit. No deployment or release steps."""
from __future__ import annotations

import base64
import concurrent.futures
import http.client
import tarfile
import threading
import io
import shutil
import collections
import contextlib
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import signal
import subprocess
import sys
import tempfile
import time
from xml.etree import ElementTree

# All inputs except the run-specific data are pinned in the reviewed driver.
SUBJECT = "c30a34150b79cc7a2bf878bd472edf4519da7066"
TREE = "cb86afcd526ae58880fa716ed203039491766051"
SOURCE = "https://github.com/GhaylStack/ghaylstack.git"
REF = "refs/heads/codex/qa-private-fixture"
IMAGES = {
    "sdk": "mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d",
    "postgres": "postgres:18.7-alpine@sha256:0115267ab5a509022df9319c77be365cef335adb71556c75f60f5360ee247e71",
    "rustfs": "rustfs/rustfs:1.0.7@sha256:69bd3c4d8d79b74723bfd68c9fbd9085155d4d4b44a5a136d87502f3075cc68c"
}
GROUPS = {
    "main": [
        "src/Tests/Integration.Tests/Integration.Tests.csproj",
        {
            "Integration.Tests.Tests.Isolation.FreshFixtureIsolationTests.Unowned_object_store_locations_are_refused_without_a_request": 6,
            "Integration.Tests.Tests.Isolation.FreshFixtureIsolationTests.Only_the_current_fixture_target_is_accepted": 1,
            "Integration.Tests.Tests.Isolation.FreshFixtureIsolationTests.Storage_configuration_and_the_resolved_provider_use_the_fixture_endpoint": 1,
            "Integration.Tests.Tests.Authentication.TokenGenerationTests.RootLogin_RejectsAlternateApplicationHeaders": 8,
            "Integration.Tests.Tests.Authentication.TokenGenerationTests.Login_rejects_multiple_tenant_fields_before_issuing_credentials": 3,
            "Integration.Tests.Tests.Authentication.TwoFactorAuthTests.Login_RequiresCanonicalClientHintBeforeTwoFactorChallenge": 3,
            "Integration.Tests.Tests.Authorization.RequirePermissionAllOfTests.TwoPermissionEndpoint_Should_Return403_When_UserHoldsOnlyTheFirstPermission": 1,
            "Integration.Tests.Tests.Authorization.RequirePermissionAllOfTests.TwoPermissionEndpoint_Should_Return200_When_UserHoldsBothPermissions": 1,
            "Integration.Tests.Tests.Files.StorageFlowTests.StandaloneDownloadEnforcesRangeHeadPrivacyAndSingleGrantBinding": 1,
            "Integration.Tests.Tests.Files.FileTenantIsolationTests.GetMetadata_Should_Return_File_For_Owning_Tenant_While_Other_Tenant_Gets_404": 1
        }
    ],
    "middleware": [
        "src/Tests/Integration.Middleware.Tests/Integration.Middleware.Tests.csproj",
        {
            "Integration.Middleware.Tests.Tests.FixtureOwnershipTests.BothStorageClientsUseThePrivateMiddlewareFixture": 1,
            "Integration.Middleware.Tests.Tests.FixtureOwnershipTests.DatabaseGuardRejectsMissingAndReconfiguredTargets": 1,
            "Integration.Middleware.Tests.Tests.RateLimitingTests.TokenIssue_Should_NotRateLimit_When_RequestsAreWithinTheAuthLimit": 1,
            "Integration.Middleware.Tests.Tests.RateLimitingTests.TokenIssue_Should_Return429WithRetryAfterAndProblemDetails_When_AuthLimitIsExceeded": 1
        }
    ],
    "tenant_extension": [
        "src/Tests/Integration.Tests/Integration.Tests.csproj",
        {
            "Integration.Tests.Tests.Multitenancy.TenantHeaderOverrideTests.DashboardLogin_UsesCredentialsFromSelectedTenant": 2
        }
    ]
}
TARGETS = """<Project>
  <PropertyGroup Condition="'$(MSBuildProjectName)' == 'Integration.Tests' Or '$(MSBuildProjectName)' == 'Integration.Middleware.Tests'">
    <DefineConstants>$(DefineConstants);GHAYL_SEALED_FIXTURE</DefineConstants>
  </PropertyGroup>
</Project>"""
PINNED = {
    "postgres": {
        "digests": (
            "sha256:0115267ab5a509022df9319c77be365cef335adb71556c75f60f5360ee247e71",
            "sha256:68e33adb18d9962952f00d5e3b8644305e10e375f98dd652bf6ee6a1836314ba",
            "sha256:4ea77c7055dec6a632156aa2cd9f1abaaedeba5f812f104f4e9e1ac37363469b",
        ),
        "environment": {
            "DOCKER_PG_LLVM_DEPS": "llvm21-dev \t\tclang21",
            "GOSU_VERSION": "1.20",
            "LANG": "en_US.utf8",
            "PATH": "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin",
            "PGDATA": "/var/lib/postgresql/18/docker",
            "PG_MAJOR": "18",
            "PG_SHA256": "441dfae4280cae3e0425e5f876f80559fb0731c140f1aae22b3e5a54d0411bfd",
            "PG_VERSION": "18.7",
        },
        "entrypoint": ["docker-entrypoint.sh"],
        "command": ["postgres"],
        "volumes": ["/var/lib/postgresql"],
        "user": "",
    },
    "rustfs": {
        "digests": (
            "sha256:69bd3c4d8d79b74723bfd68c9fbd9085155d4d4b44a5a136d87502f3075cc68c",
            "sha256:d56a18b722567850f35bb11f9767d145809e5a98548d4fd3b20fd77318db8774",
            "sha256:4e6d414b92e62aa96a4a1b7bbe7e2f147f661ea23ffc11b3faef7e2c69a97b2e",
        ),
        "environment": {
            "PATH": "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin",
            "RUSTFS_CONSOLE_CORS_ALLOWED_ORIGINS": "*",
            "RUSTFS_OBS_ENVIRONMENT": "production",
            "RUSTFS_OBS_LOGGER_LEVEL": "warn",
            "RUSTFS_OBS_LOG_DIRECTORY": "/logs",
            "RUSTFS_VOLUMES": "/data",
        },
        "entrypoint": ["/etc/rustfs/entrypoint.sh"],
        "command": ["rustfs"],
        "volumes": ["/data"],
        "user": "rustfs",
    },
    "sdk": {
        "digests": (
            "sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d",
            "sha256:332230a1663d9c7923d8d882c5e8829be99788abc75bd79bb1ef8ecfa1a2e1f7",
            "sha256:24cf30032009d45ae37dd79ccc208808d2e05ede2bd59f1deb3b86ee1d7c3640",
        ),
        "environment": {
            "APP_UID": "1654",
            "ASPNETCORE_HTTP_PORTS": "8080",
            "ASPNET_VERSION": "11.0.1",
            "DOTNET_GENERATE_ASPNET_CERTIFICATE": "false",
            "DOTNET_NOLOGO": "true",
            "DOTNET_RUNNING_IN_CONTAINER": "true",
            "DOTNET_SDK_VERSION": "11.0.101",
            "DOTNET_USE_POLLING_FILE_WATCHER": "true",
            "DOTNET_VERSION": "11.0.1",
            "NUGET_XMLDOC_MODE": "skip",
            "PATH": "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin",
            "POWERSHELL_DISTRIBUTION_CHANNEL": "PSDocker-DotnetSDK-Ubuntu-26.04",
            "VSTEST_ARTIFACTS_BASE_DIRECTORY": "/tmp",
        },
        "entrypoint": [],
        "command": ["/bin/bash"],
        "volumes": [],
        "user": "",
    },
}
APPROVAL = "040360df825f7d31f2e4bbc426525bcf96e8c1dd0cd7ce8fc8d6a21d3cf59707"
LEDGER = "06bf6fa61fe02db0c57effd64527afdb5786ab017c70bcd4ca0cea12e1b6cbeb"
LABEL = "org.ghaylstack.fixture"
HEX = re.compile("[0-9a-f]{64}")
BINARY = "/usr/bin/docker"
SAFE_ENV = {"PATH": "/usr/local/bin:/usr/bin:/bin", "LANG": "C.UTF-8",
            "HOME": "/nonexistent", "GIT_CONFIG_NOSYSTEM": "1", "GIT_NO_LAZY_FETCH": "1", "GIT_TERMINAL_PROMPT": "0",
            "DOCKER_HOST": "unix:///var/run/docker.sock", "DOCKER_CONFIG": "/nonexistent"}


class Refusal(RuntimeError):
    """Only a bounded diagnostic chosen by the driver may be printed."""


def require(check, message):
    if not check:
        raise Refusal(message)


def emit(kind, **values):
    print(json.dumps(dict(kind=kind, **values), sort_keys=True), flush=True)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def command(argv, *, extra=None, timeout=45, stdin=None, stdout=None, step="engine", strict=True, limit=8 << 20):
    # Hard limits apply when the process writes its first byte. Captures are anonymous and never uploaded.
    import selectors
    import resource

    def cap():
        resource.setrlimit(resource.RLIMIT_FSIZE, (limit, limit))

    require(threading.active_count() == 1, "parallel-child")
    with tempfile.TemporaryFile() as private, selectors.DefaultSelector() as events:
        target = stdout if stdout is not None else private
        deadline = time.monotonic() + timeout
        with subprocess.Popen(argv, env={**SAFE_ENV, **(extra or {})}, preexec_fn=cap,
                              stdin=stdin if stdin is not None else subprocess.DEVNULL,
                              stdout=target, stderr=subprocess.PIPE) as child:
            try:
                events.register(child.stderr, selectors.EVENT_READ)
                errors = bytearray()
                while True:
                    remaining = deadline - time.monotonic()
                    require(remaining > 0 and events.select(remaining), "command-deadline")
                    data = os.read(child.stderr.fileno(), min(65536, (16 << 20) - len(errors)))
                    if not data:
                        break
                    errors.extend(data)
                    require(len(errors) < 16 << 20, "diagnostic-size")
                rc = child.wait(timeout=max(0, deadline - time.monotonic()))
            finally:
                if child.poll() is None:
                    child.kill()
                    child.wait(timeout=5)
        require(0 <= target.tell() < limit, "process-capture-limit")
        proc = subprocess.CompletedProcess(argv, rc, stderr=bytes(errors))
        if stdout is None:
            private.seek(0)
            proc.stdout = private.read()
    if strict and proc.returncode != 0:
        codes = sorted(set(re.findall(rb"\berror ((?:NU|MSB|CS|CA|NETSDK|S)\d{3,5})\b", proc.stderr)))
        emit("command-failed", phase=step, code=proc.returncode, compiler=[x.decode("ascii") for x in codes[:10]])
        raise Refusal(step)
    return proc


def docker(*args, **kwargs):
    return command([BINARY, *args], **kwargs)


def inspect(category, reference):
    result = json.loads(docker(category, "inspect", reference).stdout)
    require(len(result) == 1, "inspect-count")
    return result[0]


def contract():
    data = Path(__file__).with_name("approved.json").read_bytes()
    require(sha(data) == APPROVAL, "contract-bytes")
    reviewed = json.loads(data)
    require(reviewed["subject"] == SUBJECT and reviewed["tree"] == TREE, "contract-source")
    require({g: {name: len(rows) for name, rows in v.items()} for g, v in reviewed["examples"].items()}
            == {g: group[1] for g, group in GROUPS.items()}, "contract-groups")
    return reviewed


CONTRACT = contract()


def approved_job(env):
    expected = {
        "GITHUB_REPOSITORY": "GhaylStack/ghaylstack", "GITHUB_EVENT_NAME": "push", "GITHUB_REF": REF,
        "RUNNER_ENVIRONMENT": "github-hosted", "RUNNER_OS": "Linux", "RUNNER_ARCH": "X64",
        "GITHUB_RUN_ATTEMPT": "1", "GITHUB_ACTIONS": "true", "FIXTURE_VISIBILITY": "public"
    }
    require(all(env.get(k) == v for k, v in expected.items()), "host")
    require(re.fullmatch("[a-f0-9]{40}", env["GITHUB_SHA"]), "driver-revision")
    require(re.fullmatch("[a-f0-9]{40}", SUBJECT) and re.fullmatch("[a-f0-9]{40}", TREE), "pin")
    require(env["GITHUB_SHA"] != SUBJECT and env["GITHUB_SHA"] != TREE, "separate-driver")
    require(len(GROUPS) == 3 and [sum(g[1].values()) for g in GROUPS.values()] == [26, 4, 2], "selection")


def safe_path(name):
    require(name and "\\" not in name and all(ord(c) >= 32 for c in name), "path-characters")
    require(not set(name.split("/")).intersection({"", ".", ".."}), "path-elements")
    return name


def add_file(archive, name, content, mode=0o644):
    item = tarfile.TarInfo(safe_path(name))
    item.mode = mode
    item.size = len(content)
    archive.addfile(item, io.BytesIO(content))


def inputs(out):
    # Read raw blobs. Archive filters, checkout attributes, Git remotes and ignored files are not build inputs.
    with tempfile.TemporaryDirectory() as d:
        base = ["/usr/bin/git", "--no-replace-objects", "-C", d]
        command([*base, "init", "--quiet", "--bare"], step="source-init")
        command([*base, "-c", "credential.helper=", "fetch", "--quiet", "--no-tags",
                 "--depth=1", SOURCE, SUBJECT], timeout=120, step="source-fetch", limit=96 << 20)
        for ref, expected in (("FETCH_HEAD", SUBJECT), ("FETCH_HEAD^{tree}", TREE)):
            actual = command([*base, "rev-parse", ref], step="source-id").stdout.decode().strip()
            require(actual == expected, "source-mismatch")
        records = command([*base, "ls-tree", "-rz", SUBJECT], step="tree-list").stdout
        require(sha(records) == CONTRACT["tree_sha"] and records.count(b"\0") == 3782, "tree-list")
        files = {}
        with tempfile.TemporaryFile() as request:
            for row in records.split(b"\0")[:-1]:
                info, raw = row.split(b"\t", 1)
                path = safe_path(raw.decode("utf-8"))
                mode, kind, blob = info.split()
                require(kind == b"blob" and mode in (b"100644", b"100755") and path not in files, "file-kind")
                request.write(blob + b"\n")
                files[path] = (blob, int(mode[-3:], 8))
            request.seek(0)
            body = command([*base, "cat-file", "--batch"], stdin=request, limit=48 << 20, step="read-blobs")
        stream = io.BytesIO(body.stdout)
        original = {}
        with tarfile.open(fileobj=out, mode="w") as archive:
            for path, (blob, mode) in files.items():
                content_id, kind, size = stream.readline(120).split()
                require(content_id == blob and kind == b"blob" and 0 <= int(size) <= 657237, "blob")
                data = stream.read(int(size))
                require(len(data) == int(size) and stream.read(1) == b"\n", "blob-size")
                require(hashlib.sha1(b"blob " + size + b"\0" + data, usedforsecurity=False).hexdigest().encode()
                        == blob, "blob-hash")
                original["source/" + path] = sha(data)
                add_file(archive, "source/" + path, data, mode)
            require(not stream.read(), "excess-source")
            manifest = "".join(f"{digest}  ./{name[7:]}\n" for name, digest in original.items()).encode()
            add_file(archive, "original", manifest)
        out.seek(0)
        emit("subject", sha=SUBJECT, tree=TREE, driver=os.environ["GITHUB_SHA"], files=len(files),
             archive=hashlib.file_digest(out, "sha256").hexdigest(), source=sha(manifest))
        out.seek(0)
        return original, sha(manifest)


def package(item):
    # The public NuGet flat container is the only package source. No redirects or credentials.
    slot, (raw_sha512, length, logical_sha512) = item
    require(re.fullmatch(r"[a-z0-9][a-z0-9.-]*/[0-9][a-z0-9.-]*", slot) and ".." not in slot, "package-name")
    require(len(base64.b64decode(logical_sha512, validate=True)) == 64 and 0 < length <= 240_692_636, "package-record")
    filename = slot.replace("/", ".") + ".nupkg"
    for attempt in range(3):
        channel = http.client.HTTPSConnection("api.nuget.org", timeout=45)
        try:
            channel.request("GET", "/v3-flatcontainer/" + slot + "/" + filename,
                            headers={"Accept-Encoding": "identity", "User-Agent": "GhaylStack-Fixture/1.0"})
            reply = channel.getresponse()
            if reply.status in (429, 500, 502, 503, 504):
                time.sleep(1 + 2 * attempt)
                continue
            require(reply.status == 200 and not reply.getheader("Content-Encoding"), "feed-response")
            data = reply.read(length + 1)
            require(len(data) == length and hashlib.sha512(data).digest() ==
                    base64.b64decode(raw_sha512, validate=True), "package-integrity")
            return filename, data
        except (OSError, http.client.HTTPException):
            time.sleep(1 + 2 * attempt)
        finally:
            channel.close()
    raise Refusal("package-unavailable")


def load_packages():
    raw = Path(__file__).with_name("fixture_packages.json").read_bytes()
    require(sha(raw) == LEDGER, "inventory-change")
    ledger = json.loads(raw)
    require(len(ledger) == 232 and sum(v[1] for v in ledger.values()) == 450932839, "package-scope")
    return ledger


def add_packages(target):
    ledger = load_packages()
    target.seek(0)
    ordered = list(ledger.items())
    with tarfile.open(fileobj=target, mode="a") as output, concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        for i in range(0, len(ordered), 4):
            for name, data in pool.map(package, ordered[i:i+4]):
                entry = tarfile.TarInfo("feed/" + name)
                entry.mode = 0o444
                entry.size = len(data)
                output.addfile(entry, io.BytesIO(data))
    target.seek(0)
    emit("packages", archives=len(ledger), inventory=LEDGER, source="api.nuget.org")


def environment(config):
    pairs = [item.split("=", 1) for item in config["Env"]]
    require(len(pairs) == len(dict(pairs)), "duplicate-environment")
    return dict(pairs)


def acquire():
    result = {}
    for key, uri in IMAGES.items():
        spec = PINNED[key]
        digest = uri.rsplit("@", 1)[-1]
        require(digest == spec["digests"][0] and HEX.fullmatch(digest.removeprefix("sha256:")), "image-pin")
        docker("pull", "--quiet", "--platform", "linux/amd64", uri, timeout=240, step="pinned-image")
        details = inspect("image", uri)
        require(details["Os"] == "linux" and details["Architecture"] == "amd64", "image-platform")
        require(any(x.rsplit("@", 1)[-1] == digest for x in details["RepoDigests"]), "image-manifest")
        require(details["Id"] in (spec["digests"][0], spec["digests"][2]), "image-id")
        cfg = details["Config"]
        require((cfg.get("Entrypoint") or []) == spec["entrypoint"] and cfg["Cmd"] == spec["command"]
                and (cfg.get("WorkingDir") or "/") == "/" and (cfg.get("User") or "") == spec["user"],
                "image-entry")
        require(environment(cfg) == spec["environment"] and not cfg.get("OnBuild") and
                sorted(cfg.get("Volumes") or {}) == spec["volumes"], "image-environment")
        result[key] = details["Id"]
        emit("image", name=key, manifest=digest, image=result[key])
    return result


def verify_created(row, identifier, key, user, net, roots, token, memory, env, args, entry, interactive):
    spec = PINNED[key]
    require(row["Id"] == identifier and row["Image"] in spec["digests"] and
            row["Name"] == "/ghayl-test-" + token, "container")
    if row.get("ImageManifestDescriptor"):
        require(row["ImageManifestDescriptor"]["digest"] == spec["digests"][1], "image-platform-binding")
    conf, host = row["Config"], row["HostConfig"]
    require(row["State"]["Status"] == "created" and conf["User"] == user, "before-start")
    require(conf["Labels"].get(LABEL) == token and host["NetworkMode"] == net, "namespace")
    executable = [entry] if entry else spec["entrypoint"]
    command_line = list(args) if args else spec["command"]
    require(conf["Entrypoint"] == executable and conf["Cmd"] == command_line and row["Path"] == executable[0]
            and row["Args"] == executable[1:] + command_line, "entrypoint")
    require(conf["WorkingDir"] == "/" and environment(conf) == {**spec["environment"], **env}, "execution-env")
    require(not conf["Tty"] and conf["OpenStdin"] == interactive and
            conf.get("Healthcheck", {}).get("Test") == ["NONE"], "monitoring")
    require(not host["Privileged"] and host["ReadonlyRootfs"] and set(host["CapDrop"]) == {"ALL"}, "capabilities")
    require(not host["PublishAllPorts"] and not host["PortBindings"], "published-port")
    require(all(not host.get(k) for k in ("Binds", "VolumesFrom", "Devices", "DeviceRequests", "DeviceCgroupRules",
            "CapAdd", "Links", "ExtraHosts", "Mounts", "GroupAdd", "PidMode", "UTSMode", "Dns", "DnsSearch",
            "DnsOptions", "UsernsMode", "Sysctls", "AutoRemove", "Init")), "host-access")
    require(host["IpcMode"] == "private" and host["LogConfig"]["Type"] == "none" and
            host["Runtime"] == "runc" and host["RestartPolicy"]["Name"] in ("no", "") and
            host["CgroupnsMode"] == "private", "sharing")
    require(host["SecurityOpt"] in (["no-new-privileges:true"], ["no-new-privileges"]), "privilege")
    require(host["Memory"] == host["MemorySwap"] == memory * 1024**2 and host["PidsLimit"] == 512
            and host["NanoCpus"] == 2_000_000_000, "resource-limit")
    require(set(host["Tmpfs"]) == set(roots) and set(spec["volumes"]) <= set(roots) and
            set(conf.get("Volumes") or {}) <= set(spec["volumes"]), "temporary-paths")
    # Docker may omit --tmpfs entries in Mounts. The full --tmpfs map must match in HostConfig.
    require(all(m["Type"] == "tmpfs" and m["Destination"] in roots for m in row["Mounts"]), "persistent-mount")
    for path, mode in roots.items():
        require(sorted(host["Tmpfs"][path].split(",")) == sorted(("rw,nosuid,nodev," + mode).split(",")),
                "temporary-mode")


def reconcile(key, token, known):
    # Handle ambiguous client termination after a daemon-side create. Refuse a coincidental name or image.
    get = ("container", "ls", "--all", "--quiet", "--no-trunc", "--filter", "label=" + LABEL + "=" + token)
    ids = docker(*get, timeout=12).stdout.decode().split()
    require(len(ids) <= 1 and (not known or ids == [known]), "cleanup-count")
    if ids:
        identifier = ids[0]
        require(HEX.fullmatch(identifier), "cleanup-id")
        own = inspect("container", identifier)
        require(own["Id"] == identifier and own["Config"]["Labels"].get(LABEL) == token and
                own["Name"] == "/ghayl-test-" + token and own["Image"] in PINNED[key]["digests"], "cleanup-identity")
        docker("container", "rm", "--force", "--volumes", identifier, step="cleanup", timeout=20)
    require(not docker(*get, timeout=12).stdout.strip(), "cleanup-incomplete")
    emit("removed", component=key, count=len(ids))


@contextlib.contextmanager
def create(key, images, *, net, user, memory, roots, settings=None, entry=None, args=(), interactive=False):
    token = secrets.token_hex(16)
    env = settings or {}
    options = ["create", "--name", "ghayl-test-" + token, "--platform", "linux/amd64", "--pull=never",
               "--workdir", "/", "--label", LABEL + "=" + token, "--network", net, "--user", user,
               "--cap-drop=ALL", "--security-opt=no-new-privileges:true", "--read-only", "--pids-limit=512",
               "--ipc=private", "--cgroupns=private", "--cpus=2", "--memory", str(memory)+"m",
               "--memory-swap", str(memory)+"m", "--ulimit", "core=0", "--log-driver=none", "--no-healthcheck"]
    if interactive:
        options.append("-i")
    for path, mode in roots.items():
        options.extend(["--tmpfs", path + ":rw,nosuid,nodev," + mode])
    if entry:
        options.extend(["--entrypoint", entry])
    for name in env:
        options.extend(["--env", name])
    require(images[key] in PINNED[key]["digests"], "unreviewed-image")
    identifier = None
    try:
        raw = docker(*options, IMAGES[key], *args, extra=env, step="create-" + key).stdout.decode().strip()
        require(HEX.fullmatch(raw), "unexpected-id")
        identifier = raw
        verify_created(inspect("container", identifier), identifier, key, user, net, roots,
                       token, memory, env, args, entry, interactive)
        yield identifier
    finally:
        reconcile(key, token, identifier)


def sdk(images, *, phase, net, script, input_file, output, values=None, timeout=420):
    allowed_net = (phase in ("build", "discover") and net == "none") or (
        phase in GROUPS and net.startswith("container:") and HEX.fullmatch(net.split(":")[1]))
    require(allowed_net, "stage-network")
    settings = dict(HOME="/tmp/home", DOTNET_CLI_HOME="/tmp/home", DOTNET_GENERATE_ASPNET_CERTIFICATE="false",
                    DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", NUGET_PACKAGES="/tmp/packages",
                    DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true", AWS_EC2_METADATA_DISABLED="true",
                    DOTNET_PROCESSOR_COUNT="2", DOTNET_EnableDiagnostics="0", MSBUILDDISABLENODEREUSE="1",
                    DOTNET_RUNNING_IN_CONTAINER="true", CI="1", **(values or {}))
    root = "/tmp"
    building = phase == "build"
    roots = {root: "mode=1777,exec,size=" + ("5120m" if building else "2560m")}
    preamble = """set -euo pipefail
umask 077
cd /tmp
test "$(id -u)" = 1654
test "$(ls -1 /sys/class/net)" = lo
test ! -e /var/run/docker.sock
test ! -e /run/containerd/containerd.sock
test -w /tmp && test -x /tmp
mkdir -p home
tar --no-same-owner -xf -
cd source
sha256sum -c --quiet --strict /tmp/original >&2
test "$(dotnet --version)" = "11.0.101"
"""
    if not building:
        preamble += "sha256sum -c --quiet --strict /tmp/assemblies >&2\n"
    # A tar stream transports the immutable source to the container, with no host mounts.
    # Input and output archives live only in anonymous files on the disposable runner.
    with create("sdk", images, net=net, user="1654:1654", memory=(6656 if building else 4096), roots=roots,
                entry="/bin/bash", args=("-ec", preamble + script), settings=settings, interactive=True) as ident:
        input_file.seek(0)
        result = docker("start", "--attach", "--interactive", ident, stdin=input_file, stdout=output,
                        timeout=timeout, strict=False, step=phase, limit=(2 << 30 if building else 16 << 20))
        state = inspect("container", ident)["State"]
        require(state["Status"] == "exited" and not state["OOMKilled"], "runtime-state")
        rc = state["ExitCode"]
        if result.returncode or rc:
            codes = sorted(set(re.findall(rb"\berror ((?:NU|MSB|CS|CA|NETSDK|S)\d{3,5})\b", result.stderr)))
            emit("stopped", phase=phase, status=rc, client=result.returncode,
                 compiler=[x.decode("ascii") for x in codes[:10]])
            if phase not in GROUPS:
                raise Refusal("build-or-restore")
        output.seek(0)
        return not (result.returncode or rc)


def fingerprint(value):
    return sha(json.dumps(value, sort_keys=True, separators=(",", ":")).encode())


def check_asset(data, project_dir, ledger, slots):
    value = json.loads(data)
    restore = value["project"]["restore"]
    require(list(value["targets"]) == ["net11.0"], "framework")
    require(list(restore["sources"]) == ["/tmp/feed"] and
            [x.rstrip("/") for x in value["packageFolders"]] == ["/tmp/packages"], "package-source")
    require(Path(restore["projectPath"]).parent.as_posix() == "/tmp/source/" + project_dir, "project-path")
    members = []
    for slot, info in value["libraries"].items():
        slot = slot.lower()
        if info["type"] == "project":
            members.append(["project", slot, info["path"].replace("\\", "/")])
        else:
            require(info["type"] == "package" and slot in ledger and info["path"] == slot and
                    ledger[slot][2] == info["sha512"], "dependency")
            members.append(["package", slot, info["sha512"]])
            slots.add(slot)
    return sorted(members)


def check_mvc(data):
    value = json.loads(data)
    require(len(value) == len({key.split(",")[0] for key in value}), "mvc-duplicate")
    roots = {key.split(",")[0]: root for key, root in value.items()}
    for assembly, root in (("Api", "Host/GhaylStack.Api"), ("Framework.Storage", "BuildingBlocks/Storage"),
                           ("Migrations.PostgreSQL", "Host/GhaylStack.PostgresSchema")):
        require(roots.get("GhaylStack." + assembly) == "/tmp/source/src/" + root, "content-root")
    require(all(root.removeprefix("/tmp/source/") in CONTRACT["directories"] for root in value.values()),
            "mvc-path")


def library_for(project):
    file = Path(project)
    require(re.fullmatch(r"[A-Za-z0-9/.]+", project) and ".." not in file.parts, "assembly")
    return (file.parent / "bin/Release/net11.0" / (file.stem + ".dll")).as_posix()


# The exact unmodified linux-x64 executable in the verified Microsoft.Playwright 1.65.2 nupkg.
NODE_SHA256 = "60d8c15fd5297c82b93afb606a1031a05abff9d2b7d00dc7db1a280198a774bb"
NODE_BYTES = 152_852_192
NODE_PATHS = frozenset(
    "source/src/" + project + "/bin/Release/net11.0/.playwright/node/linux-x64/node"
    for project in ("Host/GhaylStack.Api", "Modules/Reporting/Modules.Reporting",
                    "Tests/Integration.Tests", "Tests/Integration.Middleware.Tests")
)


def check_member(member, name):
    require(member.isreg() and member.linkname == "" and not member.sparse, "file-type")
    if name in NODE_PATHS:
        require(member.size == NODE_BYTES, "browser-size")
    else:
        require(0 <= member.size < 128 << 20, "file-size")


def check_payload(name, digest):
    if name in NODE_PATHS:
        require(digest == NODE_SHA256, "browser-identity")


def inspect_build(stream, original, manifest_sha):
    # Nothing supplied by the guest is extracted into a host path.
    roots = tuple("source/" + d + "/" + folder + "/" for d in CONTRACT["directories"] for folder in ("bin", "obj"))
    assets = {"source/" + d + "/obj/project.assets.json": d for d in CONTRACT["directories"]}
    assembly_paths = {"source/" + library_for(g[0]) for g in GROUPS.values()}
    mvc = {p.rsplit("/", 1)[0] + "/MvcTestingAppManifest.json" for p in assembly_paths}
    essential = set(assembly_paths) | mvc
    for full in assembly_paths:
        root = full.rsplit("/", 1)[0] + "/"
        for filename in ("GhaylStack.Api.dll", "GhaylStack.Framework.Storage.dll", "GhaylStack.Migrations.PostgreSQL.dll",
                         "xunit.runner.visualstudio.testadapter.dll", "testhost.dll", "xunit.v3.core.dll"):
            essential.add(root + filename)
        essential.add(full[:-4] + ".deps.json")
        essential.add(full[:-4] + ".runtimeconfig.json")
    ledger = load_packages()
    members, graph, seen, slots = {}, {}, set(), set()
    stream.seek(0)
    with tarfile.open(fileobj=stream, mode="r:") as archive:
        for m in archive:
            name = safe_path(m.name)
            require(len(seen) < 35000 and name not in seen and not m.mode & 0o7000 and not m.sparse,
                    "unsafe-archive-record")
            seen.add(name)
            if m.isdir():
                require(name == "source" or name.startswith("source/"), "directory")
                continue
            check_member(m, name)
            require(name == "original" or name == "assemblies" or name in original or name.startswith(roots),
                    "unexpected-build-product")
            with archive.extractfile(m) as item:
                data = item.read()
            require(len(data) == m.size, "build-file-length")
            digest = sha(data)
            check_payload(name, digest)
            if name in original:
                require(digest == original[name], "source-modified")
            if name in assets:
                project_dir = assets[name]
                graph[project_dir] = check_asset(data, project_dir, ledger, slots)
            if name in mvc:
                check_mvc(data)
            if name in assembly_paths:
                require(b"SealedFixture" in data and "GHAYL_SEALED_RUN".encode("utf-16-le") in data, "test-binding")
            if name == "assemblies":
                checksums = data
            members[name] = digest
        stream.seek(archive.offset)
        require(not any(stream.read(32768)) and stream.tell() == stream.seek(0, 2), "archive-tail")
    require(original.keys() <= members.keys() and members.get("original") == manifest_sha, "source-missing")
    require(NODE_PATHS <= members.keys(), "browser-layout")
    emit("runtime-asset", count=len(NODE_PATHS), bytes=NODE_BYTES, sha256=NODE_SHA256)
    require(essential <= members.keys() and "assemblies" in members, "missing-runtime-files")
    expected = sorted(f"{members[path]}  {path[7:]}" for path in assembly_paths)
    require(sorted(checksums.decode().splitlines()) == expected, "binary-receipt")
    require(set(ledger) == slots and fingerprint(graph) == CONTRACT["graph_sha"], "dependency-graph")
    emit("graph", projects=len(graph), packages=len(slots), sha256=fingerprint(graph), files=len(members),
         content=fingerprint(members), runtime=fingerprint({p: members[p] for p in essential}),
         assemblies={Path(p).name: members[p] for p in sorted(assembly_paths)})
    stream.seek(0)


def compile_subject(images, built):
    projects = " ".join(sorted(set(project for project, _ in GROUPS.values())))
    require(re.fullmatch(r"[A-Za-z0-9/. ]+", projects) and ".." not in projects, "project")
    build = """cat >/tmp/OnlyFresh.targets <<'MSBUILD'
""" + TARGETS + """
MSBUILD
cat >/tmp/Offline.config <<'NUGET'
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="/tmp/feed" />
  </packageSources>
</configuration>
NUGET
test "$(ls -1 /sys/class/net)" = lo
sha256sum -c --strict --quiet /tmp/original >&2
for project in """ + projects + """; do
  dotnet restore "$project" --configfile /tmp/Offline.config --source /tmp/feed --disable-parallel \
    -p:NuGetAudit=true -p:NuGetAuditMode=all -p:NuGetAuditLevel=low -warnaserror -m:2 >&2
done
sha256sum -c --quiet --strict /tmp/original >&2
for project in """ + projects + """; do
  dotnet build "$project" -c Release --no-restore -warnaserror -m:2 \
    -p:CustomAfterMicrosoftCommonTargets=/tmp/OnlyFresh.targets >&2
  dir="$(dirname "$project")"
  file="$dir/bin/Release/net11.0/$(basename "$project" .csproj).dll"
  grep -aqF 'SealedFixture' "$file"
done
sha256sum -c --quiet --strict /tmp/original >&2
sha256sum src/Tests/Integration*.Tests/bin/Release/net11.0/Integration*.Tests.dll >/tmp/assemblies
cd /tmp
tar --hard-dereference -cf - source assemblies original
"""
    with tempfile.TemporaryFile() as pristine:
        original, manifest_sha = inputs(pristine)
        add_packages(pristine)
        sdk(images, phase="build", net="none", script=build, input_file=pristine, output=built, timeout=660)
        require(0 < built.seek(0, 2) < 2_147_483_648, "build-size")
        built.seek(0)
        inspect_build(built, original, manifest_sha)
        emit("compiled", sha256=hashlib.file_digest(built, "sha256").hexdigest(), network="none",
             services=0, advisoryScope="separate-check-required")
        built.seek(0)


def wait_ready(identifier, command_args, peer=None, http=False):
    end = time.monotonic() + 90
    while time.monotonic() < end:
        for target in (identifier, peer):
            if target is not None:
                require(inspect("container", target)["State"]["Running"], "service-stopped")
        reply = docker("exec", identifier, *command_args, timeout=8, strict=False)
        if http and reply.stdout.startswith(b"3"):
            raise Refusal("health-redirect")
        if not reply.returncode and (not http or reply.stdout == b"200"):
            return
        time.sleep(2)
    raise Refusal("readiness-deadline")


def require_loopback(identifier, net):
    row = inspect("container", identifier)
    check = row["NetworkSettings"]
    require(row["HostConfig"]["NetworkMode"] == net and not row["HostConfig"]["PortBindings"], "unexpected-network")
    require(all(not mapped for mapped in (check.get("Ports") or {}).values()), "unexpected-port")
    require(not check.get("IPAddress") and not check.get("Gateway"), "routable-network")
    require(not row["State"]["OOMKilled"] and row["State"]["Running"], "service-state")
    if net == "none":
        names = docker("exec", identifier, "ls", "-1", "/sys/class/net").stdout.split()
        require(names == [b"lo"], "interfaces")
        require(not docker("exec", identifier, "cat", "/proc/net/route").stdout.splitlines()[1:], "routes")


def verify_listeners(db, ports):
    found = set()
    for file in ("tcp", "tcp6"):
        check = docker("exec", db, "cat", "/proc/net/" + file, strict=False)
        if file == "tcp6" and check.returncode:
            require(docker("exec", db, "test", "!", "-e", "/proc/net/tcp6", strict=False).returncode == 0,
                    "ipv6-table")
            continue
        require(check.returncode == 0 and check.stdout, "tcp-table")
        for row in check.stdout.splitlines()[1:]:
            columns = row.split()
            if columns[3] == b"0A":
                ip, port = columns[1].split(b":")
                require(file == "tcp" and ip == b"0100007F", "listener-address")
                found.add(int(port, 16))
    require(found == set(ports), "listener-set")


def reviewed_case(group, display):
    name, opening, tail = display.partition("(")
    if name not in GROUPS[group][1]:
        return None
    require(not opening or tail.endswith(")"), "adapter-display")
    templates = CONTRACT["examples"][group][name]
    identifier = sha(display.encode())
    rows = [i for i, accepted in enumerate(templates) if identifier in accepted]
    require(len(rows) == 1, "unknown-test-data")
    return (name, rows[0]), identifier


def desired(group):
    return {(key, i) for key, count in GROUPS[group][1].items() for i in range(count)}


def discover_cases(group, raw):
    result = {}
    lines = raw.decode("utf-8-sig").splitlines()
    for line in lines:
        display = line.strip()
        item = reviewed_case(group, display)
        if item is None:
            continue  # VSTest lists the assembly. Only exact reviewed methods can be selected for execution.
        case, label = item
        require(case not in result, "duplicate-discovery")
        result[case] = label
    require(result.keys() == desired(group), "missing-discovery")
    emit("discovery", group=group, cases=len(result), labels=fingerprint(sorted(result.values())))
    return result


def discover(group, images, built):
    library = library_for(GROUPS[group][0])
    # No services, secrets, network or test invocation during enumeration.
    program = """test ! -e /var/run/docker.sock
dotnet vstest """ + library + """ --ListTests >/tmp/list 2>/tmp/errors
test -s /tmp/list
test "$(stat -c %s /tmp/list)" -lt 8388608
cat /tmp/list
"""
    with tempfile.TemporaryFile() as output:
        require(sdk(images, phase="discover", net="none", script=program, input_file=built,
                    output=output, timeout=160), "discovery-exit")
        return discover_cases(group, output.read(8 << 20))


# The pinned test sources define these sites. Never include a match, a path or a message in the receipt.
SITES = {
    30: "storage-origin", 38: "loopback-origin", 49: "bindings", 137: "connection-before-guard",
    141: "single-start", 144: "bucket-name", 148: "distinct-values", 174: "open", 175: "before-bucket",
    176: "object-setup", 177: "after-bucket", 202: "platform", 207: "uid", 209: "privilege",
    212: "capabilities", 215: "interface-count", 216: "interface-kind", 218: "addresses", 223: "engine-socket",
    233: "metadata", 236: "environment", 271: "catalog", 287: "list-before", 290: "empty-store",
    294: "head", 295: "existing-bucket", 302: "create", 303: "create-status", 304: "list-after",
    305: "owner-after", 307: "contents", 308: "empty-bucket", 313: "anonymous-list", 314: "list-denial",
    319: "upload-origin", 325: "upload-path", 338: "anonymous-get", 339: "read-denial",
    363: "setup-request", 367: "setup-send", 371: "redirect",
}
HINTS = {
    "sealed fixture could not verify": "guard", "sealed fixture requires": "guard-origin",
    "missing a required resource": "binding", "fixture type": "fixture", "collection fixture": "collection",
    "constructor parameters": "constructor", "invalidoperationexception": "operation",
    "argumentexception": "argument", "typeinitializationexception": "type-init",
    "filenotfoundexception": "file", "directorynotfoundexception": "directory", "access to the path": "file-access",
    "read-only file system": "readonly", "unauthorizedaccessexception": "permissions",
    "unable to resolve service": "service", "service for type": "registration", "optionsvalidationexception": "options",
    "application startup": "startup", "webapplicationfactory": "factory", "hostexception": "host",
    "npgsql": "provider", "postgresexception": "postgres", "authentication": "authentication",
    "password authentication failed": "login", "scram": "auth-method", "permission denied": "denied",
    "not supported": "unsupported", "does not exist": "missing", "not found": "missing",
    "already exists": "duplicate", "connection refused": "connect", "socketexception": "socket",
    "s3exception": "storage", "amazons3": "object-client", "amazon.runtime": "object-sdk",
    "invalidaccesskeyid": "object-identity", "signaturedoesnotmatch": "object-signing",
    "accessdenied": "object-access", "forbidden": "forbidden", "unauthorized": "unauthorized",
    "assert.": "assertion", "xunitexception": "assertion", "http": "http", "badrequest": "bad-request",
    "internalservererror": "server", "exception has been thrown": "wrapper", "httprequestexception": "transport",
    "timeout": "timeout", "canceled": "cancelled", "cancelled": "cancelled", "timed out": "timeout",
    "freshstorage.bind(": "binding-frame", "sealedfixture.": "setup-frame", "requireprivateprocess": "process-frame",
    "requireemptydatabaseasync": "database-frame", "createprivatebucketasync": "bucket-frame",
    "signedsetuphandler": "setup-frame-http", "provisionroottenantasync": "root-frame",
    "migrateasync": "migration-frame", "buildserviceprovider": "services-frame", "createclient": "client-frame",
    "getconnectionstring": "connection-frame", "initializeasync": "init-frame", "ensurecreated": "schema-frame",
    "microsoft.entityframeworkcore": "orm", "aspnetcore": "web", "testcontainers": "unexpected-engine",
}


def failure_signature(row):
    base = "./{*}Output/{*}ErrorInfo/{*}"
    message = row.findtext(base + "Message", default="")[:32768].lower()
    trace = row.findtext(base + "StackTrace", default="")[:65536].lower()
    matchable = message + "\n" + trace
    sites = {tag for number, tag in SITES.items()
             if re.search(r"freshstorage\.cs(?::line\s+|\()" + str(number) + r"\b", matchable)}
    hints = {tag for marker, tag in HINTS.items() if marker in matchable}
    return tuple(sorted(sites)), tuple(sorted(hints))


def trx_result(raw, discovered, group):
    require(0 < len(raw) < 16_777_216 and b"<!DOCTYPE" not in raw.upper() and b"\0" not in raw, "invalid-test-log")
    xml = ElementTree.fromstring(raw)
    definitions = xml.findall("./{*}TestDefinitions/{*}UnitTest")
    results = xml.findall("./{*}Results/{*}UnitTestResult")
    expected = GROUPS[group][1]
    require(discovered.keys() == desired(group), "discovery-set")
    require(len(definitions) == len(xml.findall(".//{*}UnitTest")) and
            len(results) == len(xml.findall(".//{*}UnitTestResult")), "nested-results")
    tests, labels, executions = {}, {}, set()
    path = "/tmp/source/" + library_for(GROUPS[group][0])
    for definition in definitions:
        ident = definition.get("id")
        methods = definition.findall("{*}TestMethod")
        ties = definition.findall("{*}Execution")
        require(ident and ident not in tests and len(methods) == len(ties) == 1, "test-definition")
        method, execution = methods[0], ties[0].get("id")
        require(execution and execution not in executions, "duplicate-execution")
        executions.add(execution)
        require(definition.get("storage") in (path, path.lower()) and method.get("codeBase") == path and
                method.get("adapterTypeName") == "executor://xunit/VsTestRunner3/netcore/", "test-module")
        item = reviewed_case(group, definition.get("name", ""))
        require(item is not None, "unexpected-test")
        case, label = item
        require(case[0] == method.get("className") + "." + method.get("name") and
                case not in labels and discovered.get(case) == label, "unbound-label")
        labels[case] = label
        tests[ident] = (execution, case, label)
    require(labels == discovered, "not-all-cases")
    failures = collections.Counter()
    failed, observed = collections.Counter(), collections.Counter()
    for row in results:
        uid = row.get("testId")
        require(uid in tests, "duplicate-or-unbound-result")
        execution, case, label = tests.pop(uid)
        require(execution == row.get("executionId") and sha(row.get("testName", "").encode()) == label, "test-id")
        observed[case[0]] += 1
        if row.get("outcome") != "Passed":
            failed[case[0]] += 1
            failures[failure_signature(row)] += 1
    # No parameter values, error messages, identifiers, credentials or unreviewed text.
    emit("cases", group=group, expected=len(discovered), rows=len(results),
         passed=len(results)-sum(failed.values()), trx=sha(raw), labels=fingerprint(sorted(labels.values())),
         methods=[dict(id=sha(name.encode()), rows=observed[name], failed=failed[name]) for name in expected])
    if failures:
        emit("diagnostic", group=group, failures=[dict(count=n, sites=sites, hints=hints)
             for (sites, hints), n in sorted(failures.items())])
    require(not tests and observed == collections.Counter(expected) and not failed, "test-or-count-mismatch")
    summaries = xml.findall("./{*}ResultSummary")
    require(len(summaries) == 1 and summaries[0].get("outcome") == "Completed", "test-outcome")
    counters = summaries[0].findall("{*}Counters")
    require(len(counters) == 1, "test-counters")
    good = {"total", "executed", "passed"}
    other = {"failed", "error", "timeout", "aborted", "inconclusive", "passedButRunAborted", "notRunnable",
             "notExecuted", "disconnected", "warning", "completed", "inProgress", "pending"}
    require(set(counters[0].attrib) == good | other and
            all(int(counters[0].get(k)) == (len(results) if k in good else 0) for k in good | other), "counter-values")


def play(name, images, built, namespace, settings, discovered):
    project, expected = GROUPS[name]
    library = Path(project).parent / "bin/Release/net11.0" / (Path(project).stem + ".dll")
    require(re.fullmatch(r"[A-Za-z0-9/.]+", library.as_posix()) and ".." not in library.parts, "assembly")
    require(all(re.fullmatch(r"[A-Za-z0-9_.]+", key) for key in expected), "case-identifier")
    expression = "|".join("FullyQualifiedName=" + key for key in expected)
    # This host gets no Docker access or credentials from the runner. Never forward stdout from the test process.
    program = """test "$(ls -1 /sys/class/net)" = lo
test ! -e /var/run/docker.sock
test ! -e /run/containerd/containerd.sock
test "$(id -u)" != 0
test -r """ + library.as_posix() + """
mkdir /tmp/reports
rc=0
dotnet vstest """ + library.as_posix() + """ --TestCaseFilter:'""" + expression + """' \
  '--Logger:trx;LogFileName=cases.trx' --ResultsDirectory:/tmp/reports >/tmp/output 2>&1 || rc=$?
test -s /tmp/reports/cases.trx
test "$(stat -c %s /tmp/reports/cases.trx)" -lt 16777216
cat /tmp/reports/cases.trx
exit "$rc"
"""
    with tempfile.TemporaryFile() as reports:
        success = sdk(images, phase=name, net=namespace, script=program, input_file=built,
                      output=reports, values=settings, timeout=400)
        trx_result(reports.read(16_777_216), discovered, name)
        require(success, "test-host")


def exercise_group(name, images, built, discovered):
    # Every selected collection owns a separate private network stack, database and temporary object store.
    values = {"GHAYL_SEALED_" + k: secrets.token_hex(16) for k in ("RUN", "DB_PASSWORD", "S3_ACCESS", "S3_SECRET")}
    require(len(set(values.values())) == 4, "resource-identity")
    dbname = "ghayl_" + values["GHAYL_SEALED_RUN"]
    pg = {
        "POSTGRES_USER": "postgres", "POSTGRES_DB": dbname, "POSTGRES_PASSWORD": values["GHAYL_SEALED_DB_PASSWORD"],
        "POSTGRES_HOST_AUTH_METHOD": "scram-sha-256",
        "POSTGRES_INITDB_ARGS": "--encoding=UTF8 --locale=C --locale-provider=icu --icu-locale=en-US-u-ka-shifted --auth-host=scram-sha-256",
    }
    s3 = {
        "RUSTFS_ACCESS_KEY": values["GHAYL_SEALED_S3_ACCESS"], "RUSTFS_SECRET_KEY": values["GHAYL_SEALED_S3_SECRET"],
        "RUSTFS_ADDRESS": "127.0.0.1:9000", "RUSTFS_CONSOLE_ENABLE": "false", "RUSTFS_VOLUMES": "/data",
        "RUSTFS_OBS_LOG_DIRECTORY": "/logs", "RUSTFS_OBS_LOGGER_LEVEL": "error",
    }
    temp = "noexec,size=64m,mode=1777"
    pg_roots = {"/tmp": temp, "/run/postgresql": "noexec,size=4m,uid=70,gid=70,mode=0700",
                "/var/lib/postgresql": "noexec,size=512m,uid=70,gid=70,mode=0700"}
    storage_roots = {"/tmp": temp, "/data": "noexec,size=256m,uid=10001,gid=10001,mode=0700",
                     "/logs": "noexec,size=32m,uid=10001,gid=10001,mode=0700"}
    emit("preparing", group=name)
    with create("postgres", images, net="none", user="70:70", memory=896, roots=pg_roots, settings=pg,
                args=("postgres", "-c", "listen_addresses=127.0.0.1", "-c", "shared_buffers=64MB")) as db:
        docker("start", db, step="postgres-start")
        namespace = "container:" + db
        require_loopback(db, "none")
        wait_ready(db, ("pg_isready", "-q", "-U", "postgres", "-d", dbname, "-h", "127.0.0.1"))
        verify_listeners(db, [5432])
        emit("ready", component="postgres")
        with create("rustfs", images, net=namespace, user="10001:10001", memory=896, roots=storage_roots, settings=s3) as store:
            docker("start", store, step="storage-start")
            wait_ready(store, ("/usr/bin/curl", "-q", "--noproxy", "*", "--silent", "--max-time", "2",
                              "--output", "/dev/null", "--write-out", "%{http_code}",
                              "http://127.0.0.1:9000/health/ready"), db, http=True)
            verify_listeners(db, [5432, 9000])
            require_loopback(store, namespace)
            require_loopback(db, "none")
            emit("ready", component="storage", interfaces=["lo"], published=0)
            play(name, images, built, namespace, values, discovered)
            verify_listeners(db, [5432, 9000])
            require_loopback(store, namespace)
            require_loopback(db, "none")
    emit("group-complete", group=name, allRemoved=True)


def main():
    approved_job(os.environ)
    require(shutil.disk_usage(tempfile.gettempdir()).free > 5 * 1024**3, "disk-headroom")
    require(sys.platform == "linux" and Path("/var/run/docker.sock").is_socket(), "runner-engine")
    require(Path(BINARY).is_file() and os.geteuid() != 0, "runner-account")
    # Leave room for cleanup before the job deadline, even on a stalled service.
    def interrupted(_signal, _frame):
        raise Refusal("job-interrupted")
    signal.signal(signal.SIGTERM, interrupted)
    signal.signal(signal.SIGALRM, interrupted)
    signal.alarm(44 * 60)
    memory = Path("/proc/meminfo").read_text(encoding="ascii")
    available = re.search(r"^MemAvailable:\s+(\d+) kB", memory, re.M)
    require(available and int(available[1]) > 7 * 1024**2, "memory-headroom")
    images = acquire()
    require(shutil.disk_usage(tempfile.gettempdir()).free > 4 * 1024**3, "post-pull-headroom")
    with tempfile.TemporaryFile() as built:
        compile_subject(images, built)
        selected = {name: discover(name, images, built) for name in GROUPS}
        for group in GROUPS:
            exercise_group(group, images, built, selected[group])
    signal.alarm(0)
    emit("complete", sha=SUBJECT, tree=TREE, groups=len(GROUPS), passed=sum(sum(g[1].values()) for g in GROUPS.values()))


if __name__ == "__main__":
    try:
        main()
    except Refusal as failure:
        emit("refused", check=str(failure))
        sys.exit(1)
    except BaseException as failure:
        # Never disclose an exception message from a test, application, service or build.
        emit("interrupted", category=type(failure).__name__)
        sys.exit(1)
