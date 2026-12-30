#!/bin/bash
# Gera o arquivo que vai para a release: empacotar.sh RID VERSAO
#   win-x64 win-arm64      um .exe
#   linux-x64 linux-arm64  um .tar.gz com o programa
#   osx-x64 osx-arm64      um .dmg com o .app (so num Mac)
set -euo pipefail
cd "$(dirname "$0")/.."
RID="$1"; VERSAO="$2"; NOME="PSBBN-Gerenciador"; TMP="saida/$RID"; ARQ="${RID#*-}"
rm -rf "saida/${RID:?}"; mkdir -p "$TMP"
dotnet publish app/PsbbnGerenciador.csproj -c Release -r "$RID" --self-contained -o "$TMP/bin" --nologo -v q \
  -p:Version="$VERSAO" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true

case "$RID" in
  win-*) cp "$TMP/bin/$NOME.exe" "saida/$NOME-$VERSAO-windows-$ARQ.exe" ;;
  linux-*)
    mkdir "$TMP/$NOME"; cp "$TMP/bin/$NOME" LICENSE "$TMP/$NOME/"; cp app/Assets/icone.png "$TMP/$NOME/"; chmod +x "$TMP/$NOME/$NOME"
    tar czf "saida/$NOME-$VERSAO-linux-$ARQ.tar.gz" -C "$TMP" "$NOME" ;;
  osx-*)
    APP="$TMP/dmg/PSBBN Gerenciador.app/Contents"; mkdir -p "$APP/MacOS" "$APP/Resources" "$TMP/i.iconset"
    cp "$TMP/bin/$NOME" "$APP/MacOS/"
    for t in 16 32 128 256; do
      sips -z $t $t app/Assets/icone.png --out "$TMP/i.iconset/icon_${t}x$t.png" >/dev/null
      sips -z $((t*2)) $((t*2)) app/Assets/icone.png --out "$TMP/i.iconset/icon_${t}x$t@2x.png" >/dev/null
    done
    iconutil -c icns "$TMP/i.iconset" -o "$APP/Resources/icone.icns"
    cat > "$APP/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>PSBBN Gerenciador</string>
  <key>CFBundleIdentifier</key><string>io.github.matpinsdorf.psbbn-gerenciador</string>
  <key>CFBundleExecutable</key><string>$NOME</string>
  <key>CFBundleIconFile</key><string>icone</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSAO</string>
  <key>CFBundleVersion</key><string>$VERSAO</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict></plist>
PLIST
    codesign --force --deep -s - "$TMP/dmg/PSBBN Gerenciador.app"
    ln -s /Applications "$TMP/dmg/Applications"
    hdiutil create -quiet -ov -volname "PSBBN Gerenciador" -srcfolder "$TMP/dmg" -format UDZO "saida/$NOME-$VERSAO-macos-$ARQ.dmg" ;;
esac
ls -l saida/*"$VERSAO"*
