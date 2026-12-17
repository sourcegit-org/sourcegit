#!/usr/bin/env bash

set -euo pipefail

# ICU versions to support (Debian has no virtual package, must list all)
# Format: array of version numbers
ICU_VERSIONS=( 78 77 76 74 72 71 70 69 68 67 66 65 63 )

arch=
appimage_arch=
target=
xbps_arch=
case "$RUNTIME" in
    linux-x64)
        arch=amd64
        appimage_arch=x86_64
        target=x86_64
        xbps_arch=x86_64;;
    linux-arm64)
        arch=arm64
        appimage_arch=arm_aarch64
        target=aarch64
        xbps_arch=aarch64;;
    *)
        echo "Unknown runtime $RUNTIME"
        exit 1;;
esac

APPIMAGETOOL_URL=https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage
XBPS_STATIC_URL=https://repo-default.voidlinux.org/static/xbps-static-latest.x86_64-musl.tar.xz

cd build

if [[ ! -f "appimagetool" ]]; then
    curl --fail -o appimagetool -L "$APPIMAGETOOL_URL"
    chmod +x appimagetool
fi

rm -f SourceGit/{*.dbg,*.pdb}
chmod 755 -R SourceGit

mkdir -p SourceGit.AppDir/opt SourceGit.AppDir/usr/share/{metainfo,applications}

cp -r SourceGit SourceGit.AppDir/opt/sourcegit
desktop-file-install resources/_common/applications/sourcegit.desktop --dir SourceGit.AppDir/usr/share/applications \
    --set-icon com.sourcegit_scm.SourceGit --set-key=Exec --set-value=AppRun
mv SourceGit.AppDir/usr/share/applications/{sourcegit,com.sourcegit_scm.SourceGit}.desktop
cp resources/_common/icons/sourcegit.png SourceGit.AppDir/com.sourcegit_scm.SourceGit.png
ln -rsf SourceGit.AppDir/opt/sourcegit/sourcegit SourceGit.AppDir/AppRun
ln -rsf SourceGit.AppDir/usr/share/applications/com.sourcegit_scm.SourceGit.desktop SourceGit.AppDir
cp resources/appimage/sourcegit.appdata.xml SourceGit.AppDir/usr/share/metainfo/com.sourcegit_scm.SourceGit.appdata.xml

ARCH="$appimage_arch" ./appimagetool -v \
    -u "gh-releases-zsync|sourcegit-org|sourcegit|latest|sourcegit-*.linux.$arch.AppImage.zsync" \
    SourceGit.AppDir "sourcegit-$VERSION.linux.$arch.AppImage"

mkdir -p resources/deb/opt/sourcegit resources/deb/usr/bin resources/deb/usr/share/{applications,icons}
cp -f SourceGit/* resources/deb/opt/sourcegit
ln -rsf resources/deb/opt/sourcegit/sourcegit resources/deb/usr/bin
cp -r resources/_common/applications resources/deb/usr/share
cp -r resources/_common/icons resources/deb/usr/share

# Calculate installed size in KB
installed_size=$(du -sk resources/deb | cut -f1)

# Generate ICU dependencies string for Debian
# Debian lacks libicu virtual package, must list all versions with OR operator
icu_deps="libicu"
for v in "${ICU_VERSIONS[@]}"; do
    icu_deps+=" | libicu$v"
done

# Update the control file (replace placeholder, not whole Depends line)
sed -i -e "s/^Version:.*/Version: $VERSION/" \
    -e "s/^Architecture:.*/Architecture: $arch/" \
    -e "s/^Installed-Size:.*/Installed-Size: $installed_size/" \
    -e "s/@ICU_DEPS@/$icu_deps/" \
    resources/deb/DEBIAN/control

# Build deb package with gzip compression
dpkg-deb -Zgzip --root-owner-group --build resources/deb "sourcegit_$VERSION-1_$arch.deb"

rpmbuild -bb --target="$target" resources/rpm/SPECS/build.spec --define "_topdir $(pwd)/resources/rpm" --define "_version $VERSION"
mv "resources/rpm/RPMS/$target/sourcegit-$VERSION-1.$target.rpm" ./

# Build Void Linux (.xbps) package
if command -v xbps-create >/dev/null 2>&1; then
    xbps_create=xbps-create
else
    if [[ ! -x "xbps-static/usr/bin/xbps-create.static" ]]; then
        mkdir -p xbps-static
        curl --fail -L "$XBPS_STATIC_URL" | tar -xJf - -C xbps-static ./usr/bin/xbps-create.static
        chmod +x xbps-static/usr/bin/xbps-create.static
    fi
    xbps_create="$(pwd)/xbps-static/usr/bin/xbps-create.static"
fi

rm -rf xbps_stage
mkdir -p xbps_stage/opt/sourcegit xbps_stage/usr/bin xbps_stage/usr/share/{applications,icons,licenses/sourcegit}
cp -f SourceGit/* xbps_stage/opt/sourcegit/
ln -rsf xbps_stage/opt/sourcegit/sourcegit xbps_stage/usr/bin/sourcegit
cp -r resources/_common/applications xbps_stage/usr/share/
cp -r resources/_common/icons xbps_stage/usr/share/
cp -f ../LICENSE xbps_stage/usr/share/licenses/sourcegit/LICENSE
cp -f resources/xbps/INSTALL resources/xbps/REMOVE xbps_stage/
chmod 755 xbps_stage/INSTALL xbps_stage/REMOVE xbps_stage/usr/share/applications/sourcegit.desktop

xbps_version="${VERSION//-/.}"
xbps_cmd=("$xbps_create")
if [[ $EUID -ne 0 ]] && command -v fakeroot >/dev/null 2>&1; then
    xbps_cmd=(fakeroot "$xbps_create")
fi

"${xbps_cmd[@]}" \
    -A "$xbps_arch" \
    -n "sourcegit-${xbps_version}_1" \
    -s "Open-source & Free Git GUI Client" \
    -l "MIT" \
    -H "https://sourcegit-scm.github.io/" \
    -m "longshuang@msn.cn" \
    -D "git>=2.25.1_1 glibc>=2.31_1 fontconfig>=0 libX11>=0 libICE>=0 libSM>=0 icu>=0 xdg-utils>=0" \
    --compression zstd \
    "$(pwd)/xbps_stage"

rm -rf xbps_stage
