#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 6 ]]; then
  echo "usage: $0 <artifact-root> <payload-root> <installer> <version> <rid> <icon-ico>" >&2
  exit 2
fi

artifact_root="$(cd "$1" && pwd)"
payload_root="$(cd "$2" && pwd)"
installer_binary="$(cd "$(dirname "$3")" && pwd)/$(basename "$3")"
version="$4"
rid="$5"
icon_source="$(cd "$(dirname "$6")" && pwd)/$(basename "$6")"

case "$rid" in
  osx-x64) mac_arch="x86_64" ;;
  osx-arm64) mac_arch="arm64" ;;
  *) echo "unsupported macOS RID: $rid" >&2; exit 2 ;;
esac

for command_name in clang pkgbuild hdiutil sips iconutil; do
  command -v "$command_name" >/dev/null || { echo "$command_name is required" >&2; exit 1; }
done
[[ -f "$icon_source" ]] || { echo "application icon is missing: $icon_source" >&2; exit 1; }

work_root="$artifact_root/macos-packaging"
case "$work_root" in
  "$artifact_root"/*) ;;
  *) echo "unsafe packaging path: $work_root" >&2; exit 1 ;;
esac
rm -rf "$work_root"
mkdir -p "$work_root"

iconset="$work_root/BelfProgramIcon.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  double_size=$((size * 2))
  sips -s format png -z "$size" "$size" "$icon_source" \
    --out "$iconset/icon_${size}x${size}.png" >/dev/null
  sips -s format png -z "$double_size" "$double_size" "$icon_source" \
    --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done
icns="$work_root/BelfProgramIcon.icns"
iconutil -c icns "$iconset" -o "$icns"

# Keep the icon inside the real desktop app bundle as well as the launcher.
# This also makes the fallback tar archive display the BELF icon correctly.
install -d "$payload_root/BELF.Desktop.app/Contents/Resources"
install -m 0644 "$icns" \
  "$payload_root/BELF.Desktop.app/Contents/Resources/BelfProgramIcon.icns"

pkg_root="$work_root/pkg-root"
install_root="$pkg_root/Library/Application Support/BELF Client"
launcher_app="$pkg_root/Applications/BELF.app"
install -d \
  "$install_root" \
  "$launcher_app/Contents/MacOS" \
  "$launcher_app/Contents/Resources" \
  "$pkg_root/usr/local/bin"

cp -a "$payload_root"/. "$install_root/"
rm -f "$install_root/appsettings.json"
install -m 0755 "$installer_binary" "$install_root/BELF.Installer"
chmod 0755 \
  "$install_root/BELF.Client" \
  "$install_root/BELF.ActivationBootstrap" \
  "$install_root/BELF.Desktop.app/Contents/MacOS/BELF.Desktop"
install -m 0644 "$icns" "$launcher_app/Contents/Resources/BelfProgramIcon.icns"
install -d "$install_root/BELF.Desktop.app/Contents/Resources"
install -m 0644 "$icns" \
  "$install_root/BELF.Desktop.app/Contents/Resources/BelfProgramIcon.icns"

launcher_source="$work_root/belf-launcher.c"
cat > "$launcher_source" <<'LAUNCHER'
#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

int main(void)
{
    const char *client = "/Library/Application Support/BELF Client/BELF.Client";
    char *const arguments[] = { (char *)client, "--desktop", NULL };
    execv(client, arguments);
    fprintf(stderr, "Unable to launch BELF: %s\n", strerror(errno));
    return 127;
}
LAUNCHER
clang -Os -arch "$mac_arch" -mmacosx-version-min=13.0 \
  "$launcher_source" -o "$launcher_app/Contents/MacOS/BELF"

cat > "$launcher_app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "https://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleDevelopmentRegion</key><string>en</string>
  <key>CFBundleDisplayName</key><string>BELF</string>
  <key>CFBundleExecutable</key><string>BELF</string>
  <key>CFBundleIconFile</key><string>BelfProgramIcon</string>
  <key>CFBundleIdentifier</key><string>uz.belf.client</string>
  <key>CFBundleName</key><string>BELF</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

cat > "$pkg_root/usr/local/bin/belf-client" <<'CLIENT'
#!/bin/sh
if [ "$#" -eq 0 ]; then
  set -- --desktop
fi
exec "/Library/Application Support/BELF Client/BELF.Client" "$@"
CLIENT
chmod 0755 "$pkg_root/usr/local/bin/belf-client"

cat > "$pkg_root/usr/local/bin/belf-client-configure" <<'CONFIGURE'
#!/bin/sh
exec "/Library/Application Support/BELF Client/BELF.Installer" \
  --configure-only --install-root "/Library/Application Support/BELF Client" "$@"
CONFIGURE
chmod 0755 "$pkg_root/usr/local/bin/belf-client-configure"

if [[ -n "${BELF_MACOS_APPLICATION_IDENTITY:-}" ]]; then
  command -v codesign >/dev/null || { echo "codesign is required for application signing" >&2; exit 1; }
  entitlements="$work_root/dotnet.entitlements"
  cat > "$entitlements" <<'ENTITLEMENTS'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "https://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>com.apple.security.cs.allow-jit</key><true/>
</dict>
</plist>
ENTITLEMENTS

  signing_args=(--force --options runtime --timestamp --sign "$BELF_MACOS_APPLICATION_IDENTITY")
  for native_binary in \
    "$install_root/BELF.Client" \
    "$install_root/BELF.Installer" \
    "$install_root/BELF.ActivationBootstrap" \
    "$install_root/BELF.Desktop.app/Contents/MacOS/Photino.Native.dylib"; do
    codesign "${signing_args[@]}" "$native_binary"
  done
  codesign "${signing_args[@]}" --entitlements "$entitlements" \
    "$install_root/BELF.Desktop.app/Contents/MacOS/BELF.Desktop"
  codesign "${signing_args[@]}" "$install_root/BELF.Desktop.app"
  codesign "${signing_args[@]}" "$launcher_app/Contents/MacOS/BELF"
  codesign "${signing_args[@]}" "$launcher_app"
fi

scripts_root="$work_root/pkg-scripts"
mkdir -p "$scripts_root"
cat > "$scripts_root/postinstall" <<'POSTINSTALL'
#!/bin/sh
set -e
root="/Library/Application Support/BELF Client"
if [ ! -s "$root/appsettings.json" ]; then
  "$root/BELF.Installer" --configure-only --unattended --mode saas \
    --install-root "$root"
else
  "$root/BELF.Installer" --service-only --install-root "$root"
fi
exit 0
POSTINSTALL
chmod 0755 "$scripts_root/postinstall"

pkg_output="$artifact_root/BELF_Client_${version}_${rid}.pkg"
pkg_args=(
  --root "$pkg_root"
  --scripts "$scripts_root"
  --identifier uz.belf.client
  --version "$version"
  --install-location /
)
if [[ -n "${BELF_MACOS_INSTALLER_IDENTITY:-}" ]]; then
  pkg_args+=(--sign "$BELF_MACOS_INSTALLER_IDENTITY")
fi
pkgbuild "${pkg_args[@]}" "$pkg_output"
pkgutil --payload-files "$pkg_output" >/dev/null

dmg_root="$work_root/dmg-root"
mkdir -p "$dmg_root"
cp "$pkg_output" "$dmg_root/Install BELF.pkg"
dmg_output="$artifact_root/BELF_Client_${version}_${rid}.dmg"
hdiutil create \
  -volname "BELF Client $version" \
  -srcfolder "$dmg_root" \
  -ov -format UDZO "$dmg_output" >/dev/null

rm -rf "$work_root"
echo "macOS installers: $pkg_output, $dmg_output"
