#!/usr/bin/env python3
"""Wertet die Modul-Logs der Ökologie aus (nur lesen, nichts am Server).

Quellen (eine davon):
  scripts/oeko_log.py                        # neuestes Replica-Verzeichnis des lokalen Servers
  scripts/oeko_log.py <module_logs-Verzeichnis oder .log-Datei ...>
  spacetime logs -s local xianxia -n 99999 | scripts/oeko_log.py -

Optionen:
  --karte N        nur diese Karte
  --stunden N      Auflösung der Zeitleiste in Stunden (Standard 1; 0.25 = Viertelstunde)
  --seit ISO       erst ab diesem Zeitpunkt (UTC, z. B. 2026-11-27T12:00)
  --ereignisse     zusätzlich alle seltenen Ereignisse einzeln auflisten
  --verhalten      Verhaltenstabelle je Art (aus "Verhalten Karte"-Zeilen, ab 2026-11-28)
  --art A,B        nur diese Arten in der Verhaltenstabelle (z. B. Hase,Wolf)

Spalten der Verhaltenstabelle (Mittel über das Fenster):
  ø        mittlere Anzahl lebender NPCs der Art
  hungrig  Anteil der NPC-Ticks, in denen sie hungrig waren
  leer     hungrig und dabei "nichts"/"wandert" (findet weder Beute noch Futter)
  jagd/min Jagdticks pro Minute (alle NPCs der Art zusammen)
  sprint   Anteil der Jagdticks mit Sprint (>1 Feld)
  erschöpft Anteil der Jagdticks, die im Erschöpfungsfenster begannen (nur 1 Feld/Tick)
  abstand  Abstand zur Beute vor > nach dem eigenen Schritt (Beute zieht danach)
  dran/min Jagdticks, nach denen die Beute in Angriffsreichweite war
  risse/min erlegte Beute pro Minute (macht satt)
  aktionen häufigste Aktionen in % der NPC-Ticks

Liest die Zeilen "Oeko Karte ..." (Bestand je Art, Geburten/Tode), "Verhalten Karte ..."
(Aktionen je Art, Jagden, Treffer) und Ereignisse (Publish, neue Karte, Siedlung gegründet/
verlassen, Kämpfe gegen Spieler). Ausgabe: je Karte eine Zeitleiste, wann welche Art ausstarb
(und was davor passierte), und eine Ereignisübersicht.

Hinweis: Vor dem 2026-11-28 zählte die Oeko-Zeile Geburten/Hunger/Alter nur aus dem letzten
OekoTick (5 s, also ~1/12 der Minute) - diese Zeilen sind als "alt" markiert und nur als Trend
brauchbar. Zeilen ohne "durch Spieler" sind das alte Format.
"""
import glob
import json
import os
import re
import sys
from collections import defaultdict
from datetime import datetime, timezone

# Seit dem 07.12.2026 gibt es nur noch Hase (0) und Wolf (1), seit dem 10.12.2026 wieder Mensch (2).
# Ältere Logs haben Bestandslisten mit 9 Einträgen, dort ist Index 2 der Tiger (ARTEN_ALT). Die
# Zeitleiste zeigt nur Arten, die im Fenster vorkommen.
ARTEN_ALT = ["Hase", "Wolf", "Tiger", "Wanderer", "Einsiedler", "Räuber", "Fuchsgeist", "Kranich-Fee", "Berggeist"]
KURZ_ALT = ["Hase", "Wolf", "Tigr", "Wand", "Eins", "Räub", "Fuch", "Kran", "Berg"]
ARTEN_NEU = ["Hase", "Wolf", "Mensch"]
KURZ_NEU = ["Hase", "Wolf", "Mens"]
ARTEN = ARTEN_ALT + ["Mensch"]  # Reihenfolge der Verhaltenstabellen (dort stehen Namen im Log)


def namen(reihe):
    """(ARTEN, KURZ) passend zu den Bestandslisten: 9 Einträge = Logs vor dem 07.12.2026."""
    if any(len(d["bestand"]) > len(ARTEN_NEU) for _, d in reihe):
        return ARTEN_ALT, KURZ_ALT
    return ARTEN_NEU, KURZ_NEU

OEKO = re.compile(
    r"Oeko Karte (\d+): (\d+) NPCs \[([\d,]*)\], \+(\d+) geboren, -(\d+) verhungert, -(\d+) Alter, "
    r"(\d+) gerissen(?:, (\d+) durch Spieler)? seit letztem Log(?:, (\d+) Siedlungen, (\d+) Gebäude)?")
