#!/usr/bin/env bash
# Xianxia als systemd-User-Dienste (ohne root): SpacetimeDB-Server, Spielclient, Karteneditor.
# Doku: scripts/systemd/README.md
#
#   scripts/service.sh install            Units aus scripts/systemd/ nach ~/.config/systemd/user,
#                                         Konfiguration ~/.config/xianxia/dienst.env (falls neu), aktivieren
#   scripts/service.sh uninstall          stoppen, deaktivieren, Units entfernen (Konfig bleibt)
#   scripts/service.sh start|stop|restart [spacetime|client|editor]   ohne Namen: alle (xianxia.target)
#   scripts/service.sh status [name]
#   scripts/service.sh logs [name] [journalctl-Optionen]   z. B. logs spacetime -f, logs --since "1 hour ago"
#   scripts/service.sh enable|disable <name>   einzelnen Dienst beim Start von xianxia.target an/aus
#   scripts/service.sh linger             Dienste ohne Anmeldung/ab Systemstart laufen lassen
set -euo pipefail

REPO=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
VORLAGEN="$REPO/scripts/systemd"
UNIT_DIR="$HOME/.config/systemd/user"
KONFIG="$HOME/.config/xianxia/dienst.env"
DIENSTE=(xianxia-spacetime xianxia-client xianxia-editor)

sc() { systemctl --user "$@"; }

# Kurzname -> Unit (spacetime -> xianxia-spacetime.service), ohne Namen das Target.
unit() {
  case "${1:-}" in
    "") echo xianxia.target ;;
    spacetime|client|editor) echo "xianxia-$1.service" ;;
    xianxia-*) echo "$1" ;;
    *) echo "Unbekannter Dienst '$1' (spacetime, client, editor)." >&2; exit 1 ;;
  esac
}

port_belegt() { ss -ltnH "sport = :$1" 2>/dev/null | grep -q .; }

konfig_schreiben() {
  local node_bin
  node_bin=$(dirname "$(command -v node)")
  mkdir -p "$(dirname "$KONFIG")"
  cat > "$KONFIG" <<EOF
# Konfiguration der Xianxia-Dienste (scripts/service.sh, scripts/systemd/README.md).
# Nach Änderungen: scripts/service.sh restart

# systemd kennt die nvm-Shell nicht - Node (für Vite/npm) über diesen PATH.
PATH=$node_bin:/usr/local/bin:/usr/bin:/bin

# SpacetimeDB lauscht hier; die Clients erwarten Port 3000 (ws://<host>:3000).
SPACETIME_LISTEN=0.0.0.0:3000

# dev = Vite-Entwicklungsserver mit Hot Reload, preview = beim Start bauen und dist/ ausliefern.
CLIENT_MODUS=dev
CLIENT_PORT=5173
EDITOR_MODUS=dev
EDITOR_PORT=5174

# Keine Farbcodes im Journal.
NO_COLOR=1
FORCE_COLOR=0
EOF
  echo "Konfiguration angelegt: $KONFIG"
}

installieren() {
  local spacetime
  spacetime=$(command -v spacetime) || { echo "spacetime-CLI nicht im PATH." >&2; exit 1; }
  command -v node >/dev/null || { echo "node nicht im PATH (nvm geladen?)." >&2; exit 1; }
  for verz in client web_client; do
    [ -x "$REPO/$verz/node_modules/.bin/vite" ] || echo "Warnung: $verz/node_modules fehlt - 'cd $verz && npm install'." >&2
  done

  [ -f "$KONFIG" ] && echo "Konfiguration bleibt: $KONFIG" || konfig_schreiben

  mkdir -p "$UNIT_DIR"
  for d in "${DIENSTE[@]}"; do
    sed -e "s|@REPO@|$REPO|g" -e "s|@SPACETIME@|$spacetime|g" "$VORLAGEN/$d.service.in" > "$UNIT_DIR/$d.service"
  done
  sed -e "s|@REPO@|$REPO|g" "$VORLAGEN/xianxia.target" > "$UNIT_DIR/xianxia.target"
  sc daemon-reload
  sc enable xianxia.target "${DIENSTE[@]/%/.service}"
  echo "Installiert und aktiviert. Starten: scripts/service.sh start"

  for p in 3000 5173 5174; do
    port_belegt "$p" && echo "Hinweis: Port $p ist schon belegt (läuft noch etwas im screen?)." >&2
  done
  if [ "$(loginctl show-user "$USER" -p Linger --value 2>/dev/null)" != yes ]; then
    echo "Hinweis: Linger ist aus - die Dienste laufen nur, solange du angemeldet bist. Siehe: scripts/service.sh linger"
  fi
}

deinstallieren() {
  sc stop xianxia.target "${DIENSTE[@]/%/.service}" 2>/dev/null || true
  sc disable xianxia.target "${DIENSTE[@]/%/.service}" 2>/dev/null || true
  for d in "${DIENSTE[@]}"; do rm -f "$UNIT_DIR/$d.service"; done
  rm -f "$UNIT_DIR/xianxia.target"
  sc daemon-reload
  echo "Units entfernt. Konfiguration ($KONFIG) und Daten bleiben."
}

logs() {
  local units=()
  if [ $# -gt 0 ] && [[ "$1" != -* ]]; then
    units=(-u "$(unit "$1")"); shift
  else
    for d in "${DIENSTE[@]}"; do units+=(-u "$d.service"); done
  fi
  journalctl --user "${units[@]}" --no-hostname -o short-iso "$@"
}

linger() {
  if [ "$(loginctl show-user "$USER" -p Linger --value 2>/dev/null)" = yes ]; then
    echo "Linger ist schon an - die Dienste starten mit dem System."
    return
  fi
  if loginctl enable-linger "$USER" 2>/dev/null; then
    echo "Linger an - die Dienste starten jetzt mit dem System, auch ohne Anmeldung."
  else
    echo "Konnte Linger nicht selbst einschalten (braucht root). Einmalig ausführen:"
    echo "  sudo loginctl enable-linger $USER"
  fi
}

befehl=${1:-}
shift || true
case "$befehl" in
  install) installieren ;;
  uninstall) deinstallieren ;;
  start|stop|restart) sc "$befehl" "$(unit "${1:-}")" ;;
  status)
    if [ $# -gt 0 ]; then sc status --no-pager "$(unit "$1")"
    else sc status --no-pager xianxia.target "${DIENSTE[@]/%/.service}" || true; fi
    ;;
  enable|disable) sc "$befehl" "$(unit "${1:?Dienstname fehlt}")" ;;
  logs) logs "$@" ;;
  linger) linger ;;
  *) sed -n '2,14p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 1 ;;
esac
