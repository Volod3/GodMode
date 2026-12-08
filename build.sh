#!/usr/bin/env bash
# Використання: GAME_DIR="/шлях/до/My Summer Car" ./build.sh
set -euo pipefail
cd "$(dirname "$0")"

GAME_DIR="${GAME_DIR:-$HOME/.steam/steam/steamapps/common/My Summer Car}"

dotnet build -c Release -p:GameDir="$GAME_DIR"
echo
echo "Готово: bin/Release/net35/GodMode.dll"
