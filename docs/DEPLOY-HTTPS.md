# HTTPS deployment with Caddy | نشر غيل باستخدام HTTPS

GhaylStack includes an optional Caddy reverse-proxy configuration for the API, Admin, Dashboard and S3-compatible file storage. Use the provided Docker Compose overlay on a server with public DNS and ports 80/443.

## 1. Prepare DNS | إعداد النطاقات

Point your domain records at the server. Configure four hostnames:

| Service | Example domain | Docker environment |
| --- | --- | --- |
| API | api.example.com | `GHAYL_API_DOMAIN`, `GHAYL_API_URL` |
| Admin | admin.example.com | `GHAYL_ADMIN_DOMAIN`, `GHAYL_ADMIN_URL` |
| Dashboard | app.example.com | `GHAYL_DASHBOARD_DOMAIN`, `GHAYL_DASHBOARD_URL` |
| File storage | s3.example.com | `GHAYL_S3_DOMAIN`, `GHAYL_S3_PUBLIC_URL` |

Use hostnames for `GHAYL_*_DOMAIN` and full `https://` origins for `GHAYL_*_URL`. Create an AAAA record only if IPv6 routing is correctly configured. Allow TCP 80/443; keep internal application, storage, database and cache ports private.

## 2. Configure | الإعداد

```bash
cd deploy/docker
cp .env.example .env
```

On PowerShell, use `Copy-Item .env.example .env`. Set the four URLs and domains, `GHAYL_ACME_EMAIL`, and unique production values for `JWT_SIGNING_KEY`, `SEED_ADMIN_PASSWORD`, `HANGFIRE_USERNAME`, `HANGFIRE_PASSWORD`, `POSTGRES_PASSWORD`, `REDIS_PASSWORD`, `RUSTFS_ACCESS_KEY` and `RUSTFS_SECRET_KEY`. For JWT signing, `openssl rand -base64 48` generates a suitable random value.

For outgoing messages, configure `GHAYL_SMTP_*` and `GHAYL_MAIL_FROM` with your mail provider and disable the optional `mail-catcher` development profile. Keep `.env` out of version control.

## 3. Deploy | التشغيل

```bash
cd deploy/docker
docker compose -f docker-compose.yml -f docker-compose.https.yml config --quiet
docker compose -f docker-compose.yml -f docker-compose.https.yml run --rm --no-deps --entrypoint caddy caddy validate --config /etc/caddy/Caddyfile
docker compose -f docker-compose.yml -f docker-compose.https.yml up -d --build
docker compose -f docker-compose.yml -f docker-compose.https.yml logs -f caddy
```

Caddy obtains and renews TLS certificates automatically and redirects HTTP traffic to HTTPS. Retain and back up the `caddy_data` and `caddy_config` volumes along with your database and file storage.

## 4. Verify | التحقق

Replace the example domains with yours:

```bash
curl -fsSI https://admin.example.com/
curl -fsSI https://app.example.com/
curl -fsS https://api.example.com/health/live
curl -fsS https://s3.example.com/health
curl -sI http://admin.example.com/
```

Confirm the HTTP redirect, certificate validity, logins, CORS, file upload/download using signed URLs, SignalR connectivity and backups.

## Networking and security | الشبكة والأمان

The overlay routes public requests through Caddy and binds backend service ports to localhost. API forwarded headers trust only the configured `GHAYL_PROXY_IP` on the private `GHAYL_EDGE_SUBNET` network. If that subnet overlaps your network, change both settings together. Preserve the original S3 `Host` header when proxying presigned URLs.

Use real production credentials, restrict administrative access and back up persistent volumes. For Docker Compose and database migration details, see [Docker deployment](../deploy/docker/README.md) and [PostgreSQL guide](../deploy/docker/postgres/README.md). [Caddy automatic HTTPS](https://caddyserver.com/docs/automatic-https).
