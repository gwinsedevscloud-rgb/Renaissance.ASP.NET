#!/usr/bin/env bash
# Runs inside the emulator step of the "online" job of .github/workflows/android.yml.
set -uo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
adb install -r "$here"/../app/build/outputs/apk/debug/app-debug.apk || exit 1
adb logcat -c
cd "$RUNNER_TEMP/node" && cp "$here/online.js" . && timeout 400 node online.js "$PICTURES"
result=$?
adb logcat -d | grep -iE "cert|ssl|trust|cr_X509" | tail -60 > "$PICTURES/certificates.log"
exit $result
