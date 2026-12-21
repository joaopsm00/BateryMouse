#!/bin/bash
# Compila e instala o Baterias em ~/Applications. Uso: bash instalar.sh
set -euo pipefail
cd "$(dirname "$0")"

if [ "$(sw_vers -productVersion | cut -d. -f1)" -lt 13 ]; then
  echo "Precisa do macOS 13 (Ventura) ou mais novo."; exit 1
fi
if ! xcode-select -p >/dev/null 2>&1; then
  echo "Faltam as ferramentas da Apple. Vai abrir uma janela: clique em Instalar,"
  echo "espere terminar e rode este comando de novo."
  xcode-select --install || true
  exit 1
fi

APP="$HOME/Applications/Baterias.app"
BUILD="$(mktemp -d)"
trap 'rm -rf "$BUILD"' EXIT

echo "Compilando..."
swiftc -O -swift-version 5 -target "$(uname -m)-apple-macos13.0" main.swift -o "$BUILD/Baterias"

pkill -x Baterias 2>/dev/null || true
mkdir -p "$APP/Contents/MacOS"
cp "$BUILD/Baterias" "$APP/Contents/MacOS/Baterias"
cat > "$APP/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>Baterias</string>
  <key>CFBundleDisplayName</key><string>Baterias</string>
  <key>CFBundleIdentifier</key><string>local.baterias.menubar</string>
  <key>CFBundleExecutable</key><string>Baterias</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>LSUIElement</key><true/>
</dict></plist>
PLIST
codesign --force --sign - "$APP"

echo
"$APP/Contents/MacOS/Baterias" --diag | tee diagnostico.txt
open "$APP"
echo
echo "Pronto! Veja a barra de menus, no alto da tela."
echo "Se um aparelho nao apareceu, mande o arquivo diagnostico.txt."
