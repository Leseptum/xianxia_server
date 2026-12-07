#!/usr/bin/env bash
# Weltsicherung auf den Netzwerkshare - Details: scripts/weltsicherung.py (Docstring).
#
#   scripts/weltsicherung.sh passwort            # einmalig: NT-Hash des Share-Passworts speichern
#   scripts/weltsicherung.sh sichern             # ZIP -> \\192.168.178.118\share\xianxia-backups, 7 neueste behalten
#   scripts/weltsicherung.sh liste | pruefen [NAME] | wiederherstellen [NAME] [--ziel DIR] [--ersetzen]
#
# Legt beim ersten Aufruf eine venv mit smbprotocol an (kein smbclient/sudo noetig).
set -euo pipefail

VENV="${WELTSICHERUNG_VENV:-$HOME/.local/share/xianxia_weltsicherung/venv}"
SKRIPT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/weltsicherung.py"

if [[ ! -x "$VENV/bin/python" ]] || ! "$VENV/bin/python" -c "import smbclient" 2>/dev/null; then
  echo "Lege venv an: $VENV" >&2
  python3 -m venv "$VENV"
  "$VENV/bin/pip" install --quiet --disable-pip-version-check smbprotocol
fi

exec "$VENV/bin/python" "$SKRIPT" "$@"
