# Production HTTPS with Caddy | نشر غَيْل عبر HTTPS

GhaylStack includes an optional Caddy reverse proxy for the API, Admin, Dashboard and S3 storage. After your domains point to the server, Caddy manages TLS certificates and redirects HTTP traffic to HTTPS.

## 1. Configure domains | إعداد النطاقات

Create DNS records for your hostnames and open TCP ports 80 and 443. Add IPv6 records only if IPv6 routing is available.

| Service | Public hostname | Settings in `deploy/docker/.env` |
| --- | --- | --- |
| API | `api.example.com` | `GHAYL_API_DOMAIN=api.example.com`, `GHAYL_API_URL=https://api.example.com` |
| Admin | `admin.example.com` | `GHAYL_ADMIN_DOMAIN=admin.example.com`, `GHAYL_ADMIN_URL=https://admin.example.com` |
| Dashboard | `app.example.com` | `GHAYL_DASHBOARD_DOMAIN=app.example.com`, `GHAYL_DASHBOARD_URL=https://app.example.com` |
| S3 | `s3.example.com` | `GHAYL_S3_DOMAIN=s3.example.com`, `GHAYL_S3_PUBLIC_URL=https://s3.example.com` |

Replace these examples with your real domains. URL settings include `https://`; domain settings contain hostnames only.

## 2. Prepare settings | تهيئة الإعدادات

```bash
cd deploy/docker
cp .env.example .env
# Edit .env with domains and production credentials.
```

On Windows PowerShell, use `Copy-Item .env.example .env`.

Set `GHAYL_ACME_EMAIL` and unique values for `JWT_SIGNING_KEY`, `SEED_ADMIN_PASSWORD`, `HANGFIRE_USERNAME`, `HANGFIRE_PASSWORD`, `POSTGRES_PASSWORD`, `REDIS_PASSWORD`, `RUSTFS_ACCESS_KEY` and `RUSTFS_SECRET_KEY`. Configure your SMTP provider and remove `COMPOSE_PROFILES=mail-catcher` when email delivery is required.

Keep `.env` outside Git. See the [Docker guide](../deploy/docker/README.md) for maintenance and backups.

## 3. Validate and launch | التحقق والتشغيل

```bash
docker compose -f docker-compose.yml -f docker-compose.https.yml config --quiet
docker compose -f docker-compose.yml -f docker-compose.https.yml run --rm --no-deps --entrypoint caddy caddy validate --config /etc/caddy/Caddyfile
docker compose -f docker-compose.yml -f docker-compose.https.yml up -d --build
docker compose -f docker-compose.yml -f docker-compose.https.yml logs -f caddy
```

Caddy issues and renews certificates automatically. Preserve its `caddy_data` and `caddy_config` volumes during maintenance. See [Caddy automatic HTTPS](https://caddyserver.com/docs/automatic-https).

## 4. Check the deployment | فحص النشر

```bash
curl -fsSI https://admin.example.com/
curl -fsSI https://app.example.com/
curl -fsS https://api.example.com/health/live
curl -fsS https://s3.example.com/health
curl -sI http://admin.example.com/
```

Replace the hostnames with your own. Check certificates, HTTPS redirects, login, S3 uploads, realtime connections and backups.

## Network settings | إعدادات الشبكة

- The overlay uses a private Docker network and trusts only `GHAYL_PROXY_IP` for forwarded headers. Update it together with `GHAYL_EDGE_SUBNET` if network ranges conflict.
- Keep application ports bound to loopback and keep database/cache/mail services internal.
- Preserve the S3 `Host` header in Caddy so presigned upload and download URLs work correctly.
- Maintain production credentials and backups for PostgreSQL, object storage and TLS state.

استخدم نطاقاتك الفعلية وبيانات اعتماد قوية، واحتفظ بنسخ احتياطية دورية. لا تفتح منافذ الخدمات الداخلية مباشرة للإنترنت.
