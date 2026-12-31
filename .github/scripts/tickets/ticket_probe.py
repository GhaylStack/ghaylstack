"""Focused Testcontainers integration check for a reviewed public commit. No deployment or release steps."""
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
SUBJECT = "8a677f345a117305146c746cad188526bd06e322"
TREE = "330920ce52761256d8e05f3e977fd18a31b1ec70"
SOURCE = "https://github.com/GhaylStack/ghaylstack.git"
REF = "refs/heads/codex/qa-ticket-contract"
IMAGES = {
    "sdk": "mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d",
    "postgres": "postgres:18.7-alpine@sha256:0115267ab5a509022df9319c77be365cef335adb71556c75f60f5360ee247e71",
    "rustfs": "rustfs/rustfs:1.0.7@sha256:69bd3c4d8d79b74723bfd68c9fbd9085155d4d4b44a5a136d87502f3075cc68c"
}
FACTORY = 'src/Tests/Integration.Tests/Infrastructure/GhaylWebApplicationFactory.cs'
GROUPS = {
    "tickets": [
        "src/Tests/Integration.Tests/Integration.Tests.csproj",
        {
            "Integration.Tests.Tests.Tickets.TicketPersistenceContractTests.Concurrent_submissions_reserve_deleted_numbers_only_in_their_own_tenant": 1,
            "Integration.Tests.Tests.Tickets.TicketPersistenceContractTests.Equal_comment_times_use_ascending_identity_and_search_counts_only_live_replies_per_ticket": 1,
            "Integration.Tests.Tests.Tickets.TicketPersistenceContractTests.Scoped_tickets_hide_the_thread_and_reject_deletion_outside_the_unit_and_keep_targets_after_restore": 1,
            "Integration.Tests.Tests.Tickets.TicketsEndpointTests.CreateTicket_Should_AssignSequentialNumber_And_StartOpen_When_NoAssignee": 1,
            "Integration.Tests.Tests.Tickets.TicketCrudAndCloseTests.DeleteTicket_Then_Restore_Should_BringItBack_WithComments": 1,
            "Integration.Tests.Tests.Tickets.TicketCommentsEndpointTests.ListComments_Should_ReturnInChronologicalOrder_When_MultipleComments": 1,
            "Integration.Tests.Tests.Tickets.TicketSearchAndLifecycleTests.SearchTickets_Should_ClampOutOfRange_PagingArgs_To_Defaults": 1,
            "Integration.Tests.Tests.Tickets.TicketSearchHttpTests.Search_reports_pinned_targets_and_excludes_out_of_scope_units_from_the_count": 1,
            "Integration.Tests.Tests.Tickets.TicketTenantIsolationTests.SearchTickets_Should_NotReturn_OtherTenants_Tickets": 1,
            "Integration.Tests.Tests.Tickets.TicketServiceLevelTests.Response_and_resolution_use_inclusive_pinned_deadlines": 3,
            "Integration.Tests.Tests.Tickets.TicketSearchAndLifecycleTests.SearchTickets_Should_Paginate_When_PageSizeSmallerThanResultSet": 1,
            "Integration.Tests.Tests.Tickets.TicketSearchHttpTests.Loss_of_view_blocks_the_same_session_before_query_binding_even_with_create_permission": 1,
            "Integration.Tests.Tests.Tickets.TicketCommentsEndpointTests.AddComment_Should_Return400_When_BodyIsEmpty": 1,
            "Integration.Tests.Tests.Tickets.TicketCommentsEndpointTests.AddComment_Should_Persist_And_BumpCommentCount_When_TicketExists": 1
        }
    ]
}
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
APPROVAL = "a7c232292d33e4bd9730aa0aaa2b6a85872a1c106b555e71cc71c0d0b85350da"
LEDGER = "06bf6fa61fe02db0c57effd64527afdb5786ab017c70bcd4ca0cea12e1b6cbeb"
LABEL = "org.ghaylstack.ticket-sdk"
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
    require(len(GROUPS) == 1 and sum(GROUPS["tickets"][1].values()) == 16, "selection")


def safe_path(name):
    require(name and "\\" not in name and all(ord(c) >= 32 for c in name), "path-characters")
    require(not set(name.split("/")).intersection({"", ".", ".."}), "path-elements")
    return name


def add_file(archive, name, content, mode=0o644):
    item = tarfile.TarInfo(safe_path(name))
    item.mode = mode
    item.size = len(content)
    archive.addfile(item, io.BytesIO(content))


