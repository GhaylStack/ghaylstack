# Deploy ghaylstack with Docker Compose

Compose builds PostgreSQL from the [included recipe](postgres/README.md). Review migration guidance before changing volumes.


This brings up the full stack on a single host:

| Service | Image | Host port | What it is |
|---|---|---|---|
| `api` | `ghaylstack-local/api:local` (built locally) | `GHAYL_API_PORT` (default 8080) | ASP.NET Core API |
| `admin` | `ghaylstack-local/admin:local` | `GHAYL_ADMIN_PORT` (default 8081) | Operator console (nginx + React) |
| `dashboard` | `ghaylstack-local/dashboard:local` | `GHAYL_DASHBOARD_PORT` (default 8082) | Tenant dashboard (nginx + React) |
| `migrator` | `ghaylstack-local/dbmigrator:local` | — | One-shot: applies EF migrations + seeds the root tenant + creates the default admin user |
| `postgres` | `${COMPOSE_PROJECT_NAME}-postgres:18.7-local` | (internal) | Identity, tenant catalog, module schemas |
| `redis` | `${COMPOSE_PROJECT_NAME}-valkey-alpine:9.2.1-local` | (internal) | HybridCache L2, Data Protection keys, idempotency store |
| `rustfs` | `${COMPOSE_PROJECT_NAME}-rustfs:1.0.7-local` | `GHAYL_S3_PORT` (default 9000), S3 API only | S3-compatible blob store for the Files module ([RustFS](https://rustfs.com)); published because browsers upload to it through presigned URLs |
| `mailpit` | `${COMPOSE_PROJECT_NAME}-mailpit:v1.34.1-local` | `127.0.0.1:GHAYL_MAILPIT_PORT` (default 8025), SMTP 1025 internal | Local mail catcher ([Mailpit](https://mailpit.axllent.org)), only with the `mail-catcher` profile, which `.env.example` enables |

The base compose file does **not** include a reverse proxy or TLS terminator. For an included production-ready starting configuration, use [the Caddy HTTPS overlay](../../docs/DEPLOY-HTTPS.md) and `docker-compose.https.yml`. You bring your own edge — Cloudflare Tunnel, AWS ALB, Tailscale Funnel, your existing nginx, anything that can route a TLS subdomain to a host:port on this machine.

## Environment names on upgrade

Compose and the web containers use the `GHAYL_*` settings from `.env.example`. Before upgrading, use the separately maintained offline upgrade kit on a protected copy of each environment file and any mounted web configuration templates. Review CI settings, host overrides and container definitions as well. Shell variables can override values in the selected file. Remove obsolete settings after verifying the effective values and retain the originals for rollback. Never commit the files or log resolved configuration.

The networkless `config-check` job receives only public origins and the web requirement flag. It runs before the data services. Set `GHAYL_ADMIN_URL`, `GHAYL_DASHBOARD_URL` and `GHAYL_S3_PUBLIC_URL`. Builds that include the web clients also require `GHAYL_API_URL`. Keep the API URL set for browser asset delivery. The web clients default to English (`en-US`). Use `GHAYL_DEFAULT_LANGUAGE=ar` for Arabic. The two clients also recognize regional Arabic and English tags.

Preserve the Redis namespace, endpoint URLs, credentials, Compose project name, volume names and storage locations. For an existing fleet, review [Sharing a Redis server](#sharing-a-redis-server) before starting any updated replica.

عند الترقية، استخدم أداة التحويل المنفصلة على نسخة محمية من ملفات الإعداد وقوالب الواجهات. راجع متغيّرات المضيف والنشر، واعتمد أسماء `GHAYL_*` الواردة في `.env.example`. احتفظ بالأصول للتراجع ولا تسجّل القيم أو الأسرار. حافظ على اسم المشروع ووحدات التخزين وبادئة Redis، وثبّت قناة البث نفسها في جميع النسخ حتى تفريغ الاتصالات قبل تبديل القناة.

## Prerequisites

- Docker Engine 24+ with the Compose plugin (`docker compose version` should print v2.x).
- 2 GB free RAM, 5 GB disk for first-run images + builds.
- Ports 8080–8082, 8025 and 9000 free on the host (or set custom ports in `.env`).

## Five-minute deploy

```bash
cp .env.example .env
$EDITOR .env             # fill JWT_SIGNING_KEY, SEED_ADMIN_PASSWORD, the data-plane passwords, and your four URLs

docker compose up -d --build
```

First run downloads bases + builds four images (~5 min). Subsequent runs are cached.

> **E-mail is not delivered by default.** With `.env.example` as shipped, every e-mail (confirmation, password reset) goes to the bundled Mailpit catcher on the host, not to the recipient. Before real users sign up, switch to your provider as described in [Reading e-mail](#reading-e-mail).

```bash
docker compose logs -f migrator
```

Wait until you see something like `[migrator] DbMigrator completed` and the `migrator` container exits 0. `api`, `admin`, `dashboard` start automatically after.

## Verify it's healthy

```bash
curl -fsS http://localhost:8080/health/live   # API liveness
curl -fsSI http://localhost:8081/ | head -1   # admin SPA — HTTP/1.1 200 OK
curl -fsS  http://localhost:8081/config.json  # admin runtime config — shows GHAYL_API_URL
curl -fsSI http://localhost:8082/ | head -1   # dashboard SPA
curl -fsS  http://localhost:9000/health       # RustFS S3 API
```

## Reading e-mail

By default (`COMPOSE_PROFILES=mail-catcher` and `GHAYL_SMTP_HOST=mailpit` in `.env`) the API sends every e-mail (confirmation, password reset, welcome) to the bundled `mailpit` service, so nothing leaves the host and no SMTP account is needed. Open **http://localhost:8025** on the Docker host to read them and follow the links. A user an operator registers must confirm the e-mail before signing in, and the confirmation link is in that inbox.

The inbox UI is published on the host loopback only, because it holds live password-reset and confirmation links. From another machine, use an SSH tunnel (`ssh -L 8025:127.0.0.1:8025 <host>`).

To deliver real mail, edit `.env` only: set `GHAYL_SMTP_HOST`, `GHAYL_SMTP_PORT`, `GHAYL_SMTP_USERNAME`, `GHAYL_SMTP_PASSWORD` and `GHAYL_SMTP_SECURITY` to your provider's values (`StartTls` for port 587, `SslOnConnect` for 465), set `GHAYL_MAIL_FROM` to a sender your provider accepts, delete the `COMPOSE_PROFILES=mail-catcher` line, then `docker compose up -d` and `docker compose rm -sf mailpit` to drop the running catcher.

## Tune the inactivity timeout

Both frontends sign an idle session out: the admin after 10 minutes and the dashboard after 20, each preceded by a 60-second warning countdown. Set `GHAYL_ADMIN_INACTIVITY_IDLE_MS`, `GHAYL_DASHBOARD_INACTIVITY_IDLE_MS` and `GHAYL_INACTIVITY_WARNING_MS` (positive integers, milliseconds) in `.env` to change them. Unset or empty keeps the default; anything else that is not a positive integer stops the container at start with an error. The frontend containers read them as `GHAYL_INACTIVITY_IDLE_MS` and `GHAYL_INACTIVITY_WARNING_MS`.

## Wire up your external proxy

For a proxy on this Docker host, or the included Caddy container on its private network, route four TLS subdomains to these services. These host ports are intentionally loopback-only:

| Public URL (your domain) | Host port |
|---|---|
| `api.example.com` | `8080` |
| `admin.example.com` | `8081` |
| `app.example.com` | `8082` |
| `s3.example.com` | `9000` |

Make sure the URLs you serve match the `GHAYL_API_URL` / `GHAYL_ADMIN_URL` / `GHAYL_DASHBOARD_URL` you set in `.env` — those values are baked into the frontends' runtime `/config.json` (CORS will fail loudly otherwise). They also drive the origins the API is allowed to put inside password-reset and e-mail-confirmation links, with `GHAYL_DASHBOARD_URL` as the default target for links the API sends on an operator's behalf.

Point `GHAYL_S3_PUBLIC_URL` at the proxy for signed upload PUTs. Preserve the original `Host` for signature validation and limit upload CORS to the two configured web origins. Never cache upload or download capabilities. Use `GHAYL_API_URL` for the browser-facing asset gateway. Forward GET, HEAD, range and conditional requests to that API without caching, including errors. Never log query strings for capability routes.

The Compose and Aspire stacks use one bootstrap in the maintained AWS CLI image. It targets the dedicated local RustFS bucket. On first start it verifies the bucket, removes only the exact historic development read policy if present, and checks the final policy state. Unknown policies or permission failures block API startup. Stop other policy writers until this job has finished. The check and policy deletion cannot form an atomic transaction. Never run this initializer against a shared or production bucket.

Keep a recoverable snapshot of object versions, metadata, keys and policies. Before any cutover, reconcile saved image references and test uploads, theme and profile rendering, private downloads and public reads through the API. Verify that unsigned reads fail at the old raw origin, invalidate old caches and drain outstanding grants. Roll back only to a gateway-compatible build with private origins intact. An unverified grant, stale URL, missing object or accessible old origin blocks deployment.

**S3 port security.** Compose binds API, Admin, Dashboard and RustFS host ports to `127.0.0.1`. Use the [Caddy overlay](../../docs/DEPLOY-HTTPS.md) for public HTTPS; do not expose the HTTP backend ports.

## Sign in for the first time

Open `https://admin.example.com`, sign in as:

- **email:** `admin@root.com`
- **tenant:** `root`
- **password:** whatever you set as `SEED_ADMIN_PASSWORD`

Rotate the password from **Settings → Security** immediately.

## Updating

```bash
git pull
docker compose up -d --build
```

The `migrator` re-runs and applies any new migrations idempotently before `api` restarts.

For an existing deployment, complete the environment and channel checks above first. Rehearse the update against a restored copy. Confirm the API gateway delivers old file references and that direct, unsigned object reads remain denied. Never restore anonymous access to correct a broken asset URL.

## Backing up

Record the effective Compose project name and the actual volume or managed service identifiers privately. Changing the project name can attach fresh volumes. The base service volumes are `pg18_alpine_data`, `redis_data` and `rustfs_data`. The HTTPS overlay also uses `caddy_data` and `caddy_config`. Preserve any overrides.

Take consistent database, Valkey and object backups with the services' supported procedures. Preserve the complete key ring, wrapping keys, credentials, metadata, access policies and application name. Verify restoration to isolated storage and check protected data, existing links and tenant isolation before changing the deployment.

## Swapping in managed services

Single-host compose is the default story; production deployments often point at managed Postgres / Redis / S3. To do that:

1. Comment out the `postgres` / `redis` / `rustfs` service blocks (and `rustfs-init`) AND remove them from the `depends_on:` of `api` and `migrator`.
2. Swap the matching env vars on `api` and `migrator`:
   - `DatabaseOptions__ConnectionString` → your managed Postgres connection string (keep `GSS Encryption Mode=Disable` unless your server uses Kerberos: the chiseled images have no `libgssapi_krb5`)
   - `CachingOptions__Redis` → your managed Redis connection string (`host:port,password=...,ssl=True` etc.). If that Redis is shared with another app or environment, also set `GHAYL_REDIS_KEY_PREFIX` (see [Sharing a Redis server](#sharing-a-redis-server)).
   - `Storage__Provider`, `Storage__S3__*` → your S3-compatible store (drop `Storage__S3__PresignServiceUrl` when the store's own endpoint is reachable from browsers, as with AWS S3)
3. `docker compose up -d`.

Retain the previous data volumes and backups until restore and rollback checks are complete.

## Sharing a Redis server

For a new installation sharing Valkey, choose a distinct `GHAYL_REDIS_KEY_PREFIX` per application and environment before first use. Compose passes it unchanged to `CachingOptions__KeyPrefix` on the API and migrator. With a nonempty prefix such as `portal:prod` the SignalR channel is `portal:prod:signalr`. Redis database numbers do not isolate pub/sub. Prefer dedicated infrastructure for separate trust domains.

For a new unprefixed deployment, `GHAYL_REALTIME_CHANNEL` defaults to `ghayl-signalr`. Compose maps it to `RealtimeOptions__UnprefixedChannel` on the API. It applies only to the unprefixed backplane. Changing this setting leaves the cache keys and Data Protection ring in place.

1. During an upgrade preserve the effective key prefix on all replicas. For an existing unprefixed fleet, set `GHAYL_REALTIME_CHANNEL` to the exact active channel before starting the first new API. Retain that setting throughout mixed-version operation.
2. To switch channels, first retire all older replicas. Close traffic and drain connections, publishers and subscribers across the whole fleet. Switch every unprefixed replica together, restart and reconnect. Different channels cannot exchange broadcasts.
3. Verify cross-replica delivery, membership revocation, tenant isolation and protected data before reopening traffic. For rollback, drain again and restore the previous channel across the fleet before restarting an older replica.

A key prefix change moves the Data Protection ring and other state. Plan it separately using the [state compatibility guide](../../docs/STATE-COMPATIBILITY.md).

## Troubleshooting

| Symptom | Likely cause |
|---|---|
| `xxx_PASSWORD is required` at `docker compose up` | A required env var is empty in `.env`. The error names the var. |
| Migrator exits non-zero with `Failed to fetch dynamically imported module` | A frontend bundle baked the wrong API URL. Check `GHAYL_API_URL` in `.env` and re-run with `--build`. |
| `OptionsValidationException: SigningKey looks like a sample placeholder` | `JWT_SIGNING_KEY` contains `replace-with` (the framework's placeholder detector). Generate a real key: `openssl rand -base64 48`. |
| API up but admin shows a CORS error | `GHAYL_ADMIN_URL` / `GHAYL_DASHBOARD_URL` in `.env` doesn't match what your external proxy serves. Both go on the CORS allow-list. |
| A reset or confirmation e-mail links to the API instead of the app | Same cause: `GHAYL_ADMIN_URL` / `GHAYL_DASHBOARD_URL` don't match the origins the browser actually uses. Both also feed `FrontendOptions__AllowedOrigins`, and `GHAYL_DASHBOARD_URL` feeds `FrontendOptions__DefaultOrigin`. |
| An avatar or product image doesn't render (`403 AccessDenied` on the image URL) | Verify the asset URL uses the API gateway and that the referenced object and metadata exist. The private origin should reject unsigned reads. |
| File upload fails in the browser (network error, CORS error, or `403 SignatureDoesNotMatch`) | `GHAYL_S3_PUBLIC_URL` doesn't match what your proxy serves on the S3 port, the proxy rewrites the `Host` header, or the page's origin isn't `GHAYL_ADMIN_URL` / `GHAYL_DASHBOARD_URL` (the RustFS CORS allow-list). |
| No e-mail arrives, or the API logs `The SMTP server does not support the STARTTLS extension` | `GHAYL_SMTP_SECURITY` does not match the server. The bundled Mailpit needs `None`; a provider on port 587 needs `StartTls`, on 465 `SslOnConnect`. |
| `Cannot load library libgssapi_krb5.so.2` in the API or migrator log | A connection string without `GSS Encryption Mode=Disable`. Npgsql tries GSS encryption by default and the chiseled images do not ship the Kerberos library. Harmless, but append the setting to silence it. |
| `migrator` retries Postgres for 2 minutes then fails | Review PostgreSQL readiness privately. Verify the expected project, attached volume and existing credentials before retrying. Keep the original volume intact. |

The maintenance Dockerfile keeps the pinned cache, object storage, database administration, mail and bootstrap tools on their upstream images. Each named build stage applies targeted updates from that image’s OS repositories and preserves its original service user. The web builds also apply the audited Alpine fixes.

The default Compose project is ghaylstack-local. Docker scopes the writable volumes, local build tags and container names to that project. To run another stack at the same time, select distinct published host ports in .env.
