"""Black-box probes. All requests originate inside the isolated containers."""

import json
import re
import subprocess
import time
from functools import partial

HOSTS = {k: k + ".localhost" for k in ("api", "admin", "dashboard", "s3")}
CA = "/data/caddy/pki/authorities/local/root.crt"
TOKEN = "/api/v1/identity/token/issue"
PROFILE = "/api/v1/identity/profile"
EMAIL = "admin@root.com"


def require(condition):
    if not condition:
        raise ValueError("contract")


def request(run, edge, name, path, *, method="GET", http=False, headers=(), data=None, token=None):
    # Never follow redirects, resolve an arbitrary domain or use host trust settings.
    require(re.fullmatch(r"/[a-zA-Z0-9/_\-.]*", path) and ".." not in path and "//" not in path)
    host = HOSTS[name]
    scheme, port = ("http", 80) if http else ("https", 443)
    args = [
        "exec",
        "-i",
        edge,
        "curl",
        "-q",
        "--silent",
        "--include",
        "--http1.1",
        "--noproxy",
        "*",
        "--max-time",
        "10",
        "--max-filesize",
        "8388608",
        "--resolve",
        f"{host}:{port}:127.0.0.1",
        "--request",
        method,
    ]
    if not http:
        args += ["--cacert", CA]
    for header in headers:
        args += ["--header", header]
    if data is not None:
        require(name == "api" and path == TOKEN and not http and token is None)
        args += ["--header", "Content-Type: application/json", "--data-binary", "@-"]
    if token is not None:
        require(name == "api" and path == PROFILE and not http)
        require(re.fullmatch(r"[\w-]+\.[\w-]+\.[\w-]+", token, re.ASCII))
        args += ["--header", "@-"]
        data = f"Authorization: Bearer {token}\n".encode()
    raw = run(*args, f"{scheme}://{host}{path}", data=data, timeout=15)
    head, separator, body = raw.partition(b"\r\n\r\n")
    require(separator)
    status, *lines = head.decode("latin-1").split("\r\n")
    result = {}
    for line in lines:
        key, _, value = line.partition(":")
        key = key.lower()
        require(key != "access-control-allow-origin" or key not in result)
        result[key] = value.strip()
    return int(status.split()[1]), result, body


def ready(get):
    deadline = time.monotonic() + 150
    while True:
        try:
            status, _, _ = get("api", "/health/ready")
            if status == 200:
                return
        except (subprocess.CalledProcessError, subprocess.TimeoutExpired):
            pass  # Caddy may still be generating its local CA or the API may be booting.
        require(time.monotonic() < deadline)
        time.sleep(3)


def surfaces(get):
    for name, host in HOSTS.items():
        code, headers, _ = get(name, "/", http=True)
        require(code in (301, 308) and headers["location"] == f"https://{host}/")
    for name, path in (("api", "/health/live"), ("s3", "/health")):
        code, headers, _ = get(name, path)
        require(code == 200 and "max-age=" in headers["strict-transport-security"])


def frontend(get, name):
    status, headers, body = get(name, "/")
    require(status == 200 and headers["content-type"].startswith("text/html"))
    script = re.search(
        r"""<script\b[^>]*\bsrc=["'](?:\./|/)?(assets/[\w.-]+\.js)["']""", body.decode(), re.ASCII
    )
    require(script)
    status, headers, bundle = get(name, "/" + script[1])
    require(status == 200 and "javascript" in headers["content-type"] and len(bundle) > 100)
    status, _, body = get(name, "/config.json")
    require(status == 200)
    config = json.loads(body)
    require(config["apiBase"] == "https://" + HOSTS["api"] and config["defaultTenant"] == "root")
    require(config.get("defaultLanguage") == "ar" and config.get("inactivityWarningMs") == 45000)
    require(config.get("inactivityIdleMs") == {"admin": 420000, "dashboard": 660000}[name])
    if name == "admin":
        require(config["dashboardUrl"] == "https://" + HOSTS["dashboard"])
    else:
        require("dashboardUrl" not in config)


def origins(get):
    for name in ("admin", "dashboard", "unlisted"):
        origin = "https://" + HOSTS.get(name, "unlisted.invalid")
        status, headers, _ = get(
            "api",
            TOKEN,
            method="OPTIONS",
            headers=(
                "Origin: " + origin,
                "Access-Control-Request-Method: POST",
                "Access-Control-Request-Headers: tenant,content-type",
            ),
        )
        require(status in (200, 204))
        allowed = headers.get("access-control-allow-origin")
        require(allowed == (None if name == "unlisted" else origin))


def auth(get, password):
    tenant = ("tenant: root",)
    require(get("api", PROFILE, headers=tenant)[0] == 401)
    status, _, body = get(
        "api",
        TOKEN,
        method="POST",
        headers=tenant,
        data=json.dumps({"email": EMAIL, "password": password}).encode(),
    )
    require(status == 200)
    token = json.loads(body)["accessToken"]
    require(isinstance(token, str) and token)
    status, _, body = get("api", PROFILE, headers=tenant, token=token)
    require(status == 200 and json.loads(body)["email"].casefold() == EMAIL)
    return token


def database(run, ids):
    result = run(
        "exec",
        ids["postgres"],
        "psql",
        "-XAt",
        "-U",
        "ghaylstack",
        "-d",
        "ghaylstack-db",
        "-c",
        "SELECT current_setting('server_version_num'), datlocprovider "
        "FROM pg_database WHERE datname = current_database()",
    )
    require(result.strip() == b"180007|i")


def cache(run, ids, password):
    result = run("exec", "-i", ids["redis"], "valkey-cli", "--raw", data=f"AUTH {password}\nPING\n".encode())
    require(result.splitlines() == [b"OK", b"PONG"])


def exercise(run, ids, env):
    get = partial(request, run, ids["caddy"])
    yield "postgres-icu", partial(database, run, ids)
    yield "valkey", partial(cache, run, ids, env["REDIS_PASSWORD"])
    yield "readiness", partial(ready, get)
    yield "redirects-api-storage", partial(surfaces, get)
    for name in ("admin", "dashboard"):
        yield "web-" + name, partial(frontend, get, name)
    yield "cors", partial(origins, get)
    from managed import Delivery
    session = []
    yield "login-profile", lambda: session.append(auth(get, env["SEED_ADMIN_PASSWORD"]))
    yield from Delivery(run, ids["caddy"], session.pop).cases()
