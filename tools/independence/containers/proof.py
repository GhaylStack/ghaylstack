"""Exercise a pinned Compose deployment on a fresh GitHub-hosted Linux runner."""

import json
import os
import re
import secrets
import subprocess
import sys
import tempfile
import time
from pathlib import Path

from probes import HOSTS, exercise, require

REPOSITORY = "GhaylStack/ghaylstack"
BRANCH = "refs/heads/codex/qa-container-proof"
BUILDS = (
    "api",
    "migrator",
    "admin",
    "dashboard",
    "postgres",
    "redis",
    "rustfs",
    "rustfs-init",
    "mailpit",
    "caddy",
    "scanner",
)
PUBLIC_URLS = ("GHAYL_S3_PUBLIC_URL", "GHAYL_ADMIN_URL", "GHAYL_DASHBOARD_URL", "GHAYL_API_URL")
JOBS = {"config-check", "rustfs-init", "migrator"}
SERVICES = set(BUILDS) | JOBS
HEALTH = {"postgres", "redis", "rustfs", "mailpit", "scanner"}
VOLUMES = {"pg18_alpine_data", "redis_data", "rustfs_data", "caddy_data", "caddy_config"}
BIN = {"PATH": "/usr/bin:/bin", "LANG": "C.UTF-8"}
SCAN_RULE = "/var/lib/clamav/ghayl-proof.hsb"
OVERLAY = """networks:
  default:
    internal: true
  edge:
    internal: true
services:
""" + "".join(f'  {name}:\n    restart: "no"\n    ports: !reset []\n' for name in sorted(SERVICES) if name != 'scanner') + """  scanner:
    restart: "no"
    ports: !reset []
    volumes:
      - type: bind
        source: ${HOME}/ghayl-proof.hsb
        target: /var/lib/clamav/ghayl-proof.hsb
        read_only: true
        bind:
          create_host_path: false
"""


def emit(step, ok, **fields):
    print(json.dumps({"step": step, "ok": ok, **fields}, separators=(",", ":")), flush=True)


def failure(step, error):
    # Classify using a small allowlist. Never relay command text, logs or exceptions.
    fields = {"timeout": isinstance(error, subprocess.TimeoutExpired)}
    if isinstance(error, subprocess.CalledProcessError):
        fields["exit"] = error.returncode
        diagnostic = (error.stderr or b"").lower()
        # Report fixed categories only, even for malformed or untrusted tool output.
        if step in ("isolation", "compose-config", "engine-checks", "startup", "cleanup"):
            markers = (
                "unknown flag", "unrecognized", "is not a docker command", "not installed",
                "network", "volume", "compose", "port", "interpolation", "not set", "required",
                "no such file", "cannot connect", "must be", "mapping", "reset", "unknown command",
                "no matching", "incompatible", "failed to read", "permission denied", "image", "env file",
                "invalid", "cannot parse", "docker daemon", "template", "undefined", "unsupported",
                "yaml", "not found", "configured", "cannot", "name", "denied", "context", "socket",
                "address", "endpoint", "dependency", "service", "cannot start", "not running",
            )
            fields["markers"] = [m for m in markers if m.encode() in diagnostic]
            # Only schema keys explicitly listed by the public Compose model, never values.
            for key in PUBLIC_URLS:
                if key.lower().encode() in diagnostic:
                    fields.setdefault("public_url_keys", []).append(key)
            fields["resources"] = [name for name in sorted(SERVICES) if name.encode() in diagnostic]
        for text, category in (
            (b"no space left", "disk"),
            (b"too many requests", "throttling"),
            (b"unable to select packages", "apk"),
            (b"manifest unknown", "manifest"),
            (b"failed to resolve source metadata", "registry"),
            (b"npm error", "npm"),
            (b"error nu", "nuget"),
            (b"error cs", "compiler"),
            (b"unhealthy", "health"),
            (b"timed out", "timeout"),
            (b"connection reset", "connection"),
        ):
            if text in diagnostic:
                fields["category"] = category
                break
    tb = None if step == "source" else error.__traceback__
    while tb:
        filename = Path(tb.tb_frame.f_code.co_filename).name
        if filename in ("proof.py", "probes.py"):
            fields.setdefault("frames", []).append((filename, tb.tb_lineno))
        tb = tb.tb_next
    emit(step, False, **fields)


