#!/usr/bin/env python3
"""Zerlegt die handeln-Phase des NpcTick nach Zweigen (nur lesen, nichts am Server).

In den ersten Messticks nach einem Publish (Messung.ZWEIG_MESSTICKS in kern/Simulation/SimSpeicher.cs) schreibt
NpcHandeln nach jedem NPC eine Zeile "NpcZweig <aktion> <art> <sammelt> <zug>". Der Host stempelt
jede Logzeile mit echter Uhrzeit; der Abstand zur vorigen Zeile ist die Laufzeit dieses NPCs plus
die Kosten der Logzeile selbst. Diese werden vorher mit 100 "NpcZweig eichung"-Zeilen ohne Arbeit
dazwischen gemessen und abgezogen (Median).

Stichprobe: jeder 8. NPC schreibt außerdem "NpcSchritt <name>" an festen Stellen in NpcHandeln;
der Abstand zur vorigen Zeile ist die Laufzeit des Abschnitts davor ("<zweig> ausführen" = vom
letzten Schritt bis zum Ende, also der gewählte Zweig selbst). Weil die Kosten einer Logzeile stark
schwanken, wird je NPC sein billigster Abschnitt als Grundlinie abgezogen: die Tabelle zeigt die
Mehrkosten je Abschnitt, hochgerechnet auf alle NPCs. Die Rangfolge ist belastbar, die Absolutwerte
nicht: in der Stichprobe kostet jede Logzeile mehr als die Eichung zeigt, die Summe der Abschnitte
liegt deshalb deutlich über dem handeln-Wert der Zweig-Tabelle (die ist der Maßstab).

Aufruf:
  scripts/handeln_zweige.py                     # lokaler Server
  scripts/handeln_zweige.py http://127.0.0.1:3010
  scripts/handeln_zweige.py --seit 2026-12-12T11:00   # nur Messungen ab dann (UTC)
  scripts/handeln_zweige.py --zuege             # Menschen zusätzlich nach Charakterzug
  spacetime logs -s local xianxia -n 100000 | scripts/handeln_zweige.py -
"""
import re
import statistics
import subprocess
import sys
from collections import defaultdict
from datetime import datetime

ZEILE = re.compile(r"^(\d{4}-\d\d-\d\dT[\d:.]+)Z?\s.*?Npc(Zweig|Schritt) (\S+)(?: (\S+) (\S+) (\S+)|.*)$")
ARTEN = {"0": "Hase", "1": "Wolf", "2": "Mensch"}
STICHPROBE = 8  # Messung.ZWEIG_STICHPROBE in kern/Simulation/SimSpeicher.cs: jeder 8. NPC schreibt zusätzlich NpcSchritt-Zeilen
ZUEGE = ["-", "Unschuldiger", "Jedermann", "Held", "Fuersorger", "Entdecker", "Rebell",
         "Liebender", "Schoepfer", "Narr", "Weiser", "Magier", "Herrscher"]


def zeilen_lesen(quelle):
    if quelle == "-":
        yield from sys.stdin
        return
    server = ["--server", "local"] if quelle == "local" else ["--server", quelle]
    aus = subprocess.run(["spacetime", "logs", *server, "xianxia", "-n", "200000"],
                         capture_output=True, text=True, check=False).stdout
    yield from aus.splitlines()


