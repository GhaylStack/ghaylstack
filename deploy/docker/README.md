# Deploy GhaylStack with Docker | نشر غيل باستخدام Docker

This configuration runs the API, Admin, Dashboard, PostgreSQL 18.7, Valkey and RustFS on one host. The DbMigrator prepares the database before the API starts. For public HTTPS, use the [Caddy deployment guide](../../docs/DEPLOY-HTTPS.md).

## Requirements

Install Docker Engine with Compose v2. Prepare sufficient CPU, RAM and disk space for the .NET and frontend builds and database, and ensure that required ports are available.

## Quick start | بدء التشغيل

```bash
cd deploy/docker
cp .env.example .env
# Edit .env and set the required URLs, credentials and passwords.
docker compose config --quiet
docker compose up -d --build
docker compose ps
docker compose logs -f migrator
```

On Windows PowerShell, use `Copy-Item .env.example .env`. The `GHAYL_*` variables in `.env` configure the application's URLs, host ports, SMTP, language and idle-session durations. The remaining secrets are named explicitly in the example.

By default, API/Admin/Dashboard/S3 ports bind to localhost; use the [HTTPS overlay](../../docs/DEPLOY-HTTPS.md) for publicly reachable domains. PostgreSQL and Valkey stay on the private Compose network.

| Service | Local endpoint | Purpose |
| --- | --- | --- |
| API | http://localhost:8080 | API and health checks |
| Admin | http://localhost:8081 | Operator console |
| Dashboard | http://localhost:8082 | Organization portal |
| S3 | http://localhost:9000 | RustFS object storage |
| Mailpit (optional) | http://localhost:8025 | Local-only development mail |

If you set different `GHAYL_*_PORT` values, use those ports in place of the defaults.

## Verify the deployment

```bash
curl -fsS http://localhost:8080/health/live
curl -fsSI http://localhost:8081/
curl -fsSI http://localhost:8082/
curl -fsS http://localhost:9000/health
docker compose ps
```

The migrator is a one-shot service and should complete successfully. For login, use the root administrator created with `SEED_ADMIN_PASSWORD`; change the initial password after first sign-in.

## HTTPS, email and file uploads

For production, route separate TLS domains to the API, Admin, Dashboard and S3 endpoint with the supplied [Caddy overlay](../../docs/DEPLOY-HTTPS.md). The runtime URLs in `.env` must match those domains. S3 presigned URLs depend on the original `Host` header; a proxy must not rewrite it. Restrict CORS to the actual Admin/Dashboard origins.

The optional Mailpit profile receives development email locally. For real delivery, configure `GHAYL_SMTP_HOST`, `GHAYL_SMTP_PORT`, `GHAYL_SMTP_SECURITY`, `GHAYL_SMTP_USERNAME`, `GHAYL_SMTP_PASSWORD`, `GHAYL_MAIL_FROM`, and remove `COMPOSE_PROFILES=mail-catcher` from `.env`.

For automatic logout, set `GHAYL_ADMIN_INACTIVITY_IDLE_MS`, `GHAYL_DASHBOARD_INACTIVITY_IDLE_MS` and `GHAYL_INACTIVITY_WARNING_MS` (positive milliseconds). If left empty, each client uses its built-in duration.

## Data, updates and backups

Persistent data is held in the Compose volumes `pg18_alpine_data`, `redis_data` and `rustfs_data`. Docker prefixes their actual names with the Compose project name; list them with:

```bash
docker volume ls
docker compose config --volumes
```

Back up PostgreSQL logically and preserve RustFS objects before upgrades. A filesystem copy of a running database volume is **not** a substitute for a consistent database backup. Review [PostgreSQL migrations](postgres/README.md) before changing the database image or existing volumes.

For an application update, review the release notes, back up persistent state, then run:

```bash
docker compose up -d --build
docker compose ps
docker compose logs --tail=100 api migrator
```

When sharing Redis/Valkey with another installation, configure a unique `GHAYL_REDIS_KEY_PREFIX` for each installation. Changing a prefix on an existing deployment also changes the Data Protection key-ring location and SignalR channel, so migrate existing keys and coordinate any rolling deployment before switching.

## Troubleshooting

| Problem | What to check |
| --- | --- |
| Missing variable at `docker compose config` | Required values in `.env` |
| API startup waits or fails | `docker compose logs migrator postgres api` |
| Admin or Dashboard cannot reach API | `GHAYL_API_URL`, front-end origins, proxy and CORS |
| Upload fails with `SignatureDoesNotMatch` | `GHAYL_S3_PUBLIC_URL` and preserved proxy `Host` header |
| Confirmation email not received | Development Mailpit profile versus configured SMTP provider |
| HTTPS certificate not issued | Public DNS, port 80/443, `GHAYL_ACME_EMAIL` and Caddy logs |

See [Windows setup](../../docs/WINDOWS-LOCAL.md), [HTTPS](../../docs/DEPLOY-HTTPS.md) and [supported configurations](../../KNOWN-LIMITATIONS.md).
