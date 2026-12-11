#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 6 ]]; then
  echo "usage: $0 <artifact-root> <payload-root> <installer> <version> <rid> <icon-svg>" >&2
  exit 2
fi

artifact_root="$(cd "$1" && pwd)"
payload_root="$(cd "$2" && pwd)"
installer_binary="$(cd "$(dirname "$3")" && pwd)/$(basename "$3")"
version="$4"
rid="$5"
icon_source="$(cd "$(dirname "$6")" && pwd)/$(basename "$6")"

case "$rid" in
  linux-x64)
    deb_arch="amd64"
    rpm_arch="x86_64"
    ;;
  linux-arm64)
    deb_arch="arm64"
    rpm_arch="aarch64"
    ;;
  *)
    echo "unsupported Linux RID: $rid" >&2
    exit 2
    ;;
esac

command -v dpkg-deb >/dev/null || { echo "dpkg-deb is required" >&2; exit 1; }
[[ -x "$installer_binary" ]] || chmod 0755 "$installer_binary"
[[ -f "$icon_source" ]] || { echo "application icon is missing: $icon_source" >&2; exit 1; }

work_root="$artifact_root/linux-packaging"
case "$work_root" in
  "$artifact_root"/*) ;;
  *) echo "unsafe packaging path: $work_root" >&2; exit 1 ;;
esac
rm -rf "$work_root"
mkdir -p "$work_root"

stage_package_root() {
  local root="$1"
  install -d \
    "$root/opt/belf-client" \
    "$root/usr/bin" \
    "$root/usr/lib/systemd/system" \
    "$root/usr/share/applications" \
    "$root/usr/share/icons/hicolor/scalable/apps"

  cp -a "$payload_root"/. "$root/opt/belf-client/"
  rm -f "$root/opt/belf-client/appsettings.json"
  install -m 0755 "$installer_binary" "$root/opt/belf-client/BELF.Installer"
  chmod 0755 \
    "$root/opt/belf-client/BELF.Client" \
    "$root/opt/belf-client/BELF.Desktop" \
    "$root/opt/belf-client/BELF.ActivationBootstrap"
  install -m 0644 "$icon_source" \
    "$root/usr/share/icons/hicolor/scalable/apps/uz.belf.BELF.svg"

  cat > "$root/usr/bin/belf-client" <<'LAUNCHER'
#!/bin/sh
exec /opt/belf-client/BELF.Client --desktop "$@"
LAUNCHER
  chmod 0755 "$root/usr/bin/belf-client"

  cat > "$root/usr/bin/belf-client-configure" <<'CONFIGURE'
#!/bin/sh
set -e
/opt/belf-client/BELF.Installer \
  --configure-only --no-service --install-root /opt/belf-client "$@"
systemctl restart belf-client.service
CONFIGURE
  chmod 0755 "$root/usr/bin/belf-client-configure"

  cat > "$root/usr/share/applications/uz.belf.BELF.desktop" <<'DESKTOP'
[Desktop Entry]
Type=Application
Name=BELF
Comment=BELF corporate workspace
Exec=/usr/bin/belf-client
Icon=uz.belf.BELF
Terminal=false
Categories=Network;Office;
StartupNotify=true
DESKTOP
  chmod 0644 "$root/usr/share/applications/uz.belf.BELF.desktop"

  cat > "$root/usr/lib/systemd/system/belf-client.service" <<'SERVICE'
[Unit]
Description=BELF Client Agent
After=network-online.target
Wants=network-online.target

[Service]
Type=simple
WorkingDirectory=/opt/belf-client
ExecStart=/opt/belf-client/BELF.Client --auto-start
Restart=always
RestartSec=5
NoNewPrivileges=true

[Install]
WantedBy=multi-user.target
SERVICE
  chmod 0644 "$root/usr/lib/systemd/system/belf-client.service"
}

deb_root="$work_root/deb-root"
mkdir -p "$deb_root/DEBIAN"
stage_package_root "$deb_root"
installed_size="$(du -sk "$deb_root/opt" "$deb_root/usr" | awk '{total += $1} END {print total}')"

cat > "$deb_root/DEBIAN/control" <<CONTROL
Package: belf-client
Version: $version
Section: net
Priority: optional
Architecture: $deb_arch
Installed-Size: $installed_size
Maintainer: BELF <support@belf.uz>
Depends: libgtk-3-0 | libgtk-3-0t64, libwebkit2gtk-4.1-0, libnotify4
Description: BELF corporate workspace and endpoint client
 Native BELF desktop WebView and background endpoint agent.
CONTROL

cat > "$deb_root/DEBIAN/postinst" <<'POSTINST'
#!/bin/sh
set -e
root=/opt/belf-client
if [ ! -s "$root/appsettings.json" ]; then
  "$root/BELF.Installer" --configure-only --unattended --mode saas \
    --install-root "$root" --no-service
fi
systemctl daemon-reload
systemctl enable --now belf-client.service
exit 0
POSTINST
chmod 0755 "$deb_root/DEBIAN/postinst"

cat > "$deb_root/DEBIAN/prerm" <<'PRERM'
#!/bin/sh
set -e
if [ "${1:-}" = remove ] || [ "${1:-}" = deconfigure ]; then
  systemctl disable --now belf-client.service >/dev/null 2>&1 || true
fi
exit 0
PRERM
chmod 0755 "$deb_root/DEBIAN/prerm"

cat > "$deb_root/DEBIAN/postrm" <<'POSTRM'
#!/bin/sh
set -e
systemctl daemon-reload >/dev/null 2>&1 || true
exit 0
POSTRM
chmod 0755 "$deb_root/DEBIAN/postrm"

deb_output="$artifact_root/BELF_Client_${version}_${rid}.deb"
dpkg-deb --build --root-owner-group "$deb_root" "$deb_output"
dpkg-deb --info "$deb_output" >/dev/null

command -v rpmbuild >/dev/null || { echo "rpmbuild is required (install the rpm package)" >&2; exit 1; }
command -v rpm >/dev/null || { echo "rpm is required" >&2; exit 1; }
rpm_content="$work_root/rpm-content"
mkdir -p "$rpm_content"
for path in opt usr; do
  cp -a "$deb_root/$path" "$rpm_content/"
done

rpm_top="$work_root/rpmbuild"
mkdir -p "$rpm_top"/{BUILD,BUILDROOT,RPMS,SOURCES,SPECS,SRPMS}
spec="$rpm_top/SPECS/belf-client.spec"
cat > "$spec" <<'SPEC'
Name: belf-client
Version: @VERSION@
Release: 1
Summary: BELF corporate workspace and endpoint client
License: Proprietary
BuildArch: @ARCH@
AutoReqProv: no
Requires: glibc, libstdc++, gtk3, webkit2gtk4.1, libnotify

%description
Native BELF desktop WebView and background endpoint agent.

%prep

%build

%install
rm -rf "%{buildroot}"
mkdir -p "%{buildroot}"
cp -a "@CONTENT@/." "%{buildroot}/"

%post
root=/opt/belf-client
if [ ! -s "$root/appsettings.json" ]; then
  "$root/BELF.Installer" --configure-only --unattended --mode saas --install-root "$root" --no-service
fi
systemctl daemon-reload
systemctl enable --now belf-client.service

%preun
if [ "$1" -eq 0 ]; then
  systemctl disable --now belf-client.service >/dev/null 2>&1 || true
fi

%files
/opt/belf-client
/usr/bin/belf-client
/usr/bin/belf-client-configure
/usr/lib/systemd/system/belf-client.service
/usr/share/applications/uz.belf.BELF.desktop
/usr/share/icons/hicolor/scalable/apps/uz.belf.BELF.svg

%changelog
* Thu Dec 11 2026 BELF <support@belf.uz> - @VERSION@-1
- Cross-platform native installer.
SPEC
sed -i \
  -e "s|@VERSION@|$version|g" \
  -e "s|@ARCH@|$rpm_arch|g" \
  -e "s|@CONTENT@|$rpm_content|g" \
  "$spec"

rpmbuild --define "_topdir $rpm_top" --define "_build_id_links none" -bb "$spec"
rpm_candidates=("$rpm_top/RPMS/$rpm_arch/"*.rpm)
if [[ ${#rpm_candidates[@]} -ne 1 || ! -f "${rpm_candidates[0]}" ]]; then
  echo "RPM output was not produced" >&2
  exit 1
fi
rpm_output="$artifact_root/BELF_Client_${version}_${rid}.rpm"
cp "${rpm_candidates[0]}" "$rpm_output"
rpm -qip "$rpm_output" >/dev/null

rm -rf "$work_root"
echo "Linux installers: $deb_output, $rpm_output"
