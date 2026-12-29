# Production HTTPS using Caddy | النشر الآمن عبر Caddy

Use the optional `docker-compose.https.yml` overlay to serve **API, Admin, Dashboard and RustFS S3** on separate real TLS domains. This reuses GhaylStack's existing Forwarded Headers security middleware; no application replacement or dev certificates are involved.

## DNS, firewall and domains | النطاقات والمنافذ

Create working DNS **A** records, plus **AAAA only if IPv6 really works**, pointing at the server. Open/forward TCP **80/443** and optionally UDP 443 for HTTP/3. Keep **8080/8081/8082/9000 and all database, cache and mail ports private**.

| Service | Example | In `deploy/docker/.env` |
| --- | --- | --- |
| API | api.example.com | `GHAYL_API_DOMAIN=api.example.com`, `GHAYL_API_URL=https://api.example.com` |
| Admin | admin.example.com | `GHAYL_ADMIN_DOMAIN=admin.example.com`, `GHAYL_ADMIN_URL=https://admin.example.com` |
| Dashboard | app.example.com | `GHAYL_DASHBOARD_DOMAIN=app.example.com`, `GHAYL_DASHBOARD_URL=https://app.example.com` |
| S3 | s3.example.com | `GHAYL_S3_DOMAIN=s3.example.com`, `GHAYL_S3_PUBLIC_URL=https://s3.example.com` |

Enter **real** domain names, not examples. HTTPS URL variables include the scheme; the GHAYL_DOMAIN variables contain host names only. Caddy obtains/renews public certificates automatically and redirects HTTP to HTTPS. <https://caddyserver.com/docs/automatic-https>

## Configure | الإعداد

```bash
cd deploy/docker
cp .env.example .env
# Edit .env with domains, GHAYL_ACME_EMAIL and unique strong credentials.
```

On Windows PowerShell: `Copy-Item .env.example .env`.

Set `GHAYL_ACME_EMAIL`, a strong generated `JWT_SIGNING_KEY` (e.g. `openssl rand -base64 48`), and distinct required `POSTGRES_PASSWORD`, `REDIS_PASSWORD`, `RUSTFS_ACCESS_KEY`, `RUSTFS_SECRET_KEY`, `SEED_ADMIN_PASSWORD`, `HANGFIRE_USERNAME` and `HANGFIRE_PASSWORD`. Remove the default Mailpit profile and configure a real SMTP provider before real users register. Never check `.env` into Git; restrict its filesystem permissions and use a secrets manager where possible.

## Validate and deploy | التحقق والنشر

```bash
cd deploy/docker
docker compose -f docker-compose.yml -f docker-compose.https.yml config --quiet
docker compose -f docker-compose.yml -f docker-compose.https.yml run --rm --no-deps --entrypoint caddy caddy validate --config /etc/caddy/Caddyfile
docker compose -f docker-compose.yml -f docker-compose.https.yml up -d --build
docker compose -f docker-compose.yml -f docker-compose.https.yml logs -f caddy
```

`config --quiet` validates the merged Compose file without printing its secret values. Back up and retain the **caddy_data** and **caddy_config** volumes: they store TLS certificates, accounts and state. The base Compose remains usable for a local-only deployment; it now binds all host application/S3 ports to **127.0.0.1**. An external proxy on another host needs separately reviewed connectivity.

## Trusted Forwarded Headers | الترويسات الموثوقة

The HTTPS overlay creates a dedicated `edge` Docker network (default `172.30.241.0/24`) and assigns Caddy `GHAYL_PROXY_IP` (default `172.30.241.2`). It configures the API's `TrustedProxyOptions__KnownProxies__0` to **only that IP**, not every internet client. The existing ASP.NET Core middleware already processes `X-Forwarded-For` / `X-Forwarded-Proto` before HTTPS redirects and security checks.

The HTTPS overlay starts Caddy after the environment check and before dynamic attachment of the four upstream services. This reserves the trusted address without broadening the trust policy. During cold start, wait for API readiness before opening the deployment to traffic. The proxy may return 502 until the upstream services are available.

The mandatory configuration check validates resolved URLs before PostgreSQL, object storage or the migrator starts. A Compose configuration render alone cannot confirm readiness. Empty or conflicting URL inputs fail the check without disclosing their values. The API-only template may omit the client API address. Keep both allowed frontend origins for CORS and link generation and the public S3 address for attachments.

If the bridge overlaps with existing networks, change **both** `GHAYL_EDGE_SUBNET` and `GHAYL_PROXY_IP` to a non-conflicting subnet/IP. Never trust `0.0.0.0/0` or enable unrestricted forwarded headers.

The overlay restricts API `AllowedHosts` to the actual API domain. The base Compose already applies `GHAYL_ADMIN_URL` and `GHAYL_DASHBOARD_URL` to API `CorsOptions__AllowedOrigins`, `FrontendOptions` and RustFS CORS. Do not allow wildcard CORS in authenticated production systems. Caddy preserves the HTTP `Host` header to the RustFS backend (no host rewrite) so SigV4 presigned S3 URLs remain valid.

## End-to-end checks | اختبارات القبول

```bash
curl -fsSI https://admin.example.com/
curl -fsSI https://app.example.com/
curl -fsS https://api.example.com/health/live
curl -fsS https://s3.example.com/health
curl -sI http://admin.example.com/  # Check Location: https://...
```

Replace examples with your actual domains. Verify certificate issuance, HTTPS redirect, Admin/Dashboard login, allowed origins/CORS, S3 upload/download with presigned URLs, SignalR WebSocket and backups. Use `docker compose -f docker-compose.yml -f docker-compose.https.yml logs caddy` to troubleshoot ACME: check DNS, inbound 80/443, incorrect AAAA records and port conflicts.

**Security:** NEVER use development TLS certificates, demo passwords or default RustFS credentials in production. Rotate secrets, limit storage/admin access, back up Postgres + object storage + Caddy state, and monitor renewal. HTTP between Caddy and its services is restricted to the private Docker network.