def verify_event(env, payload):
    expected = {
        "GITHUB_ACTIONS": "true",
        "GITHUB_SERVER_URL": "https://github.com",
        "RUNNER_ENVIRONMENT": "github-hosted",
        "RUNNER_OS": "Linux",
        "GITHUB_EVENT_NAME": "push",
        "GITHUB_REF": BRANCH,
        "GITHUB_REPOSITORY": REPOSITORY,
    }
    require(all(env.get(k) == v for k, v in expected.items()))
    for key in ("GITHUB_SHA", "CANDIDATE_SHA"):
        require(re.fullmatch("[0-9a-f]{40}", env[key]) and int(env[key], 16) != 0)
    repo = payload["repository"]
    require(repo["full_name"] == REPOSITORY and repo["visibility"] == "public")
    require(repo["private"] is False and payload["deleted"] is False)
    require(payload["ref"] == BRANCH and payload["after"] == env["GITHUB_SHA"])


def verify_checkouts():
    env = os.environ
    verify_event(env, json.loads(Path(env["GITHUB_EVENT_PATH"]).read_bytes()))
    workspace = Path(env["GITHUB_WORKSPACE"]).resolve(strict=True)
    require(Path.cwd() == workspace and sys.platform == "linux")
    require(Path(__file__).resolve().parents[3] == workspace / "driver")
    for name, key in (("driver", "GITHUB_SHA"), ("candidate", "CANDIDATE_SHA")):
        tree = workspace / name
        require(tree.resolve(strict=True) == tree and (tree / ".git").is_dir())

        def git(*args):
            return subprocess.run(
                ["/usr/bin/git", *args], cwd=tree, env=BIN, timeout=45, check=True, capture_output=True
            ).stdout.strip()

        require(git("rev-parse", "HEAD") == env[key].encode())
        require(not git("status", "--porcelain", "--ignored", "--untracked-files=all"))
    emit("source", True, driver=env["GITHUB_SHA"], candidate=env["CANDIDATE_SHA"])
    return workspace / "candidate"


def fresh_env(scratch, project):
    # Whitelist the environment. No runner credentials, Docker context, ~/.docker or .env.
    values = {
        **BIN,
        "HOME": str(scratch),
        "DOCKER_CONFIG": str(scratch / "docker"),
        "COMPOSE_PROJECT_NAME": project,
        "COMPOSE_DISABLE_ENV_FILE": "1",
        "COMPOSE_PARALLEL_LIMIT": "2",
        "DOCKER_BUILDKIT": "1",
        "GHAYL_ACME_EMAIL": "qa@example.invalid",
        "GHAYL_DEFAULT_TENANT": "root",
        "GHAYL_DEFAULT_LANGUAGE": "ar",
        "GHAYL_ADMIN_INACTIVITY_IDLE_MS": "420000",
        "GHAYL_DASHBOARD_INACTIVITY_IDLE_MS": "660000",
        "GHAYL_INACTIVITY_WARNING_MS": "45000",
        "GHAYL_REDIS_KEY_PREFIX": project,
        "GHAYL_SMTP_HOST": "mailpit",
        "GHAYL_PROXY_IP": "172.30.241.2",
        "GHAYL_EDGE_SUBNET": "172.30.241.0/24",
        "POSTGRES_PASSWORD": secrets.token_hex(24),
        "REDIS_PASSWORD": secrets.token_hex(24),
        "RUSTFS_ACCESS_KEY": secrets.token_hex(10),
        "RUSTFS_SECRET_KEY": secrets.token_hex(20),
        "JWT_SIGNING_KEY": secrets.token_hex(48),
        "HANGFIRE_USERNAME": secrets.token_hex(10),
        "HANGFIRE_PASSWORD": secrets.token_hex(24),
        "SEED_ADMIN_PASSWORD": secrets.token_hex(20) + "!Az4",
    }
    for name, host in HOSTS.items():
        values[f"GHAYL_{name.upper()}_DOMAIN"] = host
        suffix = "S3_PUBLIC" if name == "s3" else name.upper()
        values[f"GHAYL_{suffix}_URL"] = f"https://{host}"
    return values


def isolated_networks(name, attached):
    if name == "scanner":
        return attached == {"scan"}
    if name == "api":
        return attached == {"default", "scan", "edge"}
    return bool(attached) and attached <= {"default", "edge"}


