#!/bin/bash
# Makes the file that goes into the release: package.sh RID VERSION
#   win-x64 win-arm64      one .exe
#   linux-x64 linux-arm64  one .tar.gz with the program
#   osx-x64 osx-arm64      one .dmg with the .app (only on a Mac)
set -euo pipefail
cd "$(dirname "$0")/.."
RID="$1"; VERSION="$2"; NAME="PSBBN-Manager"; TMP="out/$RID"; ARCH="${RID#*-}"
rm -rf "out/${RID:?}"; mkdir -p "$TMP"
dotnet publish app/PsbbnManager.csproj -c Release -r "$RID" --self-contained -o "$TMP/bin" --nologo -v q \
  -p:Version="$VERSION" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true

case "$RID" in
  win-*) cp "$TMP/bin/$NAME.exe" "out/$NAME-$VERSION-windows-$ARCH.exe" ;;
  linux-*)
    mkdir "$TMP/$NAME"; cp "$TMP/bin/$NAME" LICENSE app/Assets/icon.png "$TMP/$NAME/"; chmod +x "$TMP/$NAME/$NAME"
    tar czf "out/$NAME-$VERSION-linux-$ARCH.tar.gz" -C "$TMP" "$NAME" ;;
  osx-*)
    APP="$TMP/dmg/PSBBN Manager.app/Contents"; mkdir -p "$APP/MacOS" "$APP/Resources" "$TMP/i.iconset"
    cp "$TMP/bin/$NAME" "$APP/MacOS/"
    for s in 16 32 128 256; do
      sips -z $s $s app/Assets/icon.png --out "$TMP/i.iconset/icon_${s}x$s.png" >/dev/null
      sips -z $((s*2)) $((s*2)) app/Assets/icon.png --out "$TMP/i.iconset/icon_${s}x$s@2x.png" >/dev/null
    done
    iconutil -c icns "$TMP/i.iconset" -o "$APP/Resources/icon.icns"
    # macOS wants only numbers here, without "-alpha".
    cat > "$APP/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>PSBBN Manager</string>
  <key>CFBundleIdentifier</key><string>io.github.matpinsdorf.psbbn-manager</string>
  <key>CFBundleExecutable</key><string>$NAME</string>
  <key>CFBundleIconFile</key><string>icon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>${VERSION%%-*}</string>
  <key>CFBundleVersion</key><string>${VERSION%%-*}</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSLocalNetworkUsageDescription</key><string>Used to find the PS2 on your network.</string>
</dict></plist>
PLIST
    codesign --force --deep -s - "$TMP/dmg/PSBBN Manager.app"
    ln -s /Applications "$TMP/dmg/Applications"
    hdiutil create -quiet -ov -volname "PSBBN Manager" -srcfolder "$TMP/dmg" -format UDZO "out/$NAME-$VERSION-macos-$ARCH.dmg" ;;
esac
ls -l out/*"$VERSION"*
