#!/usr/bin/env bash
set -euo pipefail
umask 077
platform=${1:?}
private=${MOBILE_CAPTURE_DIR:?}
case "$platform" in ios|android) ;; *) exit 2 ;; esac
test "$private" = "$RUNNER_TEMP/ghayl-mobile-$platform-private"
archive="$private/archive.tar.gz"
sealed="$RUNNER_TEMP/ghayl-mobile-$platform.cms"
ssl=$(command -v openssl)
if [[ $platform == ios ]]; then
  ssl="$(brew --prefix openssl@3)/bin/openssl"
fi
trap 'rm -f "$archive" "$private/journey.mp4" "$private/login.png" "$private/relaunch.png"' EXIT
python3 "$GITHUB_WORKSPACE/.github/mobile-capture/package.py" "$platform" "$private" "$archive"
"$ssl" cms -encrypt -binary -aes-256-gcm -in "$archive" -outform DER -out "$sealed" \
  -recip "$GITHUB_WORKSPACE/.github/mobile-capture/recipient.pem" \
  -keyopt rsa_padding_mode:oaep -keyopt rsa_oaep_md:sha256
test -s "$sealed"
"$ssl" cms -cmsout -inform DER -in "$sealed" -noout
test ! -L "$sealed"
