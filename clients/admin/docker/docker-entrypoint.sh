#!/bin/sh
set -eu

fail() {
  printf '%s\n' "$1" >&2
  exit 1
}

# The template quotes string values. Reject inputs that would change the JSON.
check_text() {
  case "$2" in
    '') fail "$1 is required" ;;
    *'"'*|*'\'*|*[[:cntrl:]]*) fail "$1 contains unsupported JSON characters" ;;
  esac
}

check_url() {
  check_text "$1" "$2"
  case "$2" in
    *[[:space:]]*) fail "$1 cannot contain whitespace" ;;
  esac
}

check_timer() {
  case "$2" in
    0*|*[!0123456789]*|'') fail "$1 must be a positive integer in milliseconds" ;;
  esac
}

export GHAYL_DEFAULT_LANGUAGE="${GHAYL_DEFAULT_LANGUAGE:-en-US}"
export GHAYL_DEFAULT_TENANT="${GHAYL_DEFAULT_TENANT:-root}"
export GHAYL_INACTIVITY_IDLE_MS="${GHAYL_INACTIVITY_IDLE_MS:-600000}"
export GHAYL_INACTIVITY_WARNING_MS="${GHAYL_INACTIVITY_WARNING_MS:-60000}"

check_url GHAYL_API_URL "${GHAYL_API_URL:-}"
check_url GHAYL_DASHBOARD_URL "${GHAYL_DASHBOARD_URL:-}"
check_text GHAYL_DEFAULT_TENANT "$GHAYL_DEFAULT_TENANT"
check_text GHAYL_DEFAULT_LANGUAGE "$GHAYL_DEFAULT_LANGUAGE"
check_timer GHAYL_INACTIVITY_IDLE_MS "$GHAYL_INACTIVITY_IDLE_MS"
check_timer GHAYL_INACTIVITY_WARNING_MS "$GHAYL_INACTIVITY_WARNING_MS"
printf '%s\n' "$GHAYL_DEFAULT_LANGUAGE" | LC_ALL=C grep -Eiq '^(ar|en)(-[a-z0-9]{1,8})*$' ||
  fail 'GHAYL_DEFAULT_LANGUAGE must be an Arabic or English language tag'

# A mounted template may add static fields. Only expose these public settings.
public='$GHAYL_API_URL $GHAYL_DASHBOARD_URL $GHAYL_DEFAULT_TENANT $GHAYL_DEFAULT_LANGUAGE $GHAYL_INACTIVITY_IDLE_MS $GHAYL_INACTIVITY_WARNING_MS'
template=$(cat /etc/ghayl/config.json.template)
# Remove accepted placeholders in an empty environment. Anything still shaped
# like a variable is unknown or uses syntax that envsubst cannot interpret.
static=$(printf '%s\n' "$template" | env -i PATH="$PATH" envsubst "$public")
case "$static" in
  *'${'*|*'$'[A-Za-z_]*) fail 'Unsupported runtime configuration placeholder. Migrate the mounted template before startup.' ;;
esac
printf '%s\n' "$template" | envsubst "$public" > /usr/share/nginx/html/config.json
exec nginx -g 'daemon off;'
