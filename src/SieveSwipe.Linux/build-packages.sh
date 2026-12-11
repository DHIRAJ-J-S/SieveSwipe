#!/bin/bash
# Usage: build-packages.sh <publish folder> <version> <path to appimagetool>
# The file names carry no version, so the README's install commands always fetch the latest release.
set -euo pipefail
umask 022
cd "$(dirname "$0")/../.."
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
app="$work/app" deb="$work/deb"

mkdir -p "$app/usr/bin"
cp -r --no-preserve=mode "$1/." "$app/usr/bin/"
chmod +x "$app/usr/bin/sieveswipe"
cp .github/icon.png "$app/sieveswipe.png"
ln -s usr/bin/sieveswipe "$app/AppRun"
cat > "$app/sieveswipe.desktop" <<'END'
[Desktop Entry]
Type=Application
Name=SieveSwipe
Comment=Sort the files in a folder one at a time
Exec=sieveswipe %f
Icon=sieveswipe
Categories=Utility;
END

mkdir -p "$deb"/{DEBIAN,usr/lib,usr/bin,usr/share/applications,usr/share/icons/hicolor/256x256/apps,usr/share/doc/sieveswipe}
cp -r "$app/usr/bin" "$deb/usr/lib/sieveswipe"
ln -s ../lib/sieveswipe/sieveswipe "$deb/usr/bin/sieveswipe"
cp --no-preserve=mode "$app/sieveswipe.desktop" "$deb/usr/share/applications/"
cp --no-preserve=mode .github/icon.png "$deb/usr/share/icons/hicolor/256x256/apps/sieveswipe.png"
cp --no-preserve=mode LICENSE "$deb/usr/share/doc/sieveswipe/copyright"
cat > "$deb/DEBIAN/control" <<END
Package: sieveswipe
Version: $2
Architecture: amd64
Maintainer: DHIRAJ-J-S <77600726+DHIRAJ-J-S@users.noreply.github.com>
Homepage: https://github.com/DHIRAJ-J-S/SieveSwipe
Section: utils
Priority: optional
Installed-Size: $(du -sk "$deb/usr" | cut -f1)
Depends: libc6, libstdc++6, libfontconfig1, libx11-6, libice6, libsm6, libxext6, libxrandr2, libxi6, libxcursor1, libgl1, libglib2.0-bin
Recommends: gstreamer1.0-plugins-base, gstreamer1.0-plugins-good, gstreamer1.0-libav
Description: Sort the files in a folder one at a time
 SieveSwipe shows one file at a time. Keep it, delete it or skip it. Nothing
 goes to the trash until you confirm at the end.
END

# Library names instead of package names, because Fedora and openSUSE name their packages differently.
cat > "$work/sieveswipe.spec" <<END
%global debug_package %{nil}
%global __os_install_post %{nil}
%global _build_id_links none
%global _binary_payload w19.zstdio
Name: sieveswipe
Version: $2
Release: 1
Summary: Sort the files in a folder one at a time
License: MIT
URL: https://github.com/DHIRAJ-J-S/SieveSwipe
AutoReqProv: no
Requires: libstdc++.so.6()(64bit), libfontconfig.so.1()(64bit), libX11.so.6()(64bit), libICE.so.6()(64bit), libSM.so.6()(64bit), libXext.so.6()(64bit), libXrandr.so.2()(64bit), libXi.so.6()(64bit), libXcursor.so.1()(64bit), libGL.so.1()(64bit), /usr/bin/gio
Recommends: (gstreamer1-plugins-base or gstreamer-plugins-base), (gstreamer1-plugins-good or gstreamer-plugins-good)
%description
SieveSwipe shows one file at a time. Keep it, delete it or skip it. Nothing
goes to the trash until you confirm at the end.
%install
cp -a "$deb/usr" %{buildroot}/
%files
/usr/bin/sieveswipe
/usr/lib/sieveswipe
/usr/share/applications/sieveswipe.desktop
/usr/share/icons/hicolor/256x256/apps/sieveswipe.png
%license /usr/share/doc/sieveswipe/copyright
END

mkdir -p artifacts
rpmbuild -bb --quiet --target x86_64 --define "_topdir $work/rpm" "$work/sieveswipe.spec"
cp "$work"/rpm/RPMS/x86_64/*.rpm artifacts/sieveswipe.x86_64.rpm
dpkg-deb --build --root-owner-group -Zxz "$deb" artifacts/sieveswipe_amd64.deb
ARCH=x86_64 "$3" --appimage-extract-and-run "$app" artifacts/SieveSwipe-x86_64.AppImage
