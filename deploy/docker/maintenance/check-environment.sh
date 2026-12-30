#!/bin/sh
# Runs before the data services. Never include a supplied value in diagnostics.
set +x +v
set -eu

require_origin() {
  case "$2" in
    ''|*[[:space:]]*)
      printf 'Missing or invalid public setting %s\n' "$1" >&2
      exit 1
      ;;
  esac
}

require_origin GHAYL_ADMIN_URL "${GHAYL_ADMIN_URL:-}"
require_origin GHAYL_DASHBOARD_URL "${GHAYL_DASHBOARD_URL:-}"
require_origin GHAYL_S3_PUBLIC_URL "${GHAYL_S3_PUBLIC_URL:-}"

# Generated projects without the web clients omit the frontend requirement.
case "${GHAYL_WEB_REQUIRED:-}" in
  1) require_origin GHAYL_API_URL "${GHAYL_API_URL:-}" ;;
  ''|0)
    if [ -n "${GHAYL_API_URL:-}" ]; then
      require_origin GHAYL_API_URL "$GHAYL_API_URL"
    fi
    ;;
  *) printf '%s\n' 'Invalid setting GHAYL_WEB_REQUIRED' >&2; exit 1 ;;
esac