VERHALTEN = re.compile(r"Verhalten Karte (\d+) \((\d+) Ticks\): (.*)")
ART_EINTRAG = re.compile(r"^(\w+) ø(\d+) hungrig (\d+)% leer (\d+)% \[([^\]]*)\]"
                         r"(?: jagd (\d+) sprint (\d+)%(?: erholt (\d+)% erschöpft (\d+)%)? abstand ([\d.]+)>([\d.]+) dran (\d+))?(?: risse (\d+))?")
CS_NAMEN = {"Raeuber": "Räuber", "KranichFee": "Kranich-Fee"}
EREIGNIS = [
    ("publish", re.compile(r"^(Updated program to|Creating table `world_tile`|Database initialized)")),
    ("karte", re.compile(r"Neue Karte erstellt|Weltgenerierung abgeschlossen")),
    ("gründung", re.compile(r"gründet .* bei \(")),
    ("verlassen", re.compile(r"ist verlassen")),
    ("spieler", re.compile(r"wurde von .* besiegt|NPC \d+ \(#\d+\) wurde besiegt")),
    ("abspaltung", re.compile(r"spaltet|zieht aus|Auszug")),
]
KLEINKRAM = re.compile(r"NpcTick (Start|Ende|Messpunkt)|fertig bei|plündert|Creating table|Creating index|Creating sequence|Creating constraint")


def iso(ts_us):
    return datetime.fromtimestamp(ts_us / 1e6, tz=timezone.utc).strftime("%Y-%m-%d %H:%M")


def zeilen_lesen(quellen):
    """Liefert (ts_us, message) aus JSON-Modullogs oder Textausgabe von `spacetime logs`."""
    # "2026-11-28T11:50:49.301577Z  INFO: init /pfad/Lib.cs:168: Text" (Reducer und Pfad optional)
    text_ts = re.compile(r"^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?)Z\s+\w+:\s+(?:(?:\S+\s+)?\S+\.cs:\d+:\s+)?(.*)$")
    for q in quellen:
        f = sys.stdin if q == "-" else open(q, encoding="utf-8", errors="replace")
        for roh in f:
            roh = roh.rstrip("\n")
            if roh.startswith("{"):
                try:
                    j = json.loads(roh)
                except json.JSONDecodeError:
                    continue
                yield j.get("ts", 0), j.get("message", "")
            else:
                m = text_ts.match(roh)
                if not m:
                    continue
                dt = datetime.fromisoformat(m.group(1)).replace(tzinfo=timezone.utc)
                yield int(dt.timestamp() * 1e6), m.group(2)


def standard_quellen():
    basis = os.path.expanduser("~/.local/share/spacetime/data/replicas")
    dirs = [d for d in glob.glob(os.path.join(basis, "*", "module_logs")) if glob.glob(os.path.join(d, "*.log"))]
    if not dirs:
        sys.exit("keine Modul-Logs gefunden - Pfad oder '-' angeben")
    neueste = max(dirs, key=lambda d: max(os.path.getmtime(p) for p in glob.glob(os.path.join(d, "*.log"))))
    print(f"Quelle: {neueste}", file=sys.stderr)
    return sorted(glob.glob(os.path.join(neueste, "*.log")))


