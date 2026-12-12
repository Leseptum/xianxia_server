#!/usr/bin/env python3
"""Zerlegt die gemessenen NpcTicks in Phasen (nur lesen, nichts am Server).

Der NpcTick (spacetimedb/Tick/NpcTick.cs, Messung in kern/Simulation/SimSpeicher.cs) vermisst etwa alle 30 s echter Zeit zwei aufeinanderfolgende
Ticks: einen mit Nachwachsen (und jeden zweiten mit Erholung) und einen normalen. Dazwischen
schreibt er "NpcTick Messpunkt <phase> ..."-Zeilen; der Host stempelt jede Logzeile mit echter
Uhrzeit, die Abstände sind die Laufzeiten der Phasen (Stopwatch ist in WASM unbrauchbar).

Aufruf:
  scripts/tick_phasen.py                      # lokaler Server (spacetime logs -s local xianxia)
  scripts/tick_phasen.py http://127.0.0.1:3010
  scripts/tick_phasen.py --letzte 10          # nur die letzten 10 Messticks je Art
  scripts/tick_phasen.py --seit 2026-12-07T21:20   # nur Messticks ab dann (UTC), z. B. nach einem Publish
  spacetime logs -s local xianxia -n 5000 | scripts/tick_phasen.py -

Phasen (je Karte, Kn = MapId):
  nachwachsen/erholung  fällige Kräuter/Holz bzw. Erde -> Gras (ganze Tabelle wird durchsucht)
  laden_npc/zustand     Npc- und NpcZustand-Zeilen der Karte lesen
  laden_aufbau          Kartenzustand, Raster, Gruppen aufbauen
  handeln               Entscheidung + Bewegung aller NPCs (NpcHandeln)
  verhalten_zaehlen     Statistik für die "Verhalten Karte"-Zeile
  oeko_tod/gruppen/fortpflanzung  Ökologie-Takte
  speichern             geänderte Npc/NpcZustand-Zeilen zurückschreiben
  terrain               Terrain-Cache patchen
  einblick_verlauf      Editor-Einblick, einmal pro Spielminute OekoVerlauf
  (rest)                von der letzten Phase bis "NpcTick Ende"

Nicht messbar: das Commit nach dem Reducer (Commitlog schreiben, Zeilen an die Clients
verschicken) - auch das hält Spieler-Reducer auf. "Lücke" zeigt den Abstand vom Ende eines
Messticks bis zum Start des nächsten; ist der Server im Rückstand, steckt dort das Commit drin.
"""
import re
import subprocess
import sys
from collections import defaultdict
from datetime import datetime

ZEILE = re.compile(r"^(\d{4}-\d\d-\d\dT[\d:.]+)Z?\s.*?NpcTick (Start|Ende: (.*)|Messpunkt (.*))$")
DETAIL = re.compile(r"\s*\(([^)]*)\)\s*$")


def zeilen_lesen(quelle):
    if quelle == "-":
        yield from sys.stdin
        return
    server = ["--server", "local"] if quelle == "local" else ["--server", quelle]
    aus = subprocess.run(["spacetime", "logs", *server, "xianxia", "-n", "100000"],
                         capture_output=True, text=True, check=False).stdout
    yield from aus.splitlines()


def ticks_lesen(zeilen):
    """Liefert je Messtick (art, gesamt_ms, [(phase, ms, detail)], start_ts, ende_ts)."""
    ticks, aktuell = [], None
    for z in zeilen:
        m = ZEILE.match(z.strip())
        if not m:
            continue
        ts = datetime.fromisoformat(m.group(1)).timestamp()
        if m.group(2) == "Start":
            aktuell = {"start": ts, "letzte": ts, "phasen": []}
        elif aktuell is None:
            continue
        elif m.group(4) is not None:
            text = m.group(4)
            d = DETAIL.search(text)
            detail = d.group(1) if d else ""
            name = DETAIL.sub("", text)
            aktuell["phasen"].append((name, (ts - aktuell["letzte"]) * 1000, detail))
            aktuell["letzte"] = ts
        else:
            ende = m.group(3)
            if ts > aktuell["letzte"] and aktuell["phasen"]:
                aktuell["phasen"].append(("(rest)", (ts - aktuell["letzte"]) * 1000, ""))
            art = "mit Nachwachsen+Erholung" if "Erholung" in ende else "mit Nachwachsen" if "Nachwachsen" in ende else "normal"
            if not aktuell["phasen"]:  # Tick eines älteren Moduls ohne Messpunkte
                aktuell = None
                continue
            ticks.append((art, (ts - aktuell["start"]) * 1000, aktuell["phasen"], aktuell["start"], ts, ende))
            aktuell = None
    return ticks


def main():
    args = sys.argv[1:]
    letzte = None
    if "--letzte" in args:
        i = args.index("--letzte")
        letzte = int(args[i + 1])
        del args[i:i + 2]
    seit = None
    if "--seit" in args:
        i = args.index("--seit")
        seit = datetime.fromisoformat(args[i + 1] + "+00:00").timestamp()
        del args[i:i + 2]
    quelle = args[0] if args else "local"
    ticks = [t for t in ticks_lesen(zeilen_lesen(quelle)) if seit is None or t[3] >= seit]
    if not ticks:
        print("Keine Messticks mit Messpunkten gefunden (Modul zu alt oder noch kein Messtick gelaufen).")
        return

    # Lücke: Ende eines Messticks bis Start des direkt folgenden (Rest 0 -> Rest 1).
    luecken = [b[3] - a[4] for a, b in zip(ticks, ticks[1:]) if 0 <= b[3] - a[4] < 5]

    nach_art = defaultdict(list)
    for t in ticks:
        nach_art[t[0]].append(t)
    for art in ("normal", "mit Nachwachsen", "mit Nachwachsen+Erholung"):
        reihe = nach_art.get(art)
        if not reihe:
            continue
        if letzte:
            reihe = reihe[-letzte:]
        summe = defaultdict(float)
        reihenfolge = []
        for _, _, phasen, *_ in reihe:
            for name, ms, _ in phasen:
                if name not in summe:
                    reihenfolge.append(name)
                summe[name] += ms
        gesamt = sum(t[1] for t in reihe) / len(reihe)
        print(f"\n=== {art}: {len(reihe)} Ticks, ø {gesamt:.0f} ms (letzter: {reihe[-1][5]}) ===")
        print(f"{'Phase':28} {'ø ms':>8} {'Anteil':>7}  zuletzt")
        letzte_details = {name: detail for name, _, detail in reihe[-1][2]}
        for name in reihenfolge:
            ms = summe[name] / len(reihe)
            print(f"{name:28} {ms:8.1f} {100 * ms / gesamt if gesamt else 0:6.1f} %  {letzte_details.get(name, '')}")
    if luecken:
        print(f"\nLücke Ende -> nächster Start: ø {1000 * sum(luecken) / len(luecken):.0f} ms über {len(luecken)} Paare "
              f"(nur aussagekräftig, wenn der Server im Rückstand ist)")


if __name__ == "__main__":
    main()