def overlay(path, data):
    if path != FACTORY:
        return data
    require(sha(data) == CONTRACT["factory_before"], "fixture-original")
    rust = b'new ContainerBuilder("rustfs/rustfs:1.0.7")'
    pg = b'Environment.GetEnvironmentVariable("GN_TEST_POSTGRES_IMAGE") ?? "postgres:18.7-alpine"'
    require(data.count(rust) == data.count(pg) == 1, "image-selection")
    data = data.replace(rust, b'new ContainerBuilder(ReviewedImage("GN_TEST_RUSTFS_IMAGE"))')
    data = data.replace(pg, b'ReviewedImage("GN_TEST_POSTGRES_IMAGE")')
    marker = b"    private static readonly SemaphoreSlim _migrationLock"
    require(data.count(marker) == 1, "fixture-guard")
    helper = b'''    // Testcontainers runs only against the two preloaded local digests on this disposable job.
    private static string ReviewedImage(string name)
    {
        if (DotNet.Testcontainers.Configurations.TestcontainersSettings.ResourceReaperEnabled)
        {
            throw new InvalidOperationException("External cleanup is required.");
        }

        return Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException("Missing fixture image.");
    }

'''
    data = data.replace(marker, helper + marker)
    marker = b"        .WithAutoRemove(true)"
    require(data.count(marker) == 2, "fixture-bindings")
    guard = b'''        .WithImagePullPolicy(DotNet.Testcontainers.Images.PullPolicy.Never)
        .WithLabel("org.ghaylstack.ticket-fixture", Environment.GetEnvironmentVariable("GN_TEST_RUN") ?? throw new InvalidOperationException("Missing fixture label."))
        .WithCreateParameterModifier(parameters =>
        {
            var host = parameters.HostConfig ?? throw new InvalidOperationException("Missing fixture host.");
            var binding = host.PortBindings?.Single().Value.Single() ?? throw new InvalidOperationException("Missing fixture port.");
            host.NetworkMode = Environment.GetEnvironmentVariable("GN_TEST_NETWORK") ?? throw new InvalidOperationException("Missing fixture network.");
            host.PublishAllPorts = false;
            binding.HostIP = IPAddress.Loopback.ToString();
            host.SecurityOpt = ["no-new-privileges:true"];
            host.Memory = 1024L * 1024 * 1024;
            host.PidsLimit = 256;
        })
'''
    return data.replace(marker, guard + marker)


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
        require(sha(records) == CONTRACT["tree_sha"] and records.count(b"\0") == 3839, "tree-list")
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
                data = overlay(path, data)
                if path == FACTORY:
                    require(sha(data) == CONTRACT["factory_after"], "fixture-overlay")
                    emit("fixture-input", before=CONTRACT["factory_before"], after=sha(data))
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
    allowed_net = phase in ("build", "discover") and net == "none"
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
                    "Tests/Integration.Tests")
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
                require(b"GhaylWebApplicationFactory" in data and
                        all(k.encode("utf-16-le") in data for k in ("GN_TEST_RUSTFS_IMAGE", "GN_TEST_POSTGRES_IMAGE",
                                                                   "GN_TEST_NETWORK", "GN_TEST_RUN")), "test-binding")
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
    return members


def compile_subject(images, built):
    projects = " ".join(sorted(set(project for project, _ in GROUPS.values())))
    require(re.fullmatch(r"[A-Za-z0-9/. ]+", projects) and ".." not in projects, "project")
    build = """cat >/tmp/Offline.config <<'NUGET'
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
  dotnet build "$project" -c Release --no-restore -warnaserror -m:2 >&2
  dir="$(dirname "$project")"
  file="$dir/bin/Release/net11.0/$(basename "$project" .csproj).dll"
  grep -aqF 'GhaylWebApplicationFactory' "$file"
done
sha256sum -c --quiet --strict /tmp/original >&2
sha256sum src/Tests/Integration.Tests/bin/Release/net11.0/Integration.Tests.dll >/tmp/assemblies
cd /tmp
tar --hard-dereference -cf - source assemblies original
"""
    with tempfile.TemporaryFile() as pristine:
        original, manifest_sha = inputs(pristine)
        add_packages(pristine)
        sdk(images, phase="build", net="none", script=build, input_file=pristine, output=built, timeout=660)
        require(0 < built.seek(0, 2) < 2_147_483_648, "build-size")
        built.seek(0)
        members = inspect_build(built, original, manifest_sha)
        emit("compiled", sha256=hashlib.file_digest(built, "sha256").hexdigest(), network="none",
             services=0, advisoryScope="separate-check-required")
        built.seek(0)
        return members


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


