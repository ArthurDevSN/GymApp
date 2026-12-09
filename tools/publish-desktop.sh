#!/usr/bin/env bash
# Gera os pacotes do GymTrack para computador (autocontidos: não exigem .NET instalado).
#   ./tools/publish-desktop.sh                 # todos: win-x64, osx-arm64, osx-x64, linux-x64
#   ./tools/publish-desktop.sh win-x64         # só um
# Saída em artifacts/desktop/. Rode no Linux, no macOS ou no WSL (o pacote do macOS precisa
# das permissões de execução, que o PowerShell do Windows não grava em .zip).
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
PROJECT="$ROOT/src/GymTrack.Desktop/GymTrack.Desktop.csproj"
PACKAGING="$ROOT/src/GymTrack.Desktop/Packaging"
OUT="$ROOT/artifacts/desktop"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$ROOT/Directory.Build.props" | head -1)"
RIDS=("$@")
[ ${#RIDS[@]} -eq 0 ] && RIDS=(win-x64 osx-arm64 osx-x64 linux-x64)

mkdir -p "$OUT"
for RID in "${RIDS[@]}"; do
  echo "==> $RID"
  WORK="$OUT/work/$RID"
  rm -rf "$WORK"
  NAME="GymTrack-Desktop-$VERSION-$RID"
  case "$RID" in
    win-*|linux-*)
      # Um único executável (bibliotecas nativas extraídas automaticamente na primeira execução).
      dotnet publish "$PROJECT" -c Release -r "$RID" --self-contained true \
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
        -o "$WORK/GymTrack" --nologo -v quiet
      ;;
    osx-*)
      dotnet publish "$PROJECT" -c Release -r "$RID" --self-contained true -o "$WORK/publish" --nologo -v quiet
      ;;
  esac

  # Símbolos de depuração (inclusive os das bibliotecas nativas do SkiaSharp, com ~100 MB) não vão para o usuário.
  find "$WORK" -name '*.pdb' -delete
  # Licenças e avisos de terceiros acompanham todos os pacotes.
  LICENSES="$WORK/licencas"
  mkdir -p "$LICENSES"
  cp "$PACKAGING/AVISOS-DE-TERCEIROS.txt" "$ROOT"/docs/licenses/*.txt "$ROOT"/docs/licenses/*.md "$LICENSES/"

  case "$RID" in
    win-*)
      cp "$PACKAGING/LEIA-ME-windows.txt" "$WORK/GymTrack/LEIA-ME.txt"
      mv "$LICENSES" "$WORK/GymTrack/licencas"
      rm -f "$OUT/$NAME.zip"
      (cd "$WORK" && zip -qr -9 "$OUT/$NAME.zip" GymTrack)
      ;;
    linux-*)
      cp "$PACKAGING/LEIA-ME-linux.txt" "$WORK/GymTrack/LEIA-ME.txt"
      cp "$PACKAGING/gymtrack.desktop" "$PACKAGING/instalar-atalho.sh" "$WORK/GymTrack/"
      cp "$ROOT/src/GymTrack.Desktop/Assets/gymtrack.png" "$WORK/GymTrack/gymtrack.png"
      mv "$LICENSES" "$WORK/GymTrack/licencas"
      chmod +x "$WORK/GymTrack/GymTrack" "$WORK/GymTrack/instalar-atalho.sh"
      tar -C "$WORK" -czf "$OUT/$NAME.tar.gz" GymTrack
      ;;
    osx-*)
      APP="$WORK/GymTrack.app"
      mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
      cp -R "$WORK/publish/." "$APP/Contents/MacOS/"
      sed "s/@VERSION@/$VERSION/g" "$PACKAGING/Info.plist" > "$APP/Contents/Info.plist"
      cp "$PACKAGING/gymtrack.icns" "$APP/Contents/Resources/gymtrack.icns"
      printf 'APPL????' > "$APP/Contents/PkgInfo"
      chmod +x "$APP/Contents/MacOS/GymTrack"
      cp "$PACKAGING/LEIA-ME-macos.txt" "$WORK/LEIA-ME.txt"
      rm -f "$OUT/$NAME.zip"
      (cd "$WORK" && zip -qry -9 "$OUT/$NAME.zip" GymTrack.app LEIA-ME.txt licencas)
      ;;
  esac
  echo "    $OUT/$(ls "$OUT" | grep "$NAME" | head -1)"
done
rm -rf "$OUT/work"