def main(argv):
    karte_filter, stunden, seit, ereignisse_zeigen, quellen = None, 1.0, 0, False, []
    verhalten_zeigen, arten_filter = False, None
    it = iter(argv)
    for a in it:
        if a == "--karte":
            karte_filter = int(next(it))
        elif a == "--stunden":
            stunden = float(next(it))
        elif a == "--seit":
            seit = int(datetime.fromisoformat(next(it)).replace(tzinfo=timezone.utc).timestamp() * 1e6)
        elif a == "--ereignisse":
            ereignisse_zeigen = True
        elif a == "--verhalten":
            verhalten_zeigen = True
        elif a == "--art":
            arten_filter = {x.strip() for x in next(it).split(",")}
        elif a in ("-h", "--help"):
            print(__doc__)
            return
        elif os.path.isdir(a):
            quellen += sorted(glob.glob(os.path.join(a, "*.log")))
        else:
            quellen.append(a)
    if not quellen:
        quellen = standard_quellen()

    oeko = defaultdict(list)        # karte -> [(ts, dict)]
    verhalten = defaultdict(list)   # karte -> [(ts, text)]
    ereignisse = []                 # (ts, art, text)
    for ts, msg in zeilen_lesen(quellen):
        if ts < seit:
            continue
        m = OEKO.search(msg)
        if m:
            k = int(m.group(1))
            bestand = [int(x) for x in m.group(3).split(",") if x != ""]
            oeko[k].append((ts, {
                "lebend": int(m.group(2)), "bestand": bestand,
                "geboren": int(m.group(4)), "verhungert": int(m.group(5)), "alter": int(m.group(6)),
                "gerissen": int(m.group(7)), "spieler": int(m.group(8) or 0),
                "alt": m.group(8) is None, "siedlungen": int(m.group(9) or 0), "gebaeude": int(m.group(10) or 0),
            }))
            continue
        m = VERHALTEN.search(msg)
        if m:
            verhalten[int(m.group(1))].append((ts, int(m.group(2)), m.group(3)))
            continue
        if KLEINKRAM.search(msg) and not msg.startswith("Creating table `world_tile`"):
            continue
        for art, rx in EREIGNIS:
            if rx.search(msg):
                ereignisse.append((ts, art, msg))
                break

    karten = sorted(k for k in oeko if karte_filter in (None, k))
    if not karten:
        sys.exit("keine 'Oeko Karte'-Zeilen gefunden")

    for k in karten:
        reihe = sorted(oeko[k], key=lambda e: e[0])
        print(f"\n=== Karte {k}: {iso(reihe[0][0])} bis {iso(reihe[-1][0])} UTC, {len(reihe)} Zeilen ===")
        zeitleiste(reihe, stunden)
        aussterben(reihe)
        if verhalten.get(k) and verhalten_zeigen:
            verhaltenstabelle(verhalten[k], stunden, arten_filter)
        elif verhalten.get(k):
            print(f"\n({len(verhalten[k])} Verhaltenszeilen vorhanden - mit --verhalten anzeigen)")

    print("\n=== Ereignisse ===")
    zaehl = defaultdict(int)
    for _, art, _ in ereignisse:
        zaehl[art] += 1
    for ts, art, msg in ereignisse:
        if art in ("publish", "karte") or ereignisse_zeigen:
            print(f"  {iso(ts)}  [{art}] {msg[:120]}")
    print("  Summen: " + ", ".join(f"{a} {n}" for a, n in sorted(zaehl.items())))


