#!/usr/bin/env bash
# Використання: ./package.sh 1.0.0
set -euo pipefail
cd "$(dirname "$0")"
VERSION="${1:-1.0.0}"
DLL=bin/Release/net35/GodMode.dll
[ -f "$DLL" ] || { echo "Спочатку запусти ./build.sh" >&2; exit 1; }

NAME="GodMode-v$VERSION"
rm -rf dist
mkdir -p "dist/$NAME/Mods"
cp "$DLL" "dist/$NAME/Mods/"
cp LICENSE "dist/$NAME/LICENSE.txt"

cat > "dist/$NAME/INSTALL.txt" <<'TXT'
Потрібен MSCLoader.

Скопіюй GodMode.dll з папки Mods у папку Mods своєї гри.
Вмикається в меню модів (Mod Settings) > God Mode > God mode (only for you).
Діє лише на твого персонажа, на інших гравців у мультиплеєрі не впливає.
TXT

python3 - "$NAME" <<'PY'
import sys, shutil
shutil.make_archive("dist/" + sys.argv[1], "zip", "dist", sys.argv[1])
PY
echo "Готово: dist/$NAME.zip"
