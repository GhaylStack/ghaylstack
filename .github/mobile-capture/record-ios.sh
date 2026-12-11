#!/usr/bin/env bash
set -euo pipefail
umask 077
device=${1:?}
login=${2:?}
verify=${3:?}
private=${MOBILE_CAPTURE_DIR:?}
install -d -m 700 "$private"
install -m 600 "$login" "$private/login.png"
clock() { python3 -c 'import time; print(time.monotonic())'; }
started=$(clock)
xcrun simctl io "$device" recordVideo --codec=h264 "$private/journey.mp4" >"$private/recorder.log" 2>&1 &
recorder=$!
trap 'kill -INT "$recorder" 2>/dev/null || true; wait "$recorder" 2>/dev/null || true' EXIT
sleep 3
kill -0 "$recorder"
xcrun simctl terminate "$device" "$MOBILE_BUNDLE_ID"
xcrun simctl launch "$device" "$MOBILE_BUNDLE_ID" -AppleLanguages '(en)' -AppleLocale en_US
for attempt in {1..12}; do
  xcrun simctl io "$device" screenshot "$private/relaunch.png"
  if "$verify" "$private/relaunch.png"; then
    relaunched=$(clock)
    sleep 3
    kill -INT "$recorder"
    wait "$recorder" || true
    trap - EXIT
    test -s "$private/journey.mp4"
    python3 - "$private/events.json" "$started" "$relaunched" <<'PY'
import json, pathlib, sys
path, start, end = sys.argv[1:]
pathlib.Path(path).write_text(json.dumps({'platform':'iOS Simulator','device':'iPhone 17','os':'iOS 26.4','recorded':[
    {'stage':'ios-signed-out-launch','elapsed':0},
    {'stage':'ios-signed-out-relaunch','elapsed':round(float(end)-float(start),3)}
]})+'\n',encoding='utf-8')
PY
    exit 0
  fi
  sleep 2
done
exit 1
