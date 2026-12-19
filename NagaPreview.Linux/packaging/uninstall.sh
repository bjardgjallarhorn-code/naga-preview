#!/usr/bin/env bash
# Removes Naga Preview for the current user. Settings stay in ~/.local/share/NagaPreview unless you pass --purge.
set -euo pipefail
data="${XDG_DATA_HOME:-$HOME/.local/share}"
rm -rf "$HOME/.local/opt/naga-preview"
rm -f "$HOME/.local/bin/naga-preview" "$data/applications/naga-preview.desktop"
for size in 16 22 24 32 48 64 128 256; do rm -f "$data/icons/hicolor/${size}x${size}/apps/naga-preview.png"; done
command -v update-desktop-database >/dev/null && update-desktop-database "$data/applications" >/dev/null 2>&1 || true
if [ "${1:-}" = "--purge" ]; then
  rm -rf "$data/NagaPreview"
  echo "Naga Preview and its settings were removed."
else
  echo "Naga Preview was removed. Your settings are still in $data/NagaPreview (run with --purge to delete them)."
fi