def trx_result(raw, discovered, group):
    require(0 < len(raw) < 16_777_216 and b"<!DOCTYPE" not in raw.upper() and b"\0" not in raw, "invalid-test-log")
    xml = ElementTree.fromstring(raw)
    definitions = xml.findall("./{*}TestDefinitions/{*}UnitTest")
    results = xml.findall("./{*}Results/{*}UnitTestResult")
    expected = GROUPS[group][1]
    require(len(xml.findall("./{*}Results")) == len(xml.findall("./{*}TestDefinitions")) == 1 and
            len(xml.find("./{*}Results")) == len(results) and
            len(xml.find("./{*}TestDefinitions")) == len(definitions), "unexpected-results")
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
    failed, observed = collections.Counter(), collections.Counter()
    for row in results:
        uid = row.get("testId")
        require(uid in tests, "duplicate-or-unbound-result")
        execution, case, label = tests.pop(uid)
        require(execution == row.get("executionId") and sha(row.get("testName", "").encode()) == label, "test-id")
        observed[case[0]] += 1
        if row.get("outcome") != "Passed":
            failed[case[0]] += 1
    # No parameter values, error messages, identifiers, credentials or unreviewed text.
    emit("cases", group=group, expected=len(discovered), rows=len(results),
         passed=len(results)-sum(failed.values()), trx=sha(raw), labels=fingerprint(sorted(labels.values())),
         methods=[dict(id=sha(name.encode()), rows=observed[name], failed=failed[name]) for name in expected])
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


# The reviewed SDK image is also the source for the host test runtime. No container gets a Docker socket.
SERVICE_LABEL = "org.ghaylstack.ticket-fixture"
SERVICE_PORTS = {"postgres": "5432/tcp", "rustfs": "9000/tcp"}


def export_sdk(images, destination):
    destination.mkdir(mode=0o700)
    with create("sdk", images, net="none", user="1654:1654", memory=1024,
                roots={"/tmp": "mode=1777,exec,size=64m"}, entry="/bin/bash", args=("-ec", "true")) as ident:
        docker("cp", ident + ":/usr/share/dotnet/.", str(destination), step="runtime-copy",
               limit=2 << 30, timeout=150)
    binary = destination / "dotnet"
    require(binary.is_file() and not binary.is_symlink() and os.access(binary, os.X_OK), "sdk-export")
    return binary


@contextlib.contextmanager
def runtime_files(built, members):
    # MVC embeds this exact path. Never merge into an existing directory or follow archive links.
    root = Path("/tmp/source")
    root.mkdir(mode=0o700, exist_ok=False)
    identity = root.stat().st_ino
    try:
        built.seek(0)
        copied = set()
        with tarfile.open(fileobj=built, mode="r:") as archive:
            for entry in archive:
                name = safe_path(entry.name)
                if entry.isdir() or name in ("assemblies", "original"):
                    continue
                require(name.startswith("source/") and name in members and name not in copied, "runtime-path")
                check_member(entry, name)
                target = root / name[7:]
                target.parent.mkdir(parents=True, exist_ok=True)
                with archive.extractfile(entry) as file, target.open("xb") as local:
                    shutil.copyfileobj(file, local, 1024 * 1024)
                with target.open("rb") as local:
                    require(hashlib.file_digest(local, "sha256").hexdigest() == members[name], "runtime-bytes")
                target.chmod(0o700 if entry.mode & 0o111 else 0o600)
                copied.add(name)
        require(copied == members.keys() - {"original", "assemblies"}, "runtime-count")
        yield root
    finally:
        require(not root.is_symlink() and root.stat().st_ino == identity and shutil.rmtree.avoids_symlink_attacks,
                "temporary-ownership")
        shutil.rmtree(root)


def label_ids(token):
    raw = docker("container", "ls", "--all", "--quiet", "--no-trunc",
                 "--filter", "label=" + SERVICE_LABEL + "=" + token, timeout=12).stdout
    ids = raw.decode().split()
    require(len(ids) <= 2 and all(HEX.fullmatch(x) for x in ids), "fixture-count")
    return ids


