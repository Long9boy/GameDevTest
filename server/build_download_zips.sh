#!/usr/bin/env bash
set -euo pipefail

APP_DIR="/opt/gamedev-server"
CURRENT_DIR="$APP_DIR/patches/current"
DL_DIR="$APP_DIR/downloads"
SERVER_URL="${SERVER_URL:-https://long9boy.expsolution.io}"
GAME_VERSION="${1:-}"

if ! command -v zip >/dev/null 2>&1; then
  echo "Installing zip utility..."
  sudo apt-get update -qq && sudo apt-get install -y -qq zip
fi

mkdir -p "$DL_DIR"

if [ ! -d "$CURRENT_DIR" ] || [ -z "$(ls -A "$CURRENT_DIR" 2>/dev/null || true)" ]; then
  echo "[BuildZips] patches/current is empty; skipping zip generation."
  exit 0
fi

# Detect version from patch_manifest.json if not passed
if [ -z "$GAME_VERSION" ] && [ -f "$APP_DIR/patches/patch_manifest.json" ]; then
  GAME_VERSION="$(node -e "try{console.log(JSON.parse(require('fs').readFileSync('$APP_DIR/patches/patch_manifest.json','utf8')).gameVersion||'1.0.0')}catch{console.log('1.0.0')}")"
fi
GAME_VERSION="${GAME_VERSION:-1.0.0}"

# Build temporary staging folder with symlinks + generated server_config.json
STAGE_DIR="$(mktemp -d /tmp/gamedev-zip-XXXXXX)"
trap 'rm -rf "$STAGE_DIR"' EXIT

PKG_ROOT="$STAGE_DIR/WutheringImpact"
mkdir -p "$PKG_ROOT"

for item in "$CURRENT_DIR"/*; do
  [ -e "$item" ] || continue
  base="$(basename "$item")"
  if [ "$base" = "server_config.json" ] || [ "$base" = "local_patch_state.json" ] || [ "$base" = "_PendingUpdate" ] || [ "$base" = "_PatchTemp" ]; then
    continue
  fi
  ln -s "$item" "$PKG_ROOT/$base"
done

cat > "$PKG_ROOT/server_config.json" <<EOF
{
  "serverUrl": "$SERVER_URL",
  "gameVersion": "$GAME_VERSION",
  "autoUpdateEnabled": true
}
EOF

echo "=== [1/2] Building WutheringImpact-Launcher-Win64.zip (Core Client + server_config.json) ==="
TMP_LAUNCHER="$DL_DIR/WutheringImpact-Launcher-Win64.zip.tmp"
rm -f "$TMP_LAUNCHER"
(
  cd "$STAGE_DIR"
  zip -r -1 -q "$TMP_LAUNCHER" WutheringImpact -x "WutheringImpact/DATA/*"
)
mv -f "$TMP_LAUNCHER" "$DL_DIR/WutheringImpact-Launcher-Win64.zip"

echo "=== [2/2] Building WutheringImpact-Full-Win64.zip (Core Client + DATA/FINAL/*.wad) ==="
TMP_FULL="$DL_DIR/WutheringImpact-Full-Win64.zip.tmp"
rm -f "$TMP_FULL"
(
  cd "$STAGE_DIR"
  # Use -n .wad to store already-LZ4-compressed .wad files at maximum speed
  zip -r -1 -n .wad -q "$TMP_FULL" WutheringImpact
)
mv -f "$TMP_FULL" "$DL_DIR/WutheringImpact-Full-Win64.zip"

ls -lh "$DL_DIR"
echo "=== Download packages ready for $SERVER_URL ==="
