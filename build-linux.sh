#!/usr/bin/env bash
# Builds Naga Preview for Linux and packages it as an installable tarball:
#   dist/NagaPreview-v<version>-linux-x64.tar.gz   (app/, icons/, install.sh, uninstall.sh, README.md, TESTING.md)
# Default: self-contained (includes .NET; needs internet once for the runtime pack).
# --framework-dependent: smaller, needs the .NET 10 runtime on the machine that runs it.
set -euo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
version="$(sed -n 's/.*Version = "\(.*\)".*/\1/p' "$root/NagaPreview/Services/AppInfo.cs")"
mode="${1:-}"
project="$root/NagaPreview.Linux/NagaPreview.Linux.csproj"
dist="$root/dist"
package="$dist/NagaPreview-v$version-linux"
tarball="$dist/NagaPreview-v$version-linux-x64.tar.gz"

command -v dotnet >/dev/null || { echo "The .NET 10 SDK is needed: https://learn.microsoft.com/dotnet/core/install/linux"; exit 1; }
rm -rf "$package" "$dist/publish-linux" "$tarball"
mkdir -p "$package/app" "$package/icons"

if [ "$mode" = "--framework-dependent" ]; then
  dotnet publish "$project" -c Release -p:Version="$version" -p:DebugType=None -o "$dist/publish-linux"
else
  dotnet publish "$project" -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
    -p:DebugType=None -p:Version="$version" -o "$dist/publish-linux"
fi

cp -a "$dist/publish-linux/." "$package/app/"
cp "$root"/NagaPreview.Linux/Assets/naga-preview-*.png "$package/icons/"
cp "$root"/NagaPreview.Linux/packaging/install.sh "$root"/NagaPreview.Linux/packaging/uninstall.sh \
   "$root"/NagaPreview.Linux/packaging/naga-preview.desktop "$package/"
cp "$root"/NagaPreview.Linux/README.md "$root"/NagaPreview.Linux/TESTING.md "$package/"
chmod +x "$package/install.sh" "$package/uninstall.sh"
tar -C "$dist" -czf "$tarball" "$(basename "$package")"
echo "BUILD OK: $tarball ($(du -h "$tarball" | cut -f1))"