def identity_of(row, identifier, token, network):
    require(row["Id"] == identifier and row["Config"]["Labels"].get(SERVICE_LABEL) == token, "fixture-id")
    keys = [key for key in SERVICE_PORTS if row["Image"] in PINNED[key]["digests"]]
    require(len(keys) == 1, "fixture-image")
    key = keys[0]
    ref = row["Config"]["Image"]
    require(ref.rsplit("@", 1)[-1] in PINNED[key]["digests"], "fixture-pin")
    if row.get("ImageManifestDescriptor"):
        require(row["ImageManifestDescriptor"]["digest"] == PINNED[key]["digests"][1], "fixture-platform")
    host = row["HostConfig"]
    require(host["NetworkMode"] == network and host["AutoRemove"] and
            not host["Privileged"] and not host["PublishAllPorts"] and
            not any(host.get(k) for k in ("Binds", "VolumesFrom", "Devices", "CapAdd", "GroupAdd", "PidMode")),
            "fixture-scope")
    require(host["Memory"] == 1024**3 and host["PidsLimit"] == 256 and
            host.get("SecurityOpt") in (["no-new-privileges:true"], ["no-new-privileges"]), "fixture-limit")
    require(all(m["Type"] == "volume" and m["Destination"] in PINNED[key]["volumes"]
                for m in row.get("Mounts", [])), "fixture-mount")
    port = SERVICE_PORTS[key]
    require(set(host["PortBindings"]) == {port} and len(host["PortBindings"][port]) == 1 and
            host["PortBindings"][port][0]["HostIp"] == "127.0.0.1", "fixture-localhost")
    return key


def observe(token, network, seen):
    for ident in label_ids(token):
        if ident in seen:
            continue
        result = docker("container", "inspect", ident, timeout=12, strict=False)
        if result.returncode:
            continue  # A very short-lived container fails the complete observation check below.
        row, = json.loads(result.stdout)
        key = identity_of(row, ident, token, network)
        if not row["State"]["Running"]:
            continue
        bindings = {p: addresses for p, addresses in (row["NetworkSettings"]["Ports"] or {}).items() if addresses}
        require(set(bindings) == {SERVICE_PORTS[key]}, "fixture-ports")
        address, = bindings[SERVICE_PORTS[key]]
        require(address["HostIp"] == "127.0.0.1" and 0 < int(address["HostPort"]) <= 65535, "fixture-mapping")
        require(key not in seen.values(), "duplicate-service")
        seen[ident] = key
        emit("observed", service=key, manifest=IMAGES[key].split("@")[1], loopback=True)


@contextlib.contextmanager
def fixture_network(token):
    network = "ghayl-check-" + token
    label = SERVICE_LABEL + "=" + token
    options = {"com.docker.network.bridge.host_binding_ipv4": "127.0.0.1",
               "com.docker.network.bridge.enable_icc": "false",
               "com.docker.network.bridge.enable_ip_masquerade": "false"}
    require(not label_ids(token), "existing-fixtures")
    try:
        arguments = [arg for k, v in options.items() for arg in ("--opt", k + "=" + v)]
        ident = docker("network", "create", "--driver", "bridge", "--label", label,
                       *arguments, network, step="fixture-network").stdout.decode().strip()
        require(HEX.fullmatch(ident), "network-id")
        row = inspect("network", ident)
        require(row["Name"] == network and row["Driver"] == "bridge" and row["Labels"].get(SERVICE_LABEL) == token
                and all(row["Options"].get(k) == v for k, v in options.items()) and not row["Containers"],
                "fixture-network")
        yield network
    finally:
        for identifier in label_ids(token):
            result = docker("container", "inspect", identifier, strict=False)
            if result.returncode == 0:
                row, = json.loads(result.stdout)
                require(row["Id"] == identifier and row["Config"]["Labels"].get(SERVICE_LABEL) == token and
                        any(row["Image"] in PINNED[k]["digests"] for k in SERVICE_PORTS), "cleanup-id")
                docker("container", "rm", "--force", "--volumes", identifier, timeout=20, strict=False)
        require(not label_ids(token), "fixture-cleanup")
        ids = docker("network", "ls", "--quiet", "--no-trunc", "--filter", "label=" + label).stdout.decode().split()
        require(len(ids) <= 1, "network-count")
        for ident in ids:
            require(HEX.fullmatch(ident), "cleanup-net-id")
            row = inspect("network", ident)
            require(row["Name"] == network and row["Labels"].get(SERVICE_LABEL) == token
                    and not row["Containers"], "cleanup-net-owner")
            docker("network", "rm", ident, timeout=15)
        require(not docker("network", "ls", "--quiet", "--filter", "label=" + label).stdout.strip(),
                "network-cleanup")
        emit("cleanup", services=0, networks=0)


