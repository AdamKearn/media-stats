#!/usr/bin/env bash
# Builds release ZIPs for both platforms into ./dist.
#   ./build/package.sh            # build + test + package
#   SKIP_TESTS=1 ./build/package.sh
# Requires the .NET 10 SDK (set DOTNET=/path/to/dotnet if it is not on PATH).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-dotnet}"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props" | head -1)"
JF_ABI="$(sed -n 's:.*<JellyfinTargetAbi>\(.*\)</JellyfinTargetAbi>.*:\1:p' "$ROOT/src/MediaStats.Jellyfin/MediaStats.Jellyfin.csproj" | head -1)"
JF_VERSION="$(sed -n 's:.*<JellyfinVersion>\(.*\)</JellyfinVersion>.*:\1:p' "$ROOT/src/MediaStats.Jellyfin/MediaStats.Jellyfin.csproj" | head -1)"
EMBY_VERSION="$(sed -n 's:.*<EmbyVersion>\(.*\)</EmbyVersion>.*:\1:p' "$ROOT/src/MediaStats.Emby/MediaStats.Emby.csproj" | head -1)"
DIST="$ROOT/dist"
STAGE="$ROOT/artifacts/stage"

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
rm -rf "$DIST" "$STAGE"
mkdir -p "$DIST" "$STAGE/jellyfin" "$STAGE/emby"

if [ "${SKIP_TESTS:-0}" != "1" ]; then
  echo "==> Running tests"
  "$DOTNET" test "$ROOT/tests/MediaStats.Tests" -c Release --nologo -v q
fi

echo "==> Building Jellyfin plugin (Jellyfin $JF_VERSION, targetAbi $JF_ABI)"
"$DOTNET" publish "$ROOT/src/MediaStats.Jellyfin" -c Release -o "$ROOT/artifacts/jellyfin" --nologo -v q
cp "$ROOT/artifacts/jellyfin/MediaStats.Jellyfin.dll" "$ROOT/artifacts/jellyfin/MediaStats.Core.dll" "$STAGE/jellyfin/"
cp "$ROOT/assets/thumb.png" "$STAGE/jellyfin/thumb.png"
TIMESTAMP="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
cat > "$STAGE/jellyfin/meta.json" <<EOF
{
  "category": "General",
  "changelog": "See README.md",
  "description": "Playback, user and library analytics dashboard with historical tracking.",
  "guid": "871099f9-3c49-4644-ba0d-a385d8614e89",
  "name": "MediaStats",
  "overview": "Analytics and statistics for your media server",
  "owner": "MediaStats",
  "targetAbi": "$JF_ABI",
  "timestamp": "$TIMESTAMP",
  "version": "$VERSION.0",
  "status": "Active",
  "autoUpdate": false,
  "imagePath": "thumb.png",
  "assemblies": ["MediaStats.Core.dll", "MediaStats.Jellyfin.dll"]
}
EOF

echo "==> Building Emby plugin (Emby SDK $EMBY_VERSION)"
"$DOTNET" build "$ROOT/src/MediaStats.Emby" -c Release -o "$ROOT/artifacts/emby" --nologo -v q
cp "$ROOT/artifacts/emby/MediaStats.Emby.dll" "$STAGE/emby/"

zipdir() { # zipdir <source dir> <zip file>
  if command -v zip >/dev/null 2>&1; then (cd "$1" && zip -qr "$2" .)
  elif command -v powershell >/dev/null 2>&1; then powershell -NoProfile -Command "Compress-Archive -Path '$(cygpath -w "$1" 2>/dev/null || echo "$1")\\*' -DestinationPath '$(cygpath -w "$2" 2>/dev/null || echo "$2")' -Force"
  else (cd "$1" && python3 -m zipfile -c "$2" .); fi
}
JF_ZIP="$DIST/MediaStats-Jellyfin-$VERSION.zip"
EMBY_ZIP="$DIST/MediaStats-Emby-$VERSION.zip"
zipdir "$STAGE/jellyfin" "$JF_ZIP"
zipdir "$STAGE/emby" "$EMBY_ZIP"

(cd "$DIST" && for f in *.zip; do
  if command -v sha256sum >/dev/null 2>&1; then sha256sum "$f"; else shasum -a 256 "$f"; fi
done > SHA256SUMS.txt)
md5() { if command -v md5sum >/dev/null 2>&1; then md5sum "$1" | cut -d' ' -f1; else md5 -q "$1"; fi; }
echo "==> Done"
echo "  $JF_ZIP   (md5 $(md5 "$JF_ZIP"))"
echo "  $EMBY_ZIP (md5 $(md5 "$EMBY_ZIP"))"
