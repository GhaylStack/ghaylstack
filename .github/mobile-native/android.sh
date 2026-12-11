#!/usr/bin/env bash
set -euo pipefail

export JAVA_HOME="${JAVA_HOME_17_X64:?JDK 17 is required on the hosted runner}"
sdkmanager="$ANDROID_HOME/cmdline-tools/latest/bin/sdkmanager"
if [[ ! -x "$sdkmanager" && -d "$ANDROID_HOME/cmdline-tools" ]]; then
  sdkmanager=$(find "$ANDROID_HOME/cmdline-tools" -mindepth 3 -maxdepth 3 -type f -name sdkmanager \
    | sort -V | tail -n 1)
fi
if [[ ! -x "$sdkmanager" ]]; then
  echo 'The hosted Android SDK does not contain executable command-line tools.' >&2
  exit 1
fi
export PATH="$JAVA_HOME/bin:$(dirname "$sdkmanager"):$ANDROID_HOME/platform-tools:$ANDROID_HOME/emulator:$PATH"
java -version

work=$(mktemp -d "$RUNNER_TEMP/mobile-android.XXXXXX")
export ANDROID_USER_HOME="$work/android-user"
export ANDROID_AVD_HOME="$ANDROID_USER_HOME/avd"
mkdir -p "$ANDROID_AVD_HOME"

image='system-images;android-36;google_apis;x86_64'
# The runner supplies accepted SDK licenses. EOF prevents this step accepting additional terms.
packages=("$image")
if [[ ! -x "$ANDROID_HOME/emulator/emulator" ]]; then
  packages+=(emulator)
fi
if [[ ! -f "$ANDROID_HOME/ndk/27.1.12297006/source.properties" ]]; then
  packages+=('ndk;27.1.12297006')
fi
"$sdkmanager" --sdk_root="$ANDROID_HOME" --install "${packages[@]}" </dev/null

test -c /dev/kvm
if [[ ! -r /dev/kvm || ! -w /dev/kvm ]]; then
  sudo chmod a+rw /dev/kvm
fi
emulator -accel-check
printf 'no\n' | avdmanager create avd --name ghaylstack-ci --package "$image"

export ANDROID_SERIAL=emulator-5554
emulator -avd ghaylstack-ci -port 5554 -no-window -no-audio -no-boot-anim -no-snapshot \
  -gpu swiftshader_indirect -accel on > "$work/emulator.log" 2>&1 &
emulator_pid=$!
trap 'kill "$emulator_pid" 2>/dev/null || true; rm -f "$work/login.png"' EXIT

node node_modules/expo/bin/cli prebuild --no-install --platform android
python3 "$GITHUB_WORKSPACE/.github/mobile-native/assert-android.py" config android/app/src/main
(cd android && bash gradlew :app:assembleDebug -PreactNativeArchitectures=x86_64 --no-daemon --max-workers=2)

node node_modules/expo/bin/cli start --localhost --port 8081 > "$work/metro.log" 2>&1 &
metro_pid=$!
trap 'kill "$metro_pid" "$emulator_pid" 2>/dev/null || true; rm -f "$work/login.png"' EXIT
timeout 120 bash -c 'until curl -fsS http://127.0.0.1:8081/status | grep -q packager-status:running; do sleep 2; done'
timeout 180 adb wait-for-device
timeout 180 bash -c 'until [[ $(adb shell getprop sys.boot_completed | tr -d "\r") == 1 ]]; do sleep 2; done'
adb shell wm size 1080x2400
adb shell wm density 440
adb shell input keyevent 82
adb reverse tcp:8081 tcp:8081
adb install android/app/build/outputs/apk/debug/app-debug.apk
adb shell am start -W -n "$MOBILE_ANDROID_ID/.MainActivity"
python3 "$GITHUB_WORKSPACE/.github/mobile-native/assert-android.py" login "$MOBILE_ANDROID_ID"
adb exec-out screencap -p > "$work/login.png"
test -s "$work/login.png"
if [[ -n ${MOBILE_CAPTURE_DIR:-} ]]; then
  install -d -m 700 "$MOBILE_CAPTURE_DIR"
  install -m 600 "$work/login.png" "$MOBILE_CAPTURE_DIR/login.png"
fi

{
  echo '### Android Emulator'
  printf 'Source `%s`. Android API %s on x86-64 with KVM acceleration.\n\n' \
    "$(git rev-parse HEAD)" "$(adb shell getprop ro.build.version.sdk)"
  echo 'The debug build installed and rendered the English sign-in form. Native metadata lists Arabic and English.'
  echo 'Authentication, reconnect and physical-device behavior remain untested by this check.'
} >> "$GITHUB_STEP_SUMMARY"

if (( $# )); then
  "$@"
fi