def zeitleiste(reihe, stunden):
    fenster = int(stunden * 3600e6)
    eimer = defaultdict(list)
    for ts, d in reihe:
        eimer[ts // fenster].append(d)
    # Spalten nur für Arten, die im Zeitraum vorkommen (mindestens Hase/Wolf); Siedlungen/Gebäude
    # nur, wenn es welche gab (Logs vor dem 07.12.2026).
    arten_namen, kurz = namen(reihe)
    arten = 2
    for _, d in reihe:
        for i, v in enumerate(d["bestand"][:len(arten_namen)]):
            if v:
                arten = max(arten, i + 1)
    sdl = any(d["siedlungen"] or d["gebaeude"] for _, d in reihe)
    voll = lambda bestand: (bestand + [0] * arten)[:arten]
    print(f"Bestand = Stand am Ende des Fensters, Geburten/Tode = Summe im Fenster")
    print(f"{'Zeit (UTC)':16} " + " ".join(f"{n:>5}" for n in kurz[:arten])
          + "   +geb  -hung  -alt  riss  spiel" + ("  Sdl  Geb" if sdl else ""))
    erste_ts, erste = reihe[0]
    print(f"{iso(erste_ts):16} " + " ".join(f"{v:>5}" for v in voll(erste["bestand"])) + "  (erste Zeile)")
    for b in sorted(eimer):
        ds = eimer[b]
        last = ds[-1]
        summe = lambda f: sum(d[f] for d in ds)
        alt = "  (alt: nur 5-s-Stichproben)" if all(d["alt"] for d in ds) else ""
        print(f"{iso(b * fenster):16} " + " ".join(f"{v:>5}" for v in voll(last["bestand"]))
              + f"  {summe('geboren'):>5} {summe('verhungert'):>6} {summe('alter'):>5} {summe('gerissen'):>5}"
              f" {summe('spieler'):>6}" + (f" {last['siedlungen']:>4} {last['gebaeude']:>4}" if sdl else "") + alt)


def verhaltenstabelle(zeilen, stunden, arten_filter):
    fenster = int(stunden * 3600e6)
    # art -> eimer -> Summen (gewichtet mit NPC-Ticks = ø * Ticks)
    daten = defaultdict(lambda: defaultdict(lambda: defaultdict(float)))
    for ts, ticks, text in zeilen:
        for teil in text.split(" ; "):
            m = ART_EINTRAG.match(teil.strip())
            if not m:
                continue
            art = CS_NAMEN.get(m.group(1), m.group(1))
            if arten_filter and art not in arten_filter:
                continue
            d = daten[art][ts // fenster]
            npc_ticks = int(m.group(2)) * ticks
            d["minuten"] += ticks / 60
            d["npc_ticks"] += npc_ticks
            d["hungrig"] += int(m.group(3)) * npc_ticks
            d["leer"] += int(m.group(4)) * npc_ticks
            paare = m.group(5).split(" ")
            for name, pct in zip(paare[0::2], paare[1::2]):
                d["akt:" + name] += int(pct) * npc_ticks
            if m.group(6):
                jagd = int(m.group(6))
                d["jagd"] += jagd
                d["sprint"] += int(m.group(7)) * jagd
                d["erschoepft"] += int(m.group(9) or 0) * jagd
                d["vorher"] += float(m.group(10)) * jagd
                d["nachher"] += float(m.group(11)) * jagd
                d["dran"] += int(m.group(12))
            if m.group(13):
                d["risse"] += int(m.group(13))
    for art in [a for a in ARTEN if a in daten]:
        print(f"\nVerhalten {art}:")
        print(f"{'Zeit (UTC)':16} {'ø':>5} {'hungrig':>7} {'leer':>5} {'jagd/min':>8} {'sprint':>6} {'erschöpft':>9} {'abstand':>9} "
              f"{'dran/min':>8} {'risse/min':>9}  aktionen")
        for b in sorted(daten[art]):
            d = daten[art][b]
            nt, mins, jagd = d["npc_ticks"] or 1, d["minuten"] or 1, d["jagd"]
            akt = sorted(((k[4:], v / nt) for k, v in d.items() if k.startswith("akt:") and v > 0), key=lambda e: -e[1])
            abstand = f"{d['vorher'] / jagd:.1f}>{d['nachher'] / jagd:.1f}" if jagd else "-"
            print(f"{iso(b * fenster):16} {nt / (mins * 60):>5.0f} {d['hungrig'] / nt:>6.0f}% {d['leer'] / nt:>4.0f}% "
                  f"{jagd / mins:>8.1f} {(d['sprint'] / jagd if jagd else 0):>5.0f}% {(d['erschoepft'] / jagd if jagd else 0):>8.0f}% {abstand:>9} "
                  f"{d['dran'] / mins:>8.1f} {d['risse'] / mins:>9.2f}  "
                  + " ".join(f"{n} {p:.0f}" for n, p in akt[:4]))


def aussterben(reihe):
    """Je Art jede Episode "vorhanden -> 0": Beginn (erster Wert > 0 nach einer Null bzw.
    Logbeginn), Höchststand, wann sie auf 0 fiel und wie lange das dauerte. Spätere Episoden
    entstehen z. B. durch NPCs, die im Editor gesetzt wurden."""
    zeilen = []
    for a, name in enumerate(namen(reihe)[0]):
        werte = [(ts, d["bestand"][a] if a < len(d["bestand"]) else 0) for ts, d in reihe]
        if max(v for _, v in werte) == 0:
            zeilen.append(f"  {name:11} nie vorhanden")
            continue
        start = None
        hoch = (0, 0)
        for ts, v in werte:
            if v > 0 and start is None:
                start, hoch = (ts, v), (ts, v)
            elif v > 0 and v > hoch[1]:
                hoch = (ts, v)
            elif v == 0 and start is not None:
                dauer = (ts - start[0]) / 60e6
                zeilen.append(f"  {name:11} {iso(start[0])} Start {start[1]:>4}, Höchststand {hoch[1]:>4} um {iso(hoch[0])}, "
                              f"0 um {iso(ts)} (nach {dauer:.0f} min)")
                start = None
        if start is not None:
            zeilen.append(f"  {name:11} {iso(start[0])} Start {start[1]:>4}, Höchststand {hoch[1]:>4} um {iso(hoch[0])}, "
                          f"lebt noch ({werte[-1][1]})")
    print("\nBestandsepisoden (vorhanden -> ausgestorben):")
    print("\n".join(zeilen))


if __name__ == "__main__":
    main(sys.argv[1:])
