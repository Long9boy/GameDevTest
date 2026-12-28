#!/usr/bin/env bash
set -euo pipefail

APP_DIR="/opt/gamedev-server"

echo "=== [1/4] Checking Node.js >= 18 & zip ==="
if ! command -v node >/dev/null 2>&1 || [ "$(node -v | sed 's/v//' | cut -d. -f1)" -lt 18 ]; then
  echo "Installing Node.js 20 LTS..."
  curl -fsSL https://deb.nodesource.com/setup_20.x | sudo -E bash -
  sudo apt-get install -y nodejs
fi
if ! command -v zip >/dev/null 2>&1; then
  sudo apt-get update -qq && sudo apt-get install -y -qq zip
fi
node -v

echo "=== [2/4] Preparing $APP_DIR & freeing port 80 ==="
sudo mkdir -p "$APP_DIR/data" "$APP_DIR/patches/current" "$APP_DIR/public/assets" "$APP_DIR/downloads"
sudo chown -R ubuntu:ubuntu "$APP_DIR"
sudo systemctl disable --now nginx apache2 2>/dev/null || true

echo "=== [3/4] Generating initial patch manifest ==="
node "$APP_DIR/generate_patch_manifest.js" || true

echo "=== [4/4] Installing & starting systemd service on port 80 ==="
sudo cp "$APP_DIR/gamedev-server.service" /etc/systemd/system/gamedev-server.service
sudo systemctl daemon-reload
sudo systemctl enable gamedev-server.service
sudo systemctl restart gamedev-server.service
sleep 1
sudo systemctl status gamedev-server.service --no-pager || true
curl -fsS http://127.0.0.1/health && echo ""
echo "=== DONE! Server & Download Portal running on port 80 (https://long9boy.expsolution.io). ==="
