#!/bin/bash
# Publishes Axiom for Linux or macOS, on a computer that runs the one it is for, with the .NET runtime inside.
#
#   ./publish-unix.sh [runtime] [version]
#
# The runtime is linux-x64, linux-arm64, osx-x64 or osx-arm64, and this computer's own when it is left out. What is made is written to
# publish-<runtime>: for Linux a .tar.gz, which runs from wherever it is unpacked, and a .deb, which puts Axiom in the applications' menu
# of Debian, Ubuntu and what is made from them; for macOS a .zip holding Axiom.app.
#
# Axiom.app is signed on this computer alone: Apple silicon starts no program without a signature, and a signature Apple has seen and
# approved needs a paid Apple developer's account. macOS asks before it opens an application it does not know for the first time.
set -euo pipefail

root="$(cd "$(dirname "$0")" && pwd)"
system="$(uname -s)"
processor="$(uname -m)"
case "$processor" in
  x86_64) own_processor=x64 ;;
  arm64 | aarch64) own_processor=arm64 ;;
  *) echo "Axiom is not made for the processor $processor." >&2; exit 1 ;;
esac
case "$system" in
  Linux) own_runtime="linux-$own_processor" ;;
  Darwin) own_runtime="osx-$own_processor" ;;
  *) echo "This makes Axiom for Linux and macOS. On Windows, use publish-exe.ps1." >&2; exit 1 ;;
esac

runtime="${1:-$own_runtime}"
version="${2:-1.0.0}"
if [[ "${runtime%-*}" != "${own_runtime%-*}" ]]; then
  echo "$runtime has to be made on the system it is for, and this is $system." >&2
  exit 1
fi

output="$root/publish-$runtime"
built="$output/built"
rm -rf "$output"
mkdir -p "$built"

export AVALONIA_TELEMETRY_OPTOUT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet publish "$root/FixFinder.App/FixFinder.App.csproj" -c Release -r "$runtime" -o "$built" --nologo -v quiet -clp:ErrorsOnly --self-contained:true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded -p:SatelliteResourceLanguages=en -p:Version="$version"

logo="$root/FixFinder.App/Assets/logo.png"

package_for_linux() {
  local menu_entry="[Desktop Entry]
Type=Application
Name=Axiom
Comment=Finds what is wrong with a program, explains it and fixes it
Exec=axiom-window
Icon=axiom
Terminal=false
Categories=Development;
StartupWMClass=Axiom"

  local unpacked="$output/Axiom"
  mkdir -p "$unpacked"
  cp "$built/AxiomApp" "$unpacked/Axiom"
  cp "$logo" "$unpacked/axiom.png"
  chmod 755 "$unpacked/Axiom"
  tar -czf "$output/Axiom-$runtime.tar.gz" -C "$output" Axiom

  if command -v dpkg-deb > /dev/null; then
    local package="$output/package"
    local architecture=amd64
    [[ "$runtime" == *arm64 ]] && architecture=arm64
    mkdir -p "$package/DEBIAN" "$package/opt/axiom" "$package/usr/bin" "$package/usr/share/applications" "$package/usr/share/pixmaps"
    cp "$unpacked/Axiom" "$package/opt/axiom/Axiom"
    ln -s /opt/axiom/Axiom "$package/usr/bin/axiom-window"
    cp "$logo" "$package/usr/share/pixmaps/axiom.png"
    printf '%s\n' "$menu_entry" > "$package/usr/share/applications/axiom.desktop"
    cat > "$package/DEBIAN/control" <<CONTROL
Package: axiom-window
Version: $version
Architecture: $architecture
Maintainer: Ethan Brown <ethanraybrown0707-ui@users.noreply.github.com>
Section: devel
Priority: optional
Depends: libc6, libgcc-s1, libstdc++6, libfontconfig1, libx11-6, libice6, libsm6, zlib1g
Homepage: https://github.com/ethanraybrown0707-ui/FixFinder
Description: Finds what is wrong with a program, explains it and fixes it
CONTROL
    chmod -R u=rwX,go=rX "$package"
    dpkg-deb --root-owner-group --build "$package" "$output/Axiom-$runtime.deb" > /dev/null
    rm -rf "$package"
  fi
}

package_for_macos() {
  local application="$output/Axiom.app"
  local icons="$output/Axiom.iconset"
  mkdir -p "$application/Contents/MacOS" "$application/Contents/Resources" "$icons"
  cp "$built/AxiomApp" "$application/Contents/MacOS/Axiom"
  chmod 755 "$application/Contents/MacOS/Axiom"

  for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$logo" --out "$icons/icon_${size}x${size}.png" > /dev/null
    sips -z "$((size * 2))" "$((size * 2))" "$logo" --out "$icons/icon_${size}x${size}@2x.png" > /dev/null
  done
  iconutil -c icns "$icons" -o "$application/Contents/Resources/Axiom.icns"
  rm -rf "$icons"

  # The oldest macOS it can start on is the one .NET's own host in it was built for.
  local oldest
  oldest="$(vtool -show-build "$application/Contents/MacOS/Axiom" | awk '$1 == "minos" || $1 == "version" { print $2; exit }')"

  cat > "$application/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Axiom</string>
  <key>CFBundleDisplayName</key><string>Axiom</string>
  <key>CFBundleIdentifier</key><string>io.github.ethanraybrown0707-ui.axiom</string>
  <key>CFBundleExecutable</key><string>Axiom</string>
  <key>CFBundleIconFile</key><string>Axiom</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>$oldest</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.developer-tools</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
  plutil -lint "$application/Contents/Info.plist" > /dev/null

  codesign --force --sign - "$application"
  codesign --verify --strict "$application"
  ditto -c -k --keepParent "$application" "$output/Axiom-$runtime.zip"
}

case "$system" in
  Linux) package_for_linux ;;
  Darwin) package_for_macos ;;
esac
rm -rf "$built"

echo "Made in $output:"
for made in "$output"/Axiom-*; do echo "  $(basename "$made")  $(du -m "$made" | cut -f1) MB"; done
