#!/usr/bin/env bash
# Startet Vite im aktuellen Verzeichnis (client/ oder web_client/) für die systemd-Dienste
# xianxia-client/xianxia-editor.  Aufruf: vite_dienst.sh <dev|preview> <port>
#   dev:     Entwicklungsserver mit Hot Reload (wie früher npm run dev im screen)
#   preview: npm run build, dann den gebauten Stand aus dist/ ausliefern
# Beide binden an alle Schnittstellen (LAN, Tunnel) und brechen ab, statt auf einen anderen
# Port auszuweichen, wenn der Port belegt ist.
set -euo pipefail
modus=${1:-dev}
port=${2:?Port fehlt}
# npm-Workspace (package.json im Repo-Root): Vite liegt im node_modules der Wurzel, nicht im Client.
vite=../node_modules/.bin/vite
[ -x "$vite" ] || vite=./node_modules/.bin/vite
if [ ! -x "$vite" ]; then
  echo "$(pwd): node_modules fehlt - einmal 'npm install' im Repo-Root ausführen." >&2
  exit 1
fi
case "$modus" in
  dev)
    exec "$vite" --host 0.0.0.0 --port "$port" --strictPort --clearScreen false
    ;;
  preview)
    echo "Baue $(basename "$(pwd)") für preview..."
    npm run build
    exec "$vite" preview --host 0.0.0.0 --port "$port" --strictPort
    ;;
  *)
    echo "Unbekannter Modus '$modus' (dev oder preview)." >&2
    exit 1
    ;;
esac
