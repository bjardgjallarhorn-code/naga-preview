#!/usr/bin/env bash
# Installs Naga Preview for the current user (no root needed):
#   program   ~/.local/opt/naga-preview
#   command   ~/.local/bin/naga-preview
#   menu      ~/.local/share/applications/naga-preview.desktop
#   icons     ~/.local/share/icons/hicolor/<size>/apps/naga-preview.png
# Run it from the unpacked folder:  ./install.sh
set -euo pipefail
here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
dest="$HOME/.local/opt/naga-preview"
mkdir -p "$dest"
bin="$HOME/.local/bin"
apps="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
icons="${XDG_DATA_HOME:-$HOME/.local/share}/icons/hicolor"

echo "Installing Naga Preview to $dest"
# Replace the old program files but never touch settings (~/.local/share/NagaPreview).
find "$dest" -mindepth 1 -maxdepth 1 -exec rm -rf {} +
cp -a "$here/app/." "$dest/"
chmod +x "$dest/NagaPreview" 2>/dev/null || true

mkdir -p "$bin"
if [ -x "$dest/NagaPreview" ]; then
  ln -sf "$dest/NagaPreview" "$bin/naga-preview"
else
  # Framework-dependent build: start it through the .NET runtime.
  cat > "$bin/naga-preview" <<EOF
#!/usr/bin/env bash
exec dotnet "$dest/NagaPreview.dll" "\$@"
EOF
  chmod +x "$bin/naga-preview"
fi

for size in 16 22 24 32 48 64 128 256; do
  if [ -f "$here/icons/naga-preview-$size.png" ]; then
    mkdir -p "$icons/${size}x${size}/apps"
    cp "$here/icons/naga-preview-$size.png" "$icons/${size}x${size}/apps/naga-preview.png"
  fi
done
mkdir -p "$apps"
sed "s|^Exec=.*|Exec=$bin/naga-preview|" "$here/naga-preview.desktop" > "$apps/naga-preview.desktop"
command -v update-desktop-database >/dev/null && update-desktop-database "$apps" >/dev/null 2>&1 || true
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q -t "$icons" >/dev/null 2>&1 || true

# Check what the program needs from the system.
missing=()
for lib in libX11.so.6 libXcomposite.so.1 libXrandr.so.2 libcairo.so.2 libpangocairo-1.0.so.0 libgtk-3.so.0; do
  ldconfig -p 2>/dev/null | grep -q "$lib" || missing+=("$lib")
done
if [ ${#missing[@]} -gt 0 ]; then
  echo
  echo "Warning: these system libraries were not found: ${missing[*]}"
  echo "  Debian / Ubuntu / Mint:  sudo apt install libgtk-3-0 libxcomposite1 libxrandr2"
  echo "  Fedora:                  sudo dnf install gtk3 libXcomposite libXrandr"
  echo "  Arch / Manjaro:          sudo pacman -S gtk3 libxcomposite libxrandr"
fi
if [ ! -x "$dest/NagaPreview" ] && ! command -v dotnet >/dev/null; then
  echo
  echo "Warning: this build needs the .NET 10 runtime, which isn't installed."
  echo "  See https://learn.microsoft.com/dotnet/core/install/linux (package: dotnet-runtime-10.0)."
fi
case ":$PATH:" in *":$bin:"*) ;; *) echo; echo "Note: $bin is not on your PATH; start Naga Preview from your applications menu, or add it to PATH.";; esac

echo
echo "Done. Start \"Naga Preview\" from your applications menu, or run: naga-preview"