def main():
    args = sys.argv[1:]
    quelle, seit, zuege = "local", None, False
    i = 0
    while i < len(args):
        if args[i] == "--seit":
            seit = datetime.fromisoformat(args[i + 1]).timestamp()
            i += 2
            continue
        if args[i] == "--zuege":
            zuege = True
        else:
            quelle = args[i]
        i += 1

    eichung, messungen = [], []   # messungen: je Tick [(schluessel, zug, sekunden)]
    schritte = defaultdict(list)  # Abschnitt -> Laufzeiten (Stichprobe)
    vorher, modus = None, None
    zweig_vorher, zeilen_dazwischen, offen = None, 0, []
    for z in zeilen_lesen(quelle):
        m = ZEILE.match(z.strip())
        if not m:
            continue
        ts = datetime.fromisoformat(m.group(1)).timestamp()
        if seit is not None and ts < seit:
            continue
        typ, was = m.group(2), m.group(3)
        if typ == "Schritt":
            if modus == "npc" and vorher is not None:
                offen.append((was, ts - vorher))
                zeilen_dazwischen += 1
                vorher = ts
            continue
        if was == "eichung":
            if modus == "eichung" and vorher is not None:
                eichung.append(ts - vorher)
            modus, vorher = "eichung", ts
        elif was == "Start":
            modus, vorher, zweig_vorher, zeilen_dazwischen, offen = "npc", ts, ts, 0, []
            messungen.append([])
        elif modus == "npc" and vorher is not None:
            art, sammelt, zug = ARTEN.get(m.group(4), m.group(4)), m.group(5) == "1", int(m.group(6))
            # Laufzeit des NPCs: seit der vorigen NpcZweig-Zeile, ohne die Schritt-Logzeilen dazwischen.
            messungen[-1].append(((was, art, sammelt), zug, ts - zweig_vorher, zeilen_dazwischen))
            if offen:
                # Die Kosten einer Logzeile schwanken stark (gemessen 12-60 µs, je nach Lage im Tick).
                # Grundlinie je NPC = sein billigster Abschnitt (mindestens eine Logzeile, kaum Arbeit);
                # sie wird von jedem seiner Abschnitte abgezogen -> Mehrkosten des Abschnitts.
                offen.append((f"{was} ausführen", ts - vorher))
                basis = min(d for _, d in offen)
                for name, d in offen:
                    schritte[name].append(d - basis)
            vorher, zweig_vorher, zeilen_dazwischen, offen = ts, ts, 0, []

    if not messungen:
        print("Keine NpcZweig-Zeilen gefunden (nur in den ersten Messticks nach einem Publish).")
        return
    log_s = statistics.median(eichung) if eichung else 0.0
    # Die Eichzeilen unterschätzen die Kosten einer Logzeile mitten in der Arbeit. Genauer: Stichproben-
    # NPCs (mit n Schritt-Zeilen) gegen die übrigen - Differenz der Mittel / n = Kosten einer Zeile.
    mit = [(d, x) for t in messungen for _, _, d, x in t if x > 0]
    ohne = [d for t in messungen for _, _, d, x in t if x == 0]
    if len(mit) > 50 and len(ohne) > 50:
        n_mittel = statistics.mean(x for _, x in mit)
        geschaetzt = (statistics.mean(d for d, _ in mit) - statistics.mean(ohne)) / n_mittel
        print(f"Logzeile: Eichung {log_s * 1e6:.1f} µs, aus Stichprobe {geschaetzt * 1e6:.1f} µs (verwendet)")
        log_s = max(log_s, geschaetzt)
    ticks = len(messungen)
    npcs = sum(len(t) for t in messungen) / ticks
    roh = sum(d for t in messungen for _, _, d, _ in t) / ticks
    extra = sum(x for t in messungen for _, _, _, x in t) / ticks
    netto = roh - (npcs + extra) * log_s
    print(f"{ticks} Messticks, ø {npcs:.0f} NPCs, Logzeile {log_s * 1e6:.1f} µs (Median aus "
          f"{len(eichung)}), handeln ø {netto * 1e3:.0f} ms netto ({roh * 1e3:.0f} ms mit Logzeilen)\n")

    def tabelle(titel, gruppen):
        zeilen = []
        for schl, ds in gruppen.items():
            n = len(ds) / ticks
            us = max(0.0, statistics.mean(ds) - log_s) * 1e6
            med = max(0.0, statistics.median(ds) - log_s) * 1e6
            zeilen.append((n * us / 1e3, schl, n, us, med))
        zeilen.sort(reverse=True)
        print(f"{titel:34} {'NPCs':>6} {'ø µs':>7} {'Median':>7} {'ms/Tick':>8} {'Anteil':>7}")
        for ms, schl, n, us, med in zeilen:
            print(f"{schl:34} {n:6.0f} {us:7.0f} {med:7.0f} {ms:8.1f} {ms / (netto * 1e3) * 100:6.1f} %")
        print()

    nach_zweig = defaultdict(list)
    for t in messungen:
        for (aktion, art, sammelt), _, d, x in t:
            nach_zweig[f"{aktion} ({art}{', sammelt' if sammelt else ''})"].append(d - x * log_s)
    tabelle("Zweig (Art)", nach_zweig)

    if schritte:
        stichprobe = sum(1 for t in messungen for _ in t) / STICHPROBE
        zeilen = []
        for name, ds in schritte.items():
            gesamt = sum(ds)
            ms = gesamt / ticks * STICHPROBE * 1e3
            zeilen.append((ms, name, len(ds) / stichprobe * 100, gesamt / len(ds) * 1e6))
        zeilen.sort(reverse=True)
        print(f"{'Abschnitt (Stichprobe 1/' + str(STICHPROBE) + ')':34} {'erreicht':>8} {'ø µs':>7} {'ms/Tick':>8} {'Anteil':>7}")
        for ms, name, quote, us in zeilen:
            print(f"{name:34} {quote:7.0f} % {us:7.0f} {ms:8.1f} {ms / (netto * 1e3) * 100:6.1f} %")
        print()

    if zuege:
        nach_zug = defaultdict(list)
        for t in messungen:
            for (_, art, _), zug, d, x in t:
                if art == "Mensch":
                    nach_zug[ZUEGE[zug] if zug < len(ZUEGE) else str(zug)].append(d - x * log_s)
        tabelle("Charakterzug (Menschen)", nach_zug)


if __name__ == "__main__":
    main()
