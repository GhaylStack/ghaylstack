#!/bin/sh
# The image carries a fixed set of signatures. Check the running engine as well
# as the startup limit so a long-lived instance cannot scan with obsolete data.
set -eu
export LC_ALL=C TZ=UTC
config=/etc/clamav/clamd.conf
clamdscan --config-file="$config" --ping=1 >/dev/null
version=$(clamdscan --config-file="$config" --version)
case "$version" in
    ClamAV\ */[0-9]*/*) issued=$(date -d "${version##*/}" +%s) ;;
    *) exit 1 ;;
esac
age=$(( $(date +%s) - issued ))
if [ "$age" -gt 604800 ] || [ "$age" -lt -300 ]; then
    # clamd runs directly as PID 1. Its next start also checks the CVD age.
    [ "$(cat /proc/1/comm)" = clamd ] && [ "$(id -un)" = clamav ] && kill -TERM 1
    exit 1
fi
