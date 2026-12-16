# Xianxia – Stand & Plan (06.12.2026)

Zusammenfassung von allem, was bisher gebaut und gemessen wurde, und ein Fahrplan bis 1.0.
Technische Details stehen in `CLAUDE.md`, die Versuchsprotokolle in `../versuche/README.md`.

---

## 1. Wo wir stehen

### Zeitleiste

| Zeitraum | Ergebnis |
|---|---|
| Jun–Jul 2026 | Server-Grundgerüst (SpacetimeDB, C#), Pygame-Proof-of-Concept (wieder entfernt) |
| Jul–Aug 2026 | `web_client` (TypeScript + offizielles SDK), Kollision, Karteneditor, Auth gehärtet, Relogin-Bug behoben |
| Sep 2026 | NPCs mit Server-Tick, mehrere Karten, Editor-Werkzeuge (PR #4, letzter Stand auf `main`) |
| Nov 2026 | Phaser-Spielclient (`client/`, Draufsicht, 64×64-Kacheln), Spawn-im-Wasser-Fix |
| 20.11.–01.12. | NPC-Ökologie: Hunger/Jagd/Fortpflanzung, Rudel/Herden, Sippen mit Siedlungen, Kampf gegen Spieler, Ruf, Spieluhr mit Zeitraffer, Gehege-Versuche |
| 07.12. | Alle Arten außer Hase und Wolf entfernt (Tiger, Menschen samt Sippen/Siedlungen/Ruf, Fabelwesen) – auf der offenen Karte „test0.5“ wuchsen Wanderer/Räuber auf ~20.000, alle Raubtiere verhungerten |
| 10.12. | Menschen zurück, erstmal nur als Familien mit Langhaus (2×1 auf Gras, über das Bau-System) – noch keine Sippen, Siedlungen oder Handel |
| 12.12. | Charakterzüge: Stufe-1-Wirkungen der 12 Archetypen (`CHARAKTERZUEGE.md`), Stufen-Balance (+100 % Leben pro Stufe; Qi-Bedarf bleibt ×1,5) |
| 11.12. | Kultivierung der Menschen: 1:100 Qi-begabt, Meditieren, gezielte Qi-Spenden, Durchbruch, Erwachen auf Stufe 1 mit Charakterzug (12 Archetypen); Sammelbegabung auch für Spieler |
| 12.12. | Code-Durchsicht: Relogin-Test repariert, 0-Zeile im Verlauf beim Aussterben, Narren-Aura im Profil, Einblick mit Zug-Profil, Spieler löschen löst alle Sitzungen, NPC-Interpolation nach Zeitraffer; kämpfende Gruppen rücken zusammen; erzwungener Logout im Phaser-Client, wenn die eigene Karte gelöscht oder der Spieler gelöscht wird |
| 12.12. | Tick der Menschen beschleunigt (555 → 301 ms bei ~3.650 Menschen); **Herrschaft**: Herrscher fordern Familienoberhäupter heraus (Kampf bis zum Tod), Familien verteidigen einander, siedeln beim Herrscher, zahlen Qi-Tribut; Nachfolge (`Herrschaft.cs`) |
| 16.12. | Charakterzüge Phase C: Wirkungen der Stufen 3/5/10 ohne Gebäude – Held patrouilliert und ermutigt, Weiser gibt Wissen weiter und weckt Begabung, Magier kämpft aus der Ferne und erschafft Spirit Stones, Entdecker kartiert und führt Familien in neues Land, Liebender (Paare, Schönheit), Jedermann (Gemeinschaft) – `CHARAKTERZUEGE.md` |

### Was das Spiel heute kann

**Spieler**
- Registrieren/Login (SHA-256 clientseitig), Spawn auf dem nächsten begehbaren Feld
- Bewegung Feld für Feld (serverseitig geprüft, 1 Feld pro Aufruf), Kollision mit Wasser/Berg
- Meditieren (ein Knopf): sammelt Qi (Menge nach zufälliger Begabung und Stufe), bei vollem Qi Durchbruch (Stufe +1, Qi-Maximum ×1,5, +20 HP; Chancen 85/60/35/15/10 %)
- NPCs angreifen (ein angegriffener Wolf und sein Rudel wehren sich), HP, Tod → Respawn mit halbem Qi, langsame Regeneration

**Welt**
- 256×256-Karten aus Höhen-Rauschen, 6 Biome, mehrere Karten parallel
- 3 NPC-Arten: Hase (Herden, Pflanzenfresser), Wolf (Rudel, jagt Hasen) und Mensch (Familien mit Langhaus, Allesfresser, jagt Hasen) – die übrigen Arten und die Sippen wurden am 07.12.2026 entfernt, Menschen kamen am 10.12.2026 ohne Sippen zurück
- Kultivierung der Menschen: 1 von 100 Qi-begabt, meditiert satt und untätig, spendet Qi gezielt an Menschen ohne eigene Sammelfähigkeit; ab Stufe 1 erwacht der Mensch (Charakterzug aus 12 Archetypen mit Stufe-1-Wirkungen, siehe `CHARAKTERZUEGE.md`) und sammelt selbst
- Verhalten als Daten (`NPC_VERHALTEN`): Wahrnehmung, Beute/Bedrohung, Sprint/Ausdauer, Hunger aus Körpermasse, Fortpflanzung, Baue (Revier), Gruppen
- Jede Kachel hat Biom (Generatorwert) und Boden (Begehbarkeit, Ressourcen); Kräuter wachsen nach, abgegrastes Gras wird Erde und erholt sich (seit 07.12.2026, vorher Ebene → Strand)

**Werkzeuge**
- Karteneditor: Terrain, Rechteck-Füllung, NPCs/Gruppen, Spieler verschieben, Karten anlegen, Zeitraffer
- Beobachtung: `NpcEinblick` (live, was ein NPC denkt), `OekoVerlauf` (Population pro Spielminute), Artprofile
- Skripte: Smoketest, Relogin-Test, NPC-Kampf-Test, Tick-Dauer und -Phasen, handeln nach Zweigen, Ökologie-Log-Auswertung

### Umfang

~8.300 Zeilen (Server-C# + Client-TS), 32 Commits. `feature/npc-oekologie` ist 13 Commits vor `main`, 1 Commit noch nicht gepusht.

---

## 2. Was die Versuche gezeigt haben

Gehege-Versuche auf Karte 1 (3×3 Gehege à ~80×80, 5 Felder Bergwand), 28.–29.11.2026.

### Versuch 8 – zwölf Läufe, jeder hat einen Mechanismus begründet

| Problem im Lauf | Daraus entstandene Regel |
|---|---|
| Ausdauer setzte sich bei Pausen zurück → alle Räuber verhungert | Ausdauer = festes Zeitfenster |
| Fester Wolf-Cooldown + Wurf 2 → ~700 Wölfe, Beute ausgerottet | Nachwuchs kostet Beute (`RissBonusS`) |
| Ein Hase sättigt das ganze Rudel → Rudel stagnieren bei 4–6 | Mahlzeit wird 1/n geteilt |
| 1/n geteilt → Überschwingen auf 117 Wölfe/Gehege, Aussterben | Revier-Dichtebremse (6 Wölfe in 20 Feldern) |
| Dichtebremse allein → Wölfe hängen bei ~8, alle „gedränge“ | Abwandern weg vom Artschwerpunkt |
| Hasen saßen in einer Gehege-Ecke neben vollem Boden | Streifzug zielt auf Kräuter (bestes von 8 Zielen) |
| Hasen fraßen ganze Wälder in einer Stunde | Wald verödet nicht durch Fressen, nur durch Holzernte |
| Abgeweidete Ebene war sofort wieder Strand | `Schonung` bis zum ersten vollen Nachwachsen |

Weitere Regeln aus früheren Läufen (Nov 2026):

| Problem | Regel |
|---|---|
| Pflanzenfresser verhungerten neben vollen Wäldern (blieben ein Feld davor stehen) | Kräutersuche betritt das Feld (`betreten: true`) |
| Ohne Rudeljagd (alter 4-Felder-Teilradius) verhungerten die Wölfe binnen einer Stunde | `Rudeljagd` mit `RUDEL_RADIUS` 8 |
| Wölfe mit 600-s-Cooldown fanden selten einen bereiten Partner in der Nähe | `Partnersuche` |
| Kartenweites Beute-pro-Jäger-Tor (`BEUTE_PRO_JAEGER`): Wölfe in einem Gehege fraßen es leer, weil ein anderes voller Hasen war | Tor entfernt, nur lokale Dichtebremse |
| `FutterSuchen` las bis zu 48 `WorldTile` pro hungrigem Pflanzenfresser und Tick → 5,5-s-Ticks bei 6.000 NPCs | Terrain-Cache (danach 2 s) |
| Offene Karte, 19 h (07./08.12.2026): Abwandern vom Artschwerpunkt staute die Wölfe an der Küste (65 % ≤ 3 Felder vom Wasser), sie sperrten sich gegenseitig die Fortpflanzung (48 von 54 Bereiten „gedränge“), Süden/Osten wolfsfrei | **Baue** statt Dichtebremse/Partnersuche/Abwandern: Nachwuchs nur am Bau der Gruppe (Hasenbau auf Gras, Wolfsbau auf Waldboden, Mindestabstand 5/20), volle Gruppen teilen sich, die Abgespaltenen graben einen neuen Bau |
| Nur gieriger Schritt: 9 % der Hasen auf dem Weg zum Bau und 15 % der Streifzüge steckten an Seeufern/Felsriegeln fest, obwohl ein Weg existierte (Offline-Analyse 08.12.2026) | Umweg per A* nur bei Gelände-Blockade (`SchrittMitUmweg`), Weg wird gemerkt, Knotenbudget pro Tick |
| Mit Bauen und Teilung über 4 Wölfen starben die Wölfe wiederholt aus (offene Karte 08.12.2026: ~110 → 0): im Rudel von 4–5 war am Bau selten ein zweites bereites Mitglied | Wolfsrudel teilen sich erst ab 8 (`TeilenAb`), Hasen weiter ab 6 |

Lauf 12 (Endstand nach 300 Spielminuten): Hasen allein ~1.150–1.180 pro Gehege; Ebene mit 1 Rudel
~700 Hasen / 32–40 Wölfe, stabil; Wald mit Rudel ~1.070 / 28; **2 Rudel auf Ebene: komplett ausgestorben**;
Mosaik (25 % Wald) zeigte einen vollen Einbruch-und-Erholung-Zyklus.

### Versuch 9 – zusammengelegte Gehege, 596 Spielminuten (~7,5 h echt)

| Gebiet | Boden | Ø Hasen / Wölfe ab Spielmin 120 |
|---|---|---|
| A | Ebene + ~53 % Wald, nur Hasen | 3.247 / – |
| B | doppelte Ebene, 2 Rudel | 1.895 / 55 |
| 6 | Wald, 1 Rudel | 1.058 / 11 |
| 7 | Ebene, 2 Rudel | 742 / 33 (diesmal überlebt) |
| 8 | Ebene + 25 % Wald, 1 Rudel | 815 / 33 |
| 9 | Ebene + ~55 % Wald, 2 Rudel | 865 / 37 |

**Nichts ausgestorben.** Beim unbeobachteten Weiterlaufen danach starb Gebiet 9 aber doch aus,
Gebiet 6 fiel auf 6 Wölfe.

### Kernerkenntnisse

1. **Tragfähigkeit kommt vom Nachwachsen, nicht vom Vorrat**: ~1.100 Hasen pro 80×80, egal wie viel Wald. Wer mehr/weniger Pflanzenfresser will, dreht an `KRAEUTER_NACHWACHS_CHANCE`, nicht an `KRAEUTER_MAX`.
2. **Ein Rudel pro 80×80 ist stabil** (~30–40 Wölfe). Zwei Rudel auf kleiner Fläche sind ein Glücksspiel – mal stabil, mal Totalausfall. Kleine Gebiete bleiben anfällig.
3. **Wald ist Deckung**: Im reinen Wald halten Wölfe nur ~10, weil sie Beute nur auf 2 Felder sehen.
4. **Nur Hase/Wolf.** Die übrigen Arten waren nie unter Gehege-Bedingungen gemessen; auf der offenen Karte „test0.5“ (06./07.12., ~245 Spielminuten) explodierten Wanderer (bis ~10.000) und Räuber (~14.000), Wolf, Tiger, Fuchsgeist und Einsiedler starben aus. Daraufhin wurden alle Arten außer Hase und Wolf entfernt (Auswertung in `../versuche/README.md`).

### Leistung & Speicher

| NPCs | Tick-Dauer |
|---|---|
| ~600 (frische Karte) | 30–60 ms |
| ~1.700 | ~100 ms |
| ~3.650 Menschen (fast alle kultivierend, 12.12.) | ~570–800 ms |
| ~6.600 | ~1,5 s |
| ~8.800 | ~1,9 s |

- Bei 6.600 NPCs schafft der Zeitraffer 5 nur ~1,7 Spielminuten pro Echtminute.
- **Commitlog wächst 250–700 MB/h** bei 5.000–9.000 NPCs (fast nur NPC-Positionen). Aktuell **21 GB** in `~/.local/share/spacetime/data/replicas`, **11 GB frei** auf der Platte.

---

## 3. Lücke: viel Welt, wenig Spiel

Die Ökologie ist inzwischen tief, aber der Spieler kann nur laufen, einen Qi-Knopf drücken,
würfeln (Durchbruch) und zuschlagen. Es gibt kein Inventar, keine Gegenstände, keine
Belohnung fürs Jagen, kein Ziel. Die „Geplant“-Liste im README (Sekten, Geistbestien, Alchemie,
PvP, Geistkristall-Wirtschaft, OAuth) ist seit Juni unverändert.

**Vorschlag:** Die Ökologie ist gut genug, um darauf zu bauen. Nächster Schwerpunkt sollte die
Spieler-Kernschleife sein – und die Welt liefert die Rohstoffe dafür (Kräuter, Beute).

---

## 4. Fahrplan

### Phase 0 – Aufräumen (kurz, vor allem anderen)

- [ ] Platz schaffen: 21 GB alte Replikas / Commitlog sichten und entscheiden, was weg darf (nur nach Rücksprache löschen)
- [ ] Künftige Langzeit-Versuche auf einem Wegwerf-Server mit eigenem `--data-dir` fahren
- [ ] Letzten Commit pushen, `feature/npc-oekologie` per PR nach `main` bringen (Phaser-Client, Spawn-Fix und Ökologie sind dort noch nicht drin)
- [x] `Durchbruch` auf `ctx.Rng` umstellen (11.12.2026)
- [x] `client/README.md` aktualisieren (Spawn-im-Wasser-Bug steht noch als offen drin) (12.12.2026)
- [x] README „Features“ an den echten Stand anpassen (12.12.2026; „Geplant“ unverändert)
- [ ] Alte Worktree `.claude/worktrees/fix-spawn-water` und Branch `fix/spawn-in-water` aufräumen

### Phase 1 – Ökologie abschließen

- [x] ~~Gehege-Versuche für Tiger, Fabelwesen, Sippen~~ – Arten am 07.12.2026 entfernt
- [ ] Ganze offene Karte (ohne Gehege) über mehrere Stunden: Bleiben Hase und Wolf erhalten?
- [x] ~~Erweckungs-Kette der Menschen begrenzen~~ – Nutzer 12.12.2026: bleibt so, Menschen nicht benachteiligen; stattdessen der Tick beschleunigt (unten). Bisherige Beobachtung: Jeder Erwachte sammelt und spendet; bei Tausenden Spendern bekommt jedes Neugeborene schnell 100 Qi und erwacht (85 %). Auf Karte 2 sind nur noch ~12 von ~3.650 Menschen auf Stufe 0, die 1:100-Begabung zählt nicht mehr, die längeren Leben ließen den Bestand von ~1.000 auf ~3.650 wachsen (seitdem flach). Vorschläge: A Spenden nur in der Familie, B Chance auf Stufe 1 für Nicht-Begabte nach Begabung (empfohlen), C nur Begabte schaffen Stufe 1. Außerdem: die 188–298 Menschen über Stufe 10 aus der ×1,1-Phase zurücksetzen oder lassen.
- [x] **Tick der Menschen beschleunigt (12.12.2026)**: auf einer Kopie der Live-Welt (Karte 2, ~3.650 Menschen) sauberer Tick 555 → 301 ms, `handeln` 346 → ~125 ms – Empfängerliste für Spenden, Liste der Angegriffenen für `HeldenAlarm`, Fähigkeits-Bits und Profile/Wirkungen per Referenz, Meditation exakt angespart und in 10-Tick-Blöcken gutgeschrieben (~10× weniger `Kultivierung`-Updates), keine Beutesuche ohne Beute. Verhalten unverändert. Übrig: A*-Umwege der streifenden Menschen (~3.000 Knoten/Tick). Die Erweckungs-Kette bleibt bewusst (Nutzer: Menschen nicht benachteiligen).
- [x] **Charakterzüge Phase C (16.12.2026)**: höhere Stufen ohne Gebäude, je Wirkung ein Szenario-Test; A/B auf einer Kopie der Live-Welt (~7.600 NPCs): Tick alt 719/736 ms, neu 734/725 ms (gleich), `laden_zuege` +3 ms; Smoke-, Relogin-, Kampf- und Kartentests grün; lokal veröffentlicht. Beobachtung dabei: auf Karte 2 stellen die Rebellen 154 von 266 Menschen ab Stufe 5 und 17 von 23 ab Stufe 10 (vermutlich, weil sie außerhalb jeder Herrschaft keinen Tribut zahlen) – prüfen.
- [ ] **Offen (Nutzer, 11.12.2026): erst nach dem Ausbau der Menschen** – Menschen zusammen mit Hasen und Wölfen auf Karte 1 setzen und beobachten. Bisher nur allein auf Karte 2: ~600, begrenzt durch den Platz für Langhäuser. Fragen: Wächst die Zahl der Familien unbegrenzt (nur Gras-Platz und Kräuter bremsen), verdrängen sie die Wölfe über die Hasen? Stellschrauben: `BauAbstand` 6, `ReproCooldownS` 900, `TeilenAb` 7
- [ ] Kleine Populationen absichern (Gebiet 9/6 starben nach Stunden doch aus) – z. B. Zuwanderung vom Kartenrand oder seltener Neu-Spawn bei Aussterben
- [ ] Performance: Ziel festlegen (z. B. ≤ 300 ms bei normaler Kartenbelegung); Positions-Schreiben der NPCs reduzieren (nur sichtbare/bewegte), um Tick und Commitlog zu entlasten
- [ ] Entscheidung: Welche NPC-Dichte wollen wir auf einer Spielkarte? (Davon hängen Tick-Budget und Zeitraffer ab)

### Phase 2 – Spieler-Kernschleife (Schwerpunkt)

**Kultivierung**
- [ ] Stufen mit Namen und Reichen (z. B. Qi-Verdichtung → Grundlegung → Goldkern …), sichtbar im HUD
- [ ] Qi-Sammeln an den Ort binden (Biom, Qi-Adern, Ruheplätze) statt eines Knopfs ohne Kontext; Meditation mit Dauer
- [ ] Durchbruch vorbereiten können (Pillen, Ort, Ruf) statt reinem Würfeln; Fehlschlag mit spürbarer Folge

**Nahrungssystem** (Oberpunkt, Nutzer 12.12.2026) – wer wovon satt wird, einheitlich regeln
- [ ] **Zurückgestellt (12.12.2026): Satt durch Verteidigungs-Kills.** Tötet ein NPC einen Spieler im Alarm, wird er satt
  (`NpcGreiftSpielerAn`: jeder Jäger mit `BeuteMaske != 0`, auch Wölfe und Menschen, die Spieler nie jagen); tötet er einen
  NPC zur Verteidigung, nicht (`NpcGreiftNpcAn`: nur Beute laut `BeuteMaske`). Vorschlag: nur satt, wenn die Art Spieler
  jagt (`GreiftSpielerAn`) – beim Ausbau des Nahrungssystems mit entscheiden.

**Gegenstände & Inventar**
- [ ] Inventar-Tabelle (Spieler × Gegenstand × Menge)
- [ ] Kräuter sammeln (nimmt sie aus der Welt → wirkt auf die Ökologie)
- [ ] Beute von NPCs (Felle, Kerne von Fabelwesen)

**Alchemie**
- [ ] Rezepte: Kräuter/Kerne → Pillen (Heilung, Qi, Durchbruch-Hilfe)

**Kampf**
- [ ] Spieler-Schaden skaliert mit Stufe; Techniken/Fähigkeiten (mind. 2–3)
- [ ] Rückmeldung im Client: Treffer-Zahlen, NPC-HP-Balken, Abklingzeiten
- [ ] **Respawn-System überarbeiten (zurückgestellt, Nutzer 12.12.2026).** Beobachtet: ein besiegter Spieler erscheint am
  festen `SpawnPunkt` wieder – steht der Angreifer dort (Rudel am Spawn), ist dessen Alarm (15 s) noch aktiv und der
  Spieler stirbt gleich erneut (`test_npc_kampf.mjs`: `tode=2`). Der Respawn setzt keinen Alarm zurück und hat keinen Schutz.

**Sippen als Spielpartner** (Sippen sind seit 07.12.2026 entfernt – müssten neu gebaut werden)
- [ ] Handel (braucht Inventar): Kräuter/Felle gegen Nahrung/Gegenstände
- [ ] Aufträge der Sippe (Räuber vertreiben, Wölfe jagen) → Ruf und Belohnung

### Phase 3 – Welt & Gemeinschaft

- [ ] Sekten/Fraktionen der Spieler (Mitgliedschaft, Rang, gemeinsamer Ort)
- [ ] Geistbestien: Fabelwesen zähmen oder binden
- [ ] Geistkristall-Wirtschaft (Währung aus Qi-Adern / Fabelwesen)
- [ ] PvP-Regeln (wo, wann, Folgen für Ruf)
- [ ] Chat (Nähe- und Sektenchat)

### Phase 4 – Client & Präsentation

- [ ] Echte Grafik statt Farbflächen (Kacheln, Figuren, Gebäude)
- [ ] Automatischer Reconnect bei Verbindungsabbruch
- [ ] Offline-Spieler nicht mehr zeichnen
- [x] Touch-Steuerung (D-Pad wie im `web_client`, 07.12.2026)
- [ ] Ein Konto in zwei Tabs: Online-Status korrekt halten

### Phase 5 – Weg zu 1.0

- [ ] Cloudflare: WebSockets für `dbantalia.leseptum.de` einschalten (Zone-Einstellung), Zugang von außen testen
- [ ] OAuth-Login (Discord/Google) oder serverseitiges Salz für Passwörter
- [ ] Schema einfrieren bzw. Migrationsweg klären (jede neue Pflichtspalte erzwingt bisher ein Datenlöschen)
- [ ] Erst dann Maincloud (bis 1.0 bleibt alles lokal)

---

## 5. Offene Entscheidungen

1. **Spielziel**: Was ist die Langzeit-Motivation – Aufstieg der Kultivierung, Sekten-Machtkampf, Erkundung mehrerer Welten (Karten als „Multiversum“)?
2. **Rolle der Ökologie**: Kulisse, Ressourcenquelle oder etwas, das Spieler bewusst steuern/zerstören können?
3. **NPC-Dichte & Zeitraffer** im echten Spiel (bestimmt Tick-Budget und Speicher).
4. **Reihenfolge Phase 2**: Inventar + Alchemie zuerst (nutzt die Kräuter-Ökologie direkt) oder Kampf zuerst?
5. Wann `feature/npc-oekologie` nach `main`?