def validate_model(model, root, env):
    """Check the resolved contract before allowing build, up or down."""
    project = env["COMPOSE_PROJECT_NAME"]
    require(re.fullmatch("proof[0-9a-f]{24}", project) and model["name"] == project)
    require(set(model["services"]) == SERVICES)
    require(not model.get("secrets") and not model.get("configs"))
    for kind, names in (("networks", {"default", "edge", "scan"}), ("volumes", VOLUMES)):
        require(set(model[kind]) == names)
        for key, item in model[kind].items():
            require(item["name"] == f"{project}_{key}")
            require(not item.get("external") and not item.get("driver_opts"))
            if kind == "networks":
                require(item.get("driver", "bridge") == "bridge" and item.get("internal") is True)
            else:
                require(item.get("driver", "local") == "local")

    deploy = root / "deploy/docker"
    binds = {deploy / "Caddyfile", deploy / "postgres-init", deploy / "maintenance/check-environment.sh"}
    for name, service in model["services"].items():
        require(not service.get("ports") and service.get("restart", "no") == "no")
        for key in (
            "privileged",
            "cap_add",
            "devices",
            "pid",
            "ipc",
            "container_name",
            "extra_hosts",
            "volumes_from",
            "env_file",
            "post_start",
            "pre_stop",
            "secrets",
            "configs",
            "userns_mode",
            "runtime",
            "provider",
            "external_links",
            "use_api_socket",
        ):
            require(not service.get(key))
        if name == "config-check":
            require(service.get("network_mode") == "none")
        else:
            require(not service.get("network_mode"))
            require(isolated_networks(name, set(service["networks"])))
        if name == "scanner":
            require(service["user"] == "clamav" and service["read_only"] is True)
            require(service.get("cap_drop") == ["ALL"] and service.get("security_opt") == ["no-new-privileges:true"])
            require(len(service.get("volumes", [])) == 1)
            require(not service.get("command") and not service.get("entrypoint"))
        require(service["image"].startswith((project + "-", project + "/")))
        build = service["build"]
        context = Path(build["context"]).resolve(strict=True)
        require(context.is_relative_to(root))
        require((context / build.get("dockerfile", "Dockerfile")).resolve(strict=True).is_relative_to(root))
        for key in (
            "args",
            "ssh",
            "secrets",
            "network",
            "additional_contexts",
            "tags",
            "outputs",
            "privileged",
            "entitlements",
            "cache_to",
            "cache_from",
            "dockerfile_inline",
        ):
            require(not build.get(key))
        for mount in service.get("volumes", []):
            if name == "scanner":
                rule = Path(env["HOME"]) / "ghayl-proof.hsb"
                require(mount["type"] == "bind" and mount["read_only"] and mount["target"] == SCAN_RULE)
                require(Path(mount["source"]) == rule and not rule.is_symlink())
            elif mount["type"] == "bind":
                require(mount.get("read_only") and Path(mount["source"]).resolve(strict=True) in binds)
            else:
                require(mount["type"] == "volume" and mount["source"] in VOLUMES)

    services = model["services"]
    # The isolated preflight and web bundles have no use for deployment secrets.
    public = {key: env[key] for key in PUBLIC_URLS}
    require(services["config-check"]["environment"] == {**public, "GHAYL_WEB_REQUIRED": "1"})
    for name in ("admin", "dashboard"):
        expected = {
            "GHAYL_API_URL": env["GHAYL_API_URL"],
            "GHAYL_DEFAULT_TENANT": env["GHAYL_DEFAULT_TENANT"],
            "GHAYL_DEFAULT_LANGUAGE": env["GHAYL_DEFAULT_LANGUAGE"],
            "GHAYL_INACTIVITY_IDLE_MS": env[f"GHAYL_{name.upper()}_INACTIVITY_IDLE_MS"],
            "GHAYL_INACTIVITY_WARNING_MS": env["GHAYL_INACTIVITY_WARNING_MS"],
        }
        if name == "admin":
            expected["GHAYL_DASHBOARD_URL"] = env["GHAYL_DASHBOARD_URL"]
        require(services[name]["environment"] == expected)
    for name in ("api", "migrator"):
        runtime = services[name]["environment"]
        require(runtime["DOTNET_ENVIRONMENT"] == "Production")
        require(
            runtime["DatabaseOptions__ConnectionString"]
            == "Host=postgres;Database=ghaylstack-db;Username=ghaylstack;Password="
            + env["POSTGRES_PASSWORD"]
            + ";GSS Encryption Mode=Disable"
        )
        require(runtime["CachingOptions__Redis"] == "redis,password=" + env["REDIS_PASSWORD"])
        require(runtime.get("CachingOptions__KeyPrefix") == env["GHAYL_REDIS_KEY_PREFIX"] == project)
        require(runtime["Seed__DefaultAdminPassword"] == env["SEED_ADMIN_PASSWORD"])
    require(services["migrator"]["command"] == ["apply", "--seed"])
    api = services["api"]["environment"]
    require(api["Files__Scanner__Host"] == "scanner" and api["Files__Scanner__Port"] == "3310")
    require(services["api"]["depends_on"]["scanner"]["condition"] == "service_healthy")
    require(api.get("RealtimeOptions__UnprefixedChannel") == "ghayl-signalr")
    require(api.get("Files__PublicDelivery__Origin") == public["GHAYL_API_URL"])
    require(api.get("Storage__S3__PresignServiceUrl") == public["GHAYL_S3_PUBLIC_URL"])
    for index, key in enumerate(("GHAYL_ADMIN_URL", "GHAYL_DASHBOARD_URL")):
        require(api.get(f"CorsOptions__AllowedOrigins__{index}") == public[key])
        require(api.get(f"FrontendOptions__AllowedOrigins__{index}") == public[key])
    require(api.get("FrontendOptions__DefaultOrigin") == public["GHAYL_DASHBOARD_URL"])
    require(api["Storage__S3__ServiceUrl"] == "http://rustfs:9000")
    require(api["MailOptions__Smtp__Host"] == "mailpit" and api["AllowedHosts"] == HOSTS["api"])
    require(api["TrustedProxyOptions__KnownProxies__0"] == env["GHAYL_PROXY_IP"])


