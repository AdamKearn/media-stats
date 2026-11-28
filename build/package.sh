#!/usr/bin/env bash
# Builds the release DLLs for both platforms into ./dist:
#   dist/MediaStats.Jellyfin.dll   (single file: core compiled in)
#   dist/MediaStats.Emby.dll       (single file: core compiled in)
#   dist/SHA256SUMS.txt
#
#   ./build/package.sh                  # test + build
#   SKIP_TESTS=1 ./build/package.sh
#   VERSION=1.2.0 ./build/package.sh    # override the version in Directory.Build.props
# Requires the .NET 10 SDK (set DOTNET=/path/to/dotnet if it is not on PATH).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-dotnet}"
VERSION="${VERSION:-$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props" | head -1)}"
if ! [[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "VERSION must look like 1.2.3 (got '$VERSION')" >&2; exit 1
fi
JF_ABI="$(sed -n 's:.*<JellyfinTargetAbi>\(.*\)</JellyfinTargetAbi>.*:\1:p' "$ROOT/src/MediaStats.Jellyfin/MediaStats.Jellyfin.csproj" | head -1)"
JF_VERSION="$(sed -n 's:.*<JellyfinVersion>\(.*\)</JellyfinVersion>.*:\1:p' "$ROOT/src/MediaStats.Jellyfin/MediaStats.Jellyfin.csproj" | head -1)"
EMBY_VERSION="$(sed -n 's:.*<EmbyVersion>\(.*\)</EmbyVersion>.*:\1:p' "$ROOT/src/MediaStats.Emby/MediaStats.Emby.csproj" | head -1)"
DIST="$ROOT/dist"
VERSION_PROPS=(-p:Version="$VERSION" -p:AssemblyVersion="$VERSION.0" -p:FileVersion="$VERSION.0")

export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
rm -rf "$DIST" "$ROOT/artifacts"
mkdir -p "$DIST"

if [ "${SKIP_TESTS:-0}" != "1" ]; then
  echo "==> Running tests"
  "$DOTNET" test "$ROOT/tests/MediaStats.Tests" -c Release --nologo -v q
fi

echo "==> Building Jellyfin plugin $VERSION (Jellyfin $JF_VERSION, targetAbi $JF_ABI)"
"$DOTNET" build "$ROOT/src/MediaStats.Jellyfin" -c Release -o "$ROOT/artifacts/jellyfin" --nologo -v q "${VERSION_PROPS[@]}"
cp "$ROOT/artifacts/jellyfin/MediaStats.Jellyfin.dll" "$DIST/"

echo "==> Building Emby plugin $VERSION (Emby SDK $EMBY_VERSION)"
"$DOTNET" build "$ROOT/src/MediaStats.Emby" -c Release -o "$ROOT/artifacts/emby" --nologo -v q "${VERSION_PROPS[@]}"
cp "$ROOT/artifacts/emby/MediaStats.Emby.dll" "$DIST/"

(cd "$DIST" && for f in *.dll; do
  if command -v sha256sum >/dev/null 2>&1; then sha256sum "$f"; else shasum -a 256 "$f"; fi
done > SHA256SUMS.txt)

echo "==> Done"
ls -l "$DIST"
