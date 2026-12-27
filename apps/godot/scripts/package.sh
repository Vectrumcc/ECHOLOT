#!/bin/bash
# Makes the packages for Linux out of apps/godot/build/echolot-linux (scripts/build.sh first):  apps/godot/scripts/package.sh [version]
# Result: apps/godot/build/echolot_<version>_amd64.deb and apps/godot/build/ECHOLOT-<version>-x86_64.AppImage.
# Needs dpkg-deb, mksquashfs, magick, curl and the .NET SDK (for its licence).
set -euo pipefail
cd "$(dirname "$0")/.."
version=${1:-0.9.0+$(date +%Y%m%d)}; game=$PWD/build/echolot-linux; here=$PWD/scripts/linux
[ -s "$game/echolot.pck" ] || { echo "run scripts/build.sh first"; exit 1; }
if grep -rlaF "$HOME/" "$game"; then echo "these files contain the path of this computer"; exit 1; fi
work=$(mktemp -d "$PWD/build/package.XXXXXX"); trap 'rm -rf "$work"' EXIT

# One tree for both. Hard links: the game is not copied.
root=$work/deb; mkdir -p "$root/DEBIAN" "$root"/usr/{bin,lib,share/{applications,doc/echolot,icons/hicolor/{scalable,256x256}/apps}}
cp -al "$game" "$root/usr/lib/echolot"; rm -f "$root/usr/lib/echolot/"{measure.sh,README.txt}; rm -rf "$root/usr/lib/echolot/results"
ln -s ../lib/echolot/echolot.x86_64 "$root/usr/bin/echolot"
cp "$here/echolot.desktop" "$root/usr/share/applications/"
cp "$here/echolot.svg" "$root/usr/share/icons/hicolor/scalable/apps/"
magick -background none "$here/echolot.svg" -resize 256x256 "$root/usr/share/icons/hicolor/256x256/apps/echolot.png"
doc=$root/usr/share/doc/echolot; cp ../../CREDITS.md "$doc/"
godot --headless --path "$here" --script "$here/licences.gd" -- "$doc/LICENCES-godot.txt" > "$work/godot.log" 2>&1; [ -s "$doc/LICENCES-godot.txt" ]
dotnet=$(dirname "$(realpath "$(command -v dotnet)")")
cat "$dotnet/LICENSE.txt" "$dotnet/ThirdPartyNotices.txt" > "$doc/LICENCES-dotnet.txt"
cat "${NUGET_PACKAGES:-$HOME/.nuget/packages}"/nvorbis/*/LICENSE > "$doc/LICENCE-nvorbis.txt"
cat > "$doc/copyright" <<T
ECHOLOT, https://github.com/johannSo/ECHOLOT
Pictures, maps, sounds and fonts: CREDITS.md. Godot Engine and its parts: LICENCES-godot.txt.
.NET: LICENCES-dotnet.txt. NVorbis: LICENCE-nvorbis.txt.
T
chmod -R u=rwX,go=rX "$root"

deb() {
  # libssl and the certificates are for the relay; most other libraries are opened by the engine at the start.
  cat > "$root/DEBIAN/control" <<T
Package: echolot
Version: $version
Architecture: amd64
Section: games
Priority: optional
Maintainer: johannSo <johannSo@users.noreply.github.com>
Homepage: https://github.com/johannSo/ECHOLOT
Installed-Size: $(du -sk "$root/usr" | cut -f1)
Depends: libc6 (>= 2.34), libstdc++6, libgcc-s1, libssl3t64 | libssl3, ca-certificates, libfontconfig1, libvulkan1, libx11-6, libxcursor1, libxext6, libxi6, libxinerama1, libxrandr2, libxrender1, libxkbcommon0, libwayland-client0, libwayland-cursor0, libwayland-egl1, libasound2t64 | libasound2, libpulse0, libudev1, libdbus-1-3
Recommends: mesa-vulkan-drivers | vulkan-icd, libdecor-0-0
Description: space game through the solar system
 Fly and walk through the solar system and follow a signal, alone or with up
 to three friends over the internet. Needs a graphics card with Vulkan.
T
  dpkg-deb --root-owner-group -Zzstd -z9 --build "$root" "$work/echolot.deb" > /dev/null
}

appimage() {
  local app=$work/app start=$work/runtime
  mkdir "$app"; cp -al "$root/usr" "$app/usr"
  ln -s usr/lib/echolot/echolot.x86_64 "$app/AppRun"
  cp "$here/echolot.desktop" "$here/echolot.svg" "$app/"; cp "$root/usr/share/icons/hicolor/256x256/apps/echolot.png" "$app/.DirIcon"
  # The small program at the front that opens the image. It needs no libfuse2.
  curl -sSfL -o "$start" https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
  echo "2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d  $start" | sha256sum -c --quiet
  mksquashfs "$app" "$work/image" -root-owned -noappend -comp zstd -b 256K -quiet -no-progress
  cat "$start" "$work/image" > "$work/echolot.AppImage"; chmod 755 "$work/echolot.AppImage"
}

deb & one=$!; appimage & two=$!
wait $one; wait $two
mv "$work/echolot.deb" "build/echolot_${version}_amd64.deb"; mv "$work/echolot.AppImage" "build/ECHOLOT-$version-x86_64.AppImage"
ls -lh "build/echolot_${version}_amd64.deb" "build/ECHOLOT-$version-x86_64.AppImage"
