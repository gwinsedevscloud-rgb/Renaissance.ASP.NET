#!/usr/bin/env bash
# Publishes the tablet screens into build/assets/site, and builds the app around them.
# Usage: android/build.sh Debug|Release    (meant for GitHub, see .github/workflows/android.yml)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
site="$here/build/assets/site"

if [ ! -f "$site/index.html" ]; then
  rm -rf "$here/build"
  # Production: signs in to the website, or to the outreach computer on the Wi-Fi when the outreach is offline.
  dotnet publish "$here/../frontend/MedReach.Field/MedReach.Field.csproj" -c Release -o "$here/build/publish" -v q --nologo \
    -p:PublishTrimmed=false -p:RunAOTCompilation=false
  mkdir -p "$here/build/assets"
  mv "$here/build/publish/wwwroot" "$site"
  find "$site" \( -name '*.gz' -o -name '*.br' -o -name '*.pdb' -o -name 'web.config' -o -name 'service-worker*' \) -delete
  # The files are inside the app already, so the browser's own way of keeping them is not needed.
  sed -i '/navigator.serviceWorker.register/d' "$site/index.html"
  if grep -q serviceWorker "$site/index.html"; then echo "index.html still registers a service worker"; exit 1; fi
  grep -q '<base href="/" />' "$site/index.html"
  grep -q 'medreach.ecews.org' "$site/appsettings.Production.json"
fi

cd "$here"
gradle --no-daemon -q "assemble$1"
ls -la app/build/outputs/apk/*/*.apk
