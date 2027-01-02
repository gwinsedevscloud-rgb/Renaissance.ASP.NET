#!/usr/bin/env bash
# Runs inside the emulator step of .github/workflows/android.yml.
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
adb install -r "$here"/../app/build/outputs/apk/debug/app-debug.apk || exit 1
adb logcat -c
cd "$RUNNER_TEMP/node" && cp "$here/test.js" . && timeout 900 node test.js "$PICTURES"
result=$?
adb logcat -d | grep -iE "chromium|medreach|AndroidRuntime|wpa_supplicant|CTRL-EVENT|WifiNetworkAgent" | grep -v MONO_WASM | tail -800 > "$PICTURES/tablet.log"
exit $result
