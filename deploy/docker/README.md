# Deploy GhaylStack with Docker Compose

Run the server, Admin, Dashboard, PostgreSQL 18.7, Valkey and RustFS using the included Compose configuration.

## Prerequisites

Docker Engine with the Compose plugin, sufficient disk space and working registry access. Run commands from `deploy/docker`. Configure your public HTTPS domains before allowing users outside the local machine to connect.

## Quick start

```bash
cd deploy/docker
cp .env.example .env
# Set GHAYL_API_URL, GHAYL_ADMIN_URL, GHAYL_DASHBOARD_URL, GHAYL_S3_PUBLIC_URL and unique credentials.
docker compose config --quiet
docker compose up -d --build
docker compose logs -f migrator api
```

The API starts after the migrator, PostgreSQL, Valkey and RustFS are ready. For public domains and automatic TLS, use the [Caddy HTTPS overlay](../../docs/DEPLOY-HTTPS.md).

## Services and ports

| Service | Local host port | Purpose |
| --- | --- | --- |
| `api` | `GHAYL_API_PORT` (8080) | API and health checks |
| `admin` | `GHAYL_ADMIN_PORT` (8081) | Operator console |
| `dashboard` | `GHAYL_DASHBOARD_PORT` (8082) | Organization workspace |
| `rustfs` | `GHAYL_S3_PORT` (9000) | S3-compatible file storage |
| `postgres`, `redis` | internal only | Database and cache |
| `mailpit` | `GHAYL_MAILPIT_PORT` (8025), local only | Development mail inbox |

Application and S3 host ports bind to `127.0.0.1`. Caddy reaches the services on its own private Docker network. The RustFS administrative console is not published.

## Verify

```bash
curl -fsS http://localhost:8080/health/live
curl -fsSI http://localhost:8081/
curl -fsSI http://localhost:8082/
curl -fsS http://localhost:9000/health
```

These examples assume default ports. Use your chosen `GHAYL_*_PORT` values if you changed them.

## Configure email and login

With `COMPOSE_PROFILES=mail-catcher`, Mailpit captures registration and password-reset messages for local development. Open `http://localhost:8025` on the Docker host to inspect them.

For real delivery, configure `GHAYL_SMTP_HOST`, `GHAYL_SMTP_PORT`, `GHAYL_SMTP_SECURITY`, `GHAYL_SMTP_USERNAME`, `GHAYL_SMTP_PASSWORD` and `GHAYL_MAIL_FROM`; remove the `mail-catcher` profile. SMTP TLS settings must match your provider.

Sign in to the Admin interface as `admin@root.com` on tenant `root` using the `SEED_ADMIN_PASSWORD` configured in `.env`. Change the initial password before onboarding users.

## URLs, CORS and uploads

Set all four public URL settings to the addresses served by your reverse proxy. Admin and Dashboard origins are allowed through the API and RustFS CORS configuration. S3 requests must retain their original `Host` header so presigned URLs remain valid. Public media lives under `ghaylstack-uploads/public/`; private files use presigned access.

Both web applications configure automatic session inactivity timeouts. Use `GHAYL_ADMIN_INACTIVITY_IDLE_MS`, `GHAYL_DASHBOARD_INACTIVITY_IDLE_MS` and `GHAYL_INACTIVITY_WARNING_MS` (milliseconds), or leave the default values.

## Updates and backups

```bash
git pull
docker compose config --quiet
docker compose up -d --build
```

Back up the database **before** updates that include migrations. For PostgreSQL, use a logical backup:

```bash
docker compose exec -T postgres pg_dump -U ghaylstack -d ghaylstack-db -Fc > "ghaylstack-db-$(date +%Y%m%d).dump"
```

Back up RustFS objects and Valkey persistence separately, and preserve Caddy certificate volumes when using HTTPS. Validate recovery before retiring old volumes. See [PostgreSQL image and migration guidance](postgres/README.md).

## Sharing a Redis server

If multiple applications or environments use the same Valkey/Redis instance, assign a unique `GHAYL_REDIS_KEY_PREFIX` to each deployment. This isolates the distributed cache, Data Protection keys and SignalR channels.

**For an existing installation**, plan a Data Protection key-ring migration before changing the prefix; otherwise previous sessions and protected secrets may become unreadable. Update all running API instances and the migrator together.

## Troubleshooting

| Issue | Check |
| --- | --- |
| Missing variable error | Required credentials and URLs in `.env` |
| API fails to start | `docker compose logs migrator api` and PostgreSQL health |
| Browser CORS error | Public URL settings and reverse-proxy origins |
| S3 upload or download fails | `GHAYL_S3_PUBLIC_URL`, RustFS CORS and forwarded `Host` |
| Email not delivered | Mailpit profile or provider SMTP/TLS settings |
| Certificate or redirect issue | DNS, ports 80/443 and `docker compose logs caddy` |

Keep `.env` private. Do not expose PostgreSQL, Valkey, Mailpit or unencrypted application ports to the internet.