class Deployment:
    def __init__(self, root, scratch):
        self.root = root
        self.project = "proof" + secrets.token_hex(12)
        self.env = fresh_env(scratch, self.project)
        (scratch / "docker").mkdir(mode=0o700)
        empty, isolated = scratch / "empty", scratch / "isolation.yml"
        empty.touch(mode=0o600)
        # The only additional scanner mount is a read-only hash of a harmless, local proof PDF.
        from managed import proof_signature
        rule = scratch / "ghayl-proof.hsb"
        rule.write_bytes(proof_signature())
        rule.chmod(0o444)
        isolated.write_text(OVERLAY, encoding="utf-8")
        folder = root / "deploy/docker"
        self.compose = [
            "compose",
            "--ansi",
            "never",
            "-p",
            self.project,
            "--env-file",
            str(empty),
            "--profile",
            "mail-catcher",
            "-f",
            str(folder / "docker-compose.yml"),
            "-f",
            str(folder / "docker-compose.https.yml"),
            "-f",
            str(isolated),
        ]
        self.phase = "isolation"
        self.images = {}

    def docker(self, *args, data=None, timeout=45):
        return subprocess.run(
            ["/usr/bin/docker", "--host=unix:///var/run/docker.sock", *args],
            input=data,
            cwd=self.root,
            env=self.env,
            capture_output=True,
            check=True,
            timeout=timeout,
        ).stdout

    def ensure_unused(self):
        for kind in ("container", "volume", "network"):
            extra = ["-a"] if kind == "container" else []
            ids = self.docker(
                kind, "ls", *extra, "-q", "--filter", f"label=com.docker.compose.project={self.project}"
            )
            require(not ids.strip())
        require(self.project.encode() not in self.docker("volume", "ls", "--format", "{{.Name}}"))
        require(self.project.encode() not in self.docker("network", "ls", "--format", "{{.Name}}"))

    def build(self):
        self.phase = "compose-config"
        model = json.loads(self.docker(*self.compose, "config", "--format", "json"))
        self.phase = "model"
        validate_model(model, self.root, self.env)
        self.phase = "engine-checks"
        self.ensure_unused()
        require(self.project.encode() not in self.docker("image", "ls", "--format", "{{.Repository}}"))
        emit("isolation", True)
        # A failed dependency should not hide independent image results.
        for name in BUILDS:
            self.phase = "build-" + name
            started = time.monotonic()
            try:
                self.docker(*self.compose, "build", name, timeout=1200)
            except subprocess.CalledProcessError as error:
                failure(self.phase, error)
                continue
            tag = model["services"][name]["image"]
            image = self.docker("image", "inspect", "--format", "{{.Id}}", tag).decode().strip()
            require(re.fullmatch("sha256:[a-f0-9]{64}", image))
            self.images[name] = image
            emit(self.phase, True, seconds=round(time.monotonic() - started), image=image)
        self.phase = "images"
        require(set(self.images) == set(BUILDS))
        self.images["config-check"] = self.images["redis"]

    def containers(self, *, startup=False):
        ids = self.docker(*self.compose, "ps", "-a", "-q").decode().split()
        require(len(ids) == len(SERVICES) and all(re.fullmatch("[0-9a-f]{12,64}", x) for x in ids))
        found = {}
        for item in json.loads(self.docker("container", "inspect", *ids)):
            labels = item["Config"]["Labels"]
            name = labels["com.docker.compose.service"]
            require(labels["com.docker.compose.project"] == self.project)
            require(item["Image"] == self.images[name] and not item["RestartCount"])
            require(not item["HostConfig"]["Privileged"] and not item["HostConfig"]["PortBindings"])
            if name in ("api", "migrator", "scanner"):
                require(item["Config"]["User"].split(":")[0] not in ("", "root", "0"))
            state = item["State"]
            if name in JOBS:
                require(state["Status"] == "exited" and state["ExitCode"] == 0)
            else:
                require(state["Status"] == "running")
                attached = set(item["NetworkSettings"]["Networks"])
                require(all(key.startswith(self.project + "_") for key in attached))
                require(isolated_networks(name, {key.removeprefix(self.project + "_") for key in attached}))
                if name == "scanner":
                    require(item["HostConfig"]["ReadonlyRootfs"] and item["HostConfig"]["CapDrop"] == ["ALL"])
                    require(item["Config"]["User"] == "clamav")
                if name in HEALTH:
                    if startup and state["Health"]["Status"] == "starting":
                        return None
                    require(state["Health"]["Status"] == "healthy")
            found[name] = item["Id"]
        require(set(found) == SERVICES)
        return found

    def report_states(self):
        ids = self.docker(*self.compose, "ps", "-a", "-q").decode().split()
        require(ids and len(ids) <= len(SERVICES) and all(re.fullmatch("[0-9a-f]{12,64}", x) for x in ids))
        for item in json.loads(self.docker("container", "inspect", *ids)):
            labels = item["Config"]["Labels"]
            name = labels["com.docker.compose.service"]
            require(labels["com.docker.compose.project"] == self.project and name in SERVICES)
            state = item["State"]
            status, code = state["Status"], state["ExitCode"]
            require(status in ("created", "running", "paused", "restarting", "removing", "exited", "dead"))
            require(type(code) is int and 0 <= code <= 255)
            emit("diagnostic-" + name, False, status=status, exit=code)

    def deploy(self):
        self.phase = "startup"
        self.docker(*self.compose, "up", "-d", "--pull", "never", "--no-build", timeout=480)
        self.phase = "runtime"
        names = {self.project + "_" + k for k in ("default", "edge", "scan")}
        networks = json.loads(self.docker("network", "inspect", *sorted(names)))
        require({network["Name"] for network in networks} == names)
        require(all(network["Internal"] and network["Driver"] == "bridge" for network in networks))
        deadline = time.monotonic() + 60
        while (ids := self.containers(startup=True)) is None:
            require(time.monotonic() < deadline)
            time.sleep(2)
        isolated = next(n for n in networks if n["Name"] == self.project + "_scan")
        require(set(isolated["Containers"]) == {ids["api"], ids["scanner"]})
        emit("scan-isolation", True)
        emit(self.phase, True, containers=len(ids), successful_jobs=len(JOBS))
        for step, check in exercise(self.docker, ids, self.env):
            self.phase = step
            check()
            emit(step, True)
        self.phase = "stability"
        require(self.containers() == ids)
        emit(self.phase, True)

    def run(self):
        self.build()
        self.ensure_unused()
        try:
            self.deploy()
        except Exception:
            try:
                self.report_states()
            except Exception:
                emit("diagnostic-unavailable", False)
            raise
        finally:
            failed_at = self.phase
            self.phase = "cleanup"
            self.docker(*self.compose, "down", "--volumes", "--timeout", "10", timeout=150)
            self.ensure_unused()
            emit(self.phase, True)
            self.phase = failed_at


def main():
    job = None
    try:
        root = verify_checkouts()
        with tempfile.TemporaryDirectory(prefix="container-proof-") as folder:
            job = Deployment(root, Path(folder))
            job.run()
    except Exception as error:
        failure(job.phase if job else "source", error)
        return 1
    emit("complete", True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
