#!/usr/bin/env bash
# Prints the measured NpcTick duration from the server log. NpcTick logs a
# "NpcTick Start" / "NpcTick Ende: N NPCs" pair roughly every 30 s (see spacetimedb/Tick/NpcTick.cs);
# the host timestamps each log line with real wall-clock time, so the gap between
# the two lines is the tick's actual runtime (Stopwatch is unusable inside WASM).
#
# Usage: scripts/tick_dauer.sh [local|maincloud|http://host:port] [db]
set -euo pipefail
TARGET="${1:-local}"
DB="${2:-xianxia}"
case "$TARGET" in
  local) SERVER_ARGS=(--server local) ;;
  maincloud) SERVER_ARGS=() ;;
  *) SERVER_ARGS=(--server "$TARGET") ;;
esac
spacetime logs "${SERVER_ARGS[@]}" "$DB" 2>/dev/null \
  | grep -E "NpcTick (Start|Ende)" \
  | awk '{
      ts=$1; sub(/Z$/, "", ts); split(ts, a, "T"); split(a[2], t, ":");
      sec = t[1]*3600 + t[2]*60 + t[3];
      if ($0 ~ /NpcTick Start/) { start = sec; have = 1; next }
      if (have) { msg = $0; sub(/.*NpcTick Ende: /, "", msg);
                  printf "%s  %7.2f ms  %s\n", $1, (sec - start) * 1000, msg; have = 0 }
    }'