def test_process(group, discovered, binary, run, source, network, token):
    # Only this reviewed process needs the host's local Docker API. Service containers have no host mounts.
    home, tmp, reports = (run / p for p in ("home", "scratch", "reports"))
    for folder in (home, tmp, reports):
        folder.mkdir(mode=0o700)
    env = dict(HOME=str(home), TMPDIR=str(tmp), LANG="C.UTF-8", CI="1", PATH=str(binary.parent) + ":/usr/bin:/bin",
               DOTNET_ROOT=str(binary.parent), DOTNET_CLI_HOME=str(home), DOTNET_PROCESSOR_COUNT="2",
               DOTNET_GENERATE_ASPNET_CERTIFICATE="false", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true", DOTNET_EnableDiagnostics="0",
               AWS_EC2_METADATA_DISABLED="true", DOCKER_HOST="unix:///var/run/docker.sock",
               TESTCONTAINERS_HOST_OVERRIDE="127.0.0.1", TESTCONTAINERS_RYUK_DISABLED="true",
               TESTCONTAINERS_RYUK_CONTAINER_PRIVILEGED="false", TESTCONTAINERS_REUSE_ENABLE="false",
               GN_TEST_POSTGRES_IMAGE=IMAGES["postgres"], GN_TEST_RUSTFS_IMAGE=IMAGES["rustfs"],
               GN_TEST_NETWORK=network, GN_TEST_RUN=token)
    project, expected = GROUPS[group]
    expression = "|".join("FullyQualifiedName=" + name for name in expected)
    require(sha(expression.encode()) == CONTRACT["selector"], "filter")
    with contextlib.chdir(source):
        require(command([str(binary), "--version"], extra=env, step="host-sdk").stdout.strip() == b"11.0.101",
                "host-sdk-version")
    argv = [str(binary), "vstest", library_for(project), "--TestCaseFilter:" + expression,
            "--Logger:trx;LogFileName=cases.trx", "--ResultsDirectory:" + str(reports)]
    seen = {}
    deadline = time.monotonic() + 520
    with subprocess.Popen(argv, env=env, cwd=source, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                          stderr=subprocess.DEVNULL, start_new_session=True) as child:
        try:
            while child.poll() is None:
                require(time.monotonic() < deadline, "test-deadline")
                if len(seen) < 2:
                    observe(token, network, seen)
                time.sleep(0.8)
        finally:
            if child.poll() is None:
                with contextlib.suppress(ProcessLookupError):
                    os.killpg(child.pid, signal.SIGKILL)
                child.wait(timeout=6)
    require(set(seen.values()) == set(SERVICE_PORTS), "unobserved-fixture")
    report = reports / "cases.trx"
    require(report.is_file() and not report.is_symlink(), "test-report")
    with report.open("rb") as f:
        trx_result(f.read(16 << 20), discovered, group)
    require(child.returncode == 0, "test-exit")


def main():
    approved_job(os.environ)
    require(sys.platform == "linux" and Path("/var/run/docker.sock").is_socket() and os.geteuid() != 0, "engine")
    require(shutil.disk_usage(tempfile.gettempdir()).free > 7 * 1024**3, "disk-headroom")
    available = re.search(r"^MemAvailable:\s+(\d+) kB", Path("/proc/meminfo").read_text(encoding="ascii"), re.M)
    require(available and int(available[1]) > 7 * 1024**2, "memory-headroom")
    def interrupted(_signal, _frame):
        raise Refusal("job-interrupted")
    os.umask(0o077)
    signal.signal(signal.SIGTERM, interrupted)
    signal.signal(signal.SIGALRM, interrupted)
    signal.alarm(44 * 60)
    images = acquire()
    group, = GROUPS.keys()
    with tempfile.TemporaryFile() as built, tempfile.TemporaryDirectory() as private:
        run = Path(private)
        members = compile_subject(images, built)
        discovered = discover(group, images, built)
        binary = export_sdk(images, run / "dotnet")
        token = secrets.token_hex(16)
        with runtime_files(built, members) as source, fixture_network(token) as network:
            test_process(group, discovered, binary, run, source, network, token)
    signal.alarm(0)
    emit("complete", sha=SUBJECT, tree=TREE, group=group, passed=sum(GROUPS[group][1].values()))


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
