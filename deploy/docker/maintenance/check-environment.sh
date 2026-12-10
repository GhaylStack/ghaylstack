#!/bin/sh
set -eu

aliases="ADMIN_INACTIVITY_IDLE_MS ADMIN_PORT ADMIN_URL API_PORT API_URL
DASHBOARD_INACTIVITY_IDLE_MS DASHBOARD_PORT DASHBOARD_URL DEFAULT_LANGUAGE DEFAULT_TENANT
INACTIVITY_WARNING_MS MAILPIT_PORT MAIL_FROM REDIS_KEY_PREFIX S3_PORT
S3_PUBLIC_URL SMTP_HOST SMTP_PASSWORD SMTP_PORT SMTP_SECURITY
SMTP_USERNAME"
for suffix in $aliases; do
  canonical="GHAYL_$suffix"
  legacy="FSH_$suffix"
  current="$(printenv "$canonical" || true)"
  previous="$(printenv "$legacy" || true)"
  if [ -n "$current" ] && [ -n "$previous" ] && [ "$current" != "$previous" ]; then
    printf 'Conflicting settings: %s and %s\n' "$canonical" "$legacy" >&2
    exit 1
  fi
done
