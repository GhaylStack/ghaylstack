#!/usr/bin/env bash
set -euo pipefail

printf 'Host architecture: %s\n' "$(uname -m)"
xcodebuild -version
pod --version
node node_modules/expo/bin/cli prebuild --no-install --platform ios
pod install --project-directory=ios

device=$(xcrun simctl list devices available -j | python3 -c '
import json, sys
devices = json.load(sys.stdin)["devices"]
runtime = "com.apple.CoreSimulator.SimRuntime.iOS-26-4"
matches = [device for device in devices.get(runtime, []) if device["name"] == "iPhone 17"]
if len(matches) != 1:
    sys.exit("Expected exactly one available iPhone 17 on the iOS 26.4 runner runtime")
print(matches[0]["udid"])
')

work=$(mktemp -d "$RUNNER_TEMP/mobile-ios.XXXXXX")
trap 'xcrun simctl shutdown "$device" || true; rm -f "$work/login.png"' EXIT
xcrun simctl boot "$device"
xcrun simctl bootstatus "$device" -b

xcodebuild -workspace ios/GhaylStack.xcworkspace -scheme GhaylStack -configuration Release \
  -sdk iphonesimulator -destination "platform=iOS Simulator,id=$device" \
  -derivedDataPath "$work/build" -jobs 2 ONLY_ACTIVE_ARCH=YES \
  CODE_SIGNING_ALLOWED=NO CODE_SIGNING_REQUIRED=NO build

app="$work/build/Build/Products/Release-iphonesimulator/GhaylStack.app"
python3 - "$app/Info.plist" "$MOBILE_BUNDLE_ID" <<'PY'
import plistlib, sys
with open(sys.argv[1], "rb") as plist:
    info = plistlib.load(plist)
assert info["CFBundleIdentifier"] == sys.argv[2]
assert info["CFBundleDisplayName"] == "GhaylStack"
assert info["CFBundleLocalizations"] == ["ar", "en"]
PY

xcrun simctl install "$device" "$app"
xcrun simctl launch "$device" "$MOBILE_BUNDLE_ID" -AppleLanguages '(en)' -AppleLocale en_US
xcrun swiftc "$GITHUB_WORKSPACE/.github/mobile-native/assert-ios-login.swift" -o "$work/assert-login"

for attempt in {1..25}; do
  xcrun simctl io "$device" screenshot "$work/login.png"
  if "$work/assert-login" "$work/login.png"; then
    if [[ -n ${MOBILE_CAPTURE_DIR:-} ]]; then
      bash "$GITHUB_WORKSPACE/.github/mobile-capture/record-ios.sh" "$device" "$work/login.png" "$work/assert-login"
    fi
    {
      echo '### iOS Simulator'
      printf 'Source `%s`. iPhone 17 on iOS 26.4.\n\n' "$(git rev-parse HEAD)"
      echo 'The unsigned simulator build installed and rendered the English sign-in form. Native metadata lists Arabic and English.'
      echo 'Authentication, reconnect and physical-device behavior remain untested by this check.'
    } >> "$GITHUB_STEP_SUMMARY"
    exit 0
  fi
  sleep 2
done
echo 'The iOS simulator did not render the expected sign-in controls.' >&2
exit 1
