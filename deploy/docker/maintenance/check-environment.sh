#!/bin/sh
set -eu

check_alias() {
  if [ "$1" = API_URL ] && [ "${GHAYL_WEB_REQUIRED:-}" = 1 ] && [ -z "$2" ] && [ -z "$3" ]; then
    printf '%s\n' 'Missing required public setting GHAYL_API_URL' >&2
    exit 1
  fi
  case "$1" in
    ADMIN_URL|DASHBOARD_URL|S3_PUBLIC_URL)
      if [ -z "$2" ] && [ -z "$3" ]; then
        printf 'Missing required public setting GHAYL_%s\n' "$1" >&2
        exit 1
      fi
      ;;
  esac
  if [ -n "$2" ] && [ -n "$3" ] && [ "$2" != "$3" ]; then
    printf 'Conflicting settings: GHAYL_%s and FSH_%s\n' "$1" "$1" >&2
    exit 1
  fi
}

check_alias ADMIN_INACTIVITY_IDLE_MS "${GHAYL_ADMIN_INACTIVITY_IDLE_MS:-}" "${FSH_ADMIN_INACTIVITY_IDLE_MS:-}"
check_alias ADMIN_PORT "${GHAYL_ADMIN_PORT:-}" "${FSH_ADMIN_PORT:-}"
check_alias ADMIN_URL "${GHAYL_ADMIN_URL:-}" "${FSH_ADMIN_URL:-}"
check_alias API_PORT "${GHAYL_API_PORT:-}" "${FSH_API_PORT:-}"
check_alias API_URL "${GHAYL_API_URL:-}" "${FSH_API_URL:-}"
check_alias DASHBOARD_INACTIVITY_IDLE_MS "${GHAYL_DASHBOARD_INACTIVITY_IDLE_MS:-}" "${FSH_DASHBOARD_INACTIVITY_IDLE_MS:-}"
check_alias DASHBOARD_PORT "${GHAYL_DASHBOARD_PORT:-}" "${FSH_DASHBOARD_PORT:-}"
check_alias DASHBOARD_URL "${GHAYL_DASHBOARD_URL:-}" "${FSH_DASHBOARD_URL:-}"
check_alias DEFAULT_LANGUAGE "${GHAYL_DEFAULT_LANGUAGE:-}" "${FSH_DEFAULT_LANGUAGE:-}"
check_alias DEFAULT_TENANT "${GHAYL_DEFAULT_TENANT:-}" "${FSH_DEFAULT_TENANT:-}"
check_alias INACTIVITY_WARNING_MS "${GHAYL_INACTIVITY_WARNING_MS:-}" "${FSH_INACTIVITY_WARNING_MS:-}"
check_alias MAILPIT_PORT "${GHAYL_MAILPIT_PORT:-}" "${FSH_MAILPIT_PORT:-}"
check_alias MAIL_FROM "${GHAYL_MAIL_FROM:-}" "${FSH_MAIL_FROM:-}"
check_alias REDIS_KEY_PREFIX "${GHAYL_REDIS_KEY_PREFIX:-}" "${FSH_REDIS_KEY_PREFIX:-}"
check_alias S3_PORT "${GHAYL_S3_PORT:-}" "${FSH_S3_PORT:-}"
check_alias S3_PUBLIC_URL "${GHAYL_S3_PUBLIC_URL:-}" "${FSH_S3_PUBLIC_URL:-}"
check_alias SMTP_HOST "${GHAYL_SMTP_HOST:-}" "${FSH_SMTP_HOST:-}"
check_alias SMTP_PASSWORD "${GHAYL_SMTP_PASSWORD:-}" "${FSH_SMTP_PASSWORD:-}"
check_alias SMTP_PORT "${GHAYL_SMTP_PORT:-}" "${FSH_SMTP_PORT:-}"
check_alias SMTP_SECURITY "${GHAYL_SMTP_SECURITY:-}" "${FSH_SMTP_SECURITY:-}"
check_alias SMTP_USERNAME "${GHAYL_SMTP_USERNAME:-}" "${FSH_SMTP_USERNAME:-}"
