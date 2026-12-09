#!/bin/sh
# Cria o atalho do GymTrack no menu de aplicativos do usuário (não precisa de sudo).
# Rode de dentro da pasta extraída: ./instalar-atalho.sh
set -e
DIR="$(cd "$(dirname "$0")" && pwd)"
chmod +x "$DIR/GymTrack"
TARGET="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
mkdir -p "$TARGET"
sed "s|@DIR@|$DIR|g" "$DIR/gymtrack.desktop" > "$TARGET/gymtrack.desktop"
chmod +x "$TARGET/gymtrack.desktop"
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$TARGET" >/dev/null 2>&1 || true
echo "Atalho criado em $TARGET/gymtrack.desktop"
echo "Se mover esta pasta, rode o script de novo."
