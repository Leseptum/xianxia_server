# Charakterzüge (Archetypen)

Entwurf, wird Typ für Typ mit dem Nutzer festgelegt (seit 11.12.2026). Quelle der 12 Archetypen: `notiz.txt`.

## Stand der Umsetzung

- **12.12.2026 – Phase A + B umgesetzt** (`kern/Simulation/Charakterzuege.cs`): Stufen-Balance (+100 % Leben pro Stufe;
  Qi-Maximum bleibt ×1,5 pro Stufe – ×1,1 ließ die Besten in einer Stunde auf Stufe 30 steigen) und alle Stufe-1-Wirkungen außer Herrscher (Herrschaft) und Schöpfer (Ressourcen),
  dazu „Tiere vertrauen ihm“ des Unschuldigen ab Stufe 3. Im Editor: Zug/Stufe setzen und Wirkungen ansehen.
- **Erweckungs-Kette (12.12.2026, Karte 2)**: Fast jeder Mensch erwacht – die Spenden der vielen Erwachten
  bringen jedes Neugeborene schnell auf Stufe 1. Entscheidung des Nutzers: bleibt so (Menschen nicht benachteiligen);
  stattdessen wurde der Tick der Menschen beschleunigt (555 → 301 ms bei ~3.650 Menschen, `PLAN.md`).
- **12.12.2026 – D Herrschaft umgesetzt** (`kern/Simulation/Herrschaft.cs`, ohne die Halle der Stufe 10), dazu „Passt sich an“ des
  Jedermann (Aufnahme ohne Kampf). Entscheidungen zu den offenen Punkten unten beim Herrscher.
- **16.12.2026 – C höhere Stufen (ohne Gebäude) umgesetzt** (`kern/Simulation/Charakterzuege.cs`), Zahlen und
  Auslegungen mit dem Nutzer abgestimmt, Einzelheiten unten im Abschnitt „Phase C“. Stand auf Karte 2 an diesem Tag
  (3.725 Menschen): 501 auf Stufe ≥ 3, 266 auf ≥ 5, 23 auf ≥ 10 – davon Rebellen 212/154/17 (sie zahlen keinen Tribut),
  Entdecker nur 2/0/0 und Magier 35/9/0, ihre höheren Wirkungen sind also vorerst kaum zu sehen.
- **Als Nächstes**: E – Gebäude der Stufe 10 (Halle u. a.).

## Grundregeln


- Ein Mensch bekommt seinen Charakterzug beim **Erwachen** (erster Durchbruch auf Stufe 1, `kern/Simulation/Kultivierung.cs`).
- Jeder Typ wächst mit der Stufe: Wirkungen ab Stufe 1, stärkere Fähigkeiten auf höheren Stufen
  (z. B. 3, 5), auf Stufe 10 ein **eigenes Gebäude**.
- **Leben pro Stufe**: +100 % Lebensdauer je Stufe (umgesetzt, `LEBEN_PRO_STUFE`); Qi-Maximum ×1,5 je Stufe.
- **Unschuldiger**: „Tiere vertrauen ihm“ ab Stufe 3 (Annahme bei der Umsetzung).
- **Spieler** sollen die Typen später als **Klassen** wählen können: Wirkungen so formulieren, dass sie
  für Spieler sinnvoll sind (Qi, Durchbruch, Kampf, Gebäude); reine NPC-Familienregeln gelten für
  Spieler nicht oder in eigener Form.

## Festgelegt

### Der Herrscher – Ordnung, Verantwortung, Gestaltungsmacht

| Stufe | Wirkung |
|---|---|
| 1 | Führt seine Familie. **Fordert die Oberhäupter anderer Familien heraus** – echter Kampf (normaler NPC-Kampf, die Familie wehrt sich per Alarm, beide können sterben). Gewinnt er, gehört die Familie zu seiner **Herrschaft**. |
| 1 / 5 / 10 | Langhäuser in seiner Herrschaft dürfen **dichter** stehen, nach seiner Stufe: Stufe 1 → 5 Felder, Stufe 5 → 3, Stufe 10 → 2 (normal 6). |
| 3 | **Größere Familien**: Familien seiner Herrschaft teilen sich erst bei 10 statt 7 Mitgliedern. |
| 10 | Gebäude **Halle**: **Dorfmitte** – Familien ohne Langhaus in der Nähe siedeln bevorzugt um die Halle, neue Familien seiner Herrschaft bauen dort. **Mehr Reichweite** – von der Halle aus fordert und beherrscht er Familien in größerem Umkreis. |

- **Nachfolge**: stirbt er, übernimmt ein Mitglied seiner Herrschaft mit Herrscher-Zug (das mit der höchsten Stufe),
  sonst das Mitglied mit der höchsten Stufe (auch ohne Herrscher-Zug); gibt es niemanden, zerfällt die Herrschaft in
  freie Familien. Der Vorrang des Zugs ist eine Nutzerentscheidung vom 13.12.2026: nach der Stufe allein regierten auf
  Karte 2 nach einem Tag 160 von 161 Herrschern ohne Zug, 219 Menschen mit Herrscher-Zug dienten als Vasallen, und es
  gab keine Eroberungen mehr.
- Braucht eine Ebene über der Familie: **Herrschaft** (Herrscher + Familien), neu und klein, nicht die alten Sippen.

Entschieden (Nutzer, 12.12.2026):
- **Reichweite** wächst mit den annektierten Langhäusern: herausfordern darf er Familien, deren Langhaus höchstens 18 Felder
  (3 × Langhaus-Abstand) von irgendeinem Langhaus seiner Herrschaft entfernt ist.
- **Sieg**: das Oberhaupt ist tot (Kampf bis zum Tod; durch ihn oder seine Leute). War es selbst Herrscher, geht dessen
  **ganze Herrschaft** über.
- **Die Familie kämpft mit** (Nutzer, 15.12.2026): fordert der Herrscher heraus, greifen die satten Mitglieder seiner
  eigenen Familie in 12 Feldern um ihn das Oberhaupt mit an, solange er selbst satt ist. Vasallenfamilien helfen nur
  beim Verteidigen. Die Nachfolge bleibt beim Tod des Herrschers (Herrscher-Zug aus der ganzen Herrschaft vor Stufe);
  kein Abtreten und kein Putsch gegen einen Herrscher ohne Zug (Nutzer, 15.12.2026).
- **Für die Familien**: sie **verteidigen einander**, neue Familien **siedeln beim Herrscher** (um sein Langhaus; seit 13.12.2026 um ein zufälliges Langhaus der
  Herrschaft, weil der Kreis um das Herrscher-Langhaus bald voll war und die Gebiete nur noch nach innen wuchsen), und
  jeder Sammler zahlt **Qi-Tribut** (10 % seines Qi alle 5 Spielminuten).
- Annahmen bei der Umsetzung: Oberhaupt = regierender Herrscher, sonst Mitglied mit Herrscher-Zug, sonst Gründer, sonst
  höchste Stufe; nur regierende Herrscher fordern heraus (ein beherrschter Herrscher dient); ein Nachfolger ohne
  Herrscher-Zug hält die Herrschaft, erweitert sie aber nicht.

### Der Weise – Erkenntnis, Wahrheit, Verständnis

| Stufe | Wirkung |
|---|---|
| 1 | **Meditiert 50 % schneller.** **Erkennt Begabung**: spendet gezielt an die Begabtesten (statt an den, der seinem Durchbruch am nächsten ist). **Sicherer Durchbruch**: ein Fehlschlag kostet nur ein Viertel statt der Hälfte seines Qi. |
| 1 | **Lehren**: Menschen in seiner Nähe, die selbst nicht sammeln können, erwachen leichter (höhere Durchbruchchance). |
| 5 | **Wissen weitergeben**: wer bei ihm erwacht, bekommt bevorzugt den Weisen- oder einen ruhigen Zug. |
| 10 | **Begabung wecken**: kann einem gewöhnlichen Menschen selten die Sammelfähigkeit schenken. Gebäude **Bibliothek**: erwachte Menschen im Umkreis bekommen bessere Durchbruchchancen auf höheren Stufen (wo sie sonst nur 10 % haben). |

### Der Magier – Verwandlung, Zusammenhänge, Unmögliches

| Stufe | Wirkung |
|---|---|
| 1 | **Durchbruch-Bonus**: +15 Prozentpunkte auf die eigene Durchbruchchance. **Spirit Stones**: doppelter Spirit-Stone-Bonus beim Meditieren. |
| 5 | **Zauberkampf**: greift aus 2–3 Feldern Entfernung mit Qi an statt im Nahkampf. |
| 10 | **Steine erschaffen**: verwandelt eigenes Qi in Spirit Stones auf einer Kachel (dort dauerhaft bessere Meditation). Gebäude **Magierturm**: zurückgestellt – kommt, wenn die Ressourcen ausgearbeitet werden. |

### Der Fürsorger – hilft, schützt, kümmert sich selbstlos

| Stufe | Wirkung |
|---|---|
| 1 | **Spendet mehr**: doppelt so oft (alle 5 statt 10 Minuten) und schon ab 25 % statt 50 % seines Qi. **Beschützt**: stellt sich bei einem Angriff zwischen Angreifer und Kinder/Verletzte seiner Familie. **Heilen**: heilt verletzte Menschen in seiner Nähe mit eigenem Qi – schwach, wird mit der Stufe stärker. |
| 10 | Gebäude **Heilhaus**: heilt alle Menschen (und Spieler) im Umkreis langsam. |

### Der Held – Mut, Tatkraft, für andere einstehen

| Stufe | Wirkung |
|---|---|
| 1 | **Stärker**: +50 % HP und Schaden. **Hilft allen**: kommt bei Alarm jedem angegriffenen Menschen in der Nähe zu Hilfe, nicht nur seiner Familie. |
| 3 | **Behütet Gebiet**: patrouilliert um die Langhäuser seiner Familie/Herrschaft. |
| 5 | **Ermutigt**: Menschen in seiner Nähe kämpfen stärker und fliehen nicht. |
| 10 | Gebäude **Wachturm**: Menschen im Umkreis wehren sich gemeinsam gegen jeden Angreifer (gemeinsamer Alarm). |

### Der Schöpfer – etwas Eigenes, Bleibendes erschaffen

**Ganz zurückgestellt bis zu den Ressourcen** – sein Kern hängt an Rohstoffen und Gegenständen.

| Stufe | Wirkung |
|---|---|
| 1 | kommt mit den Ressourcen |
| höher | **Felder anlegen** – **Weizen**, keine Kräuterfelder. **Werkzeuge** herstellen (braucht Inventar/Ressourcen). |
| 10 | Gebäude **Werkstatt**: stellt Gegenstände her. |

### Der Entdecker – Freiheit, neue Erfahrungen, eigene Wege

| Stufe | Wirkung |
|---|---|
| 1 | **Weiter sehen**: +2 Felder Wahrnehmung. **Weiter streifen**: Streifzüge auf Nahrungssuche doppelt so weit. **Einzelgänger**: muss nicht bei der Familie bleiben (kein Zusammenhalt), zieht allein umher und kehrt nur zum Kinderkriegen zurück. **Findet Qi-Orte**: merkt sich Kacheln mit Spirit Stones und Kräutern und führt seine Familie dorthin. |
| 3 | **Kartiert**: alle Menschen seiner Familie/Herrschaft finden Futter und Bauplatz schneller. |
| 5 | **Neues Land**: teilt sich seine Familie, führt er die neue Familie weit weg in unbesiedeltes Land. |
| 10 | Gebäude **Wegmarke** als **Knoten**: Wegmarken bilden ein Netz; zwischen **entdeckten** Wegmarken können sich **Spieler und NPCs** (Menschen seiner Familie/Herrschaft) **teleportieren**. |

Offen: was "entdeckt" heißt (z. B. einmal dort gewesen).

### Der Rebell – Regeln hinterfragen, Veränderung, Bestehendes aufbrechen

**Wird später nochmal angepasst.**

| Stufe | Wirkung |
|---|---|
| 1 | **Trennt sich von der Familie** (Details folgen). |
| höher | **Räuberbande**: seine Familie wird zu Räubern, die andere überfallen (auch Spieler). **Aufstand**: kann eine Familie aus einer Herrschaft befreien (kämpft gegen den Herrscher). |
| 10 | Gebäude **Versteck**: Lager außerhalb jeder Herrschaft; Familien dort sind frei und geschützt. |

Offen: Stufen für Räuberbande und Aufstand; Achtung – Räuber sind 2026-12-07 auf ~20.000 explodiert, Raub braucht eine Bremse.

### Der Liebende – Nähe, Leidenschaft, Schönheit, tiefe Verbindung

| Stufe | Wirkung |
|---|---|
| 1 | **Mehr Kinder**: halbe Wartezeit für Kinder (450 statt 900 s). **Begabte Kinder**: seine Kinder sind mit 1:20 statt 1:100 Qi-begabt. |
| 3 | **Paare ringsum**: Paare in seiner Nähe bekommen öfter Kinder. |
| 5 | **Schönheit**: Menschen in seiner Nähe meditieren ruhiger (Meditationsbonus). |
| 10 | Gebäude **Liebeshaus**: mehr Geburten in der ganzen Umgebung. |

### Der Jedermann – dazugehören, bodenständig, auf Augenhöhe

| Stufe | Wirkung |
|---|---|
| 1 | **Passt sich an**: wird von jeder Familie/Herrschaft ohne Kampf aufgenommen und fügt sich ein. **Genügsam**: wird später hungrig und hält länger ohne Nahrung durch. **Gibt dem Ärmsten**: spendet an den Menschen mit dem wenigsten Qi. |
| 3 | **Gemeinschaft**: Menschen in seiner Nähe teilen Nahrung und Qi untereinander, und Menschen sammeln sich um ihn. |
| 10 | Gebäude **Markt**: Handelsplatz (braucht Ressourcen/Inventar), auch für Spieler – kommt mit den Ressourcen. |

### Der Narr – Humor, Leichtigkeit, Perspektivwechsel

**Höhere Stufen und Gebäude später.**

| Stufe | Wirkung |
|---|---|
| 1 | **Spaßmacher**: Menschen in seiner Nähe werden langsamer hungrig (gute Laune). **Unberechenbar**: tut oft zufällige Dinge, wandert ziellos. **Perspektivwechsel**: Menschen in seiner Nähe bekommen +10 Prozentpunkte auf ihre Durchbruchchance. |
| höher | aufgeschoben |
| 10 | aufgeschoben |

### Der Unschuldige – Harmonie, Sicherheit, Optimismus

| Stufe | Wirkung |
|---|---|
| 1 | **Optimismus**: ein fehlgeschlagener Durchbruch kostet ihn kein Qi. |
| höher | **Tiere vertrauen ihm**: Hasen fliehen nicht vor ihm. |
| 10 | Gebäude **Tempel**: Menschen im Umkreis meditieren besser; Spieler können dort sicher rasten. |

Offen: ab welcher Stufe Tiere ihm vertrauen.

## Phase C – höhere Stufen ohne Gebäude (umgesetzt 16.12.2026)

Auren wie in Phase B im Umkreis `AURA_RADIUS` 4 (Tschebyschew), aus derselben Zellschleife; Werte in `Charakterzuege.cs`.

| Zug, Stufe | Umsetzung |
|---|---|
| Held 3 – behütet Gebiet | Im Leerlauf bricht er mit 5 % pro Tick zu einem zufälligen Langhaus seiner Herrschaft auf (ohne Herrschaft: zu dem seiner Familie), läuft die Etappe durch (bis 3 Felder, höchstens 120 s, der Zusammenhalt hält ihn dabei nicht zurück) und rastet dort (meditiert). Aktion `Patrouille`. Er hilft Angegriffenen aus 12 statt 8 Feldern. |
| Held 5 – ermutigt | Aura: Menschen in der Nähe machen ×1,25 Schaden und helfen jedem angegriffenen Menschen wie ein Held. „Fliehen nicht“ entfällt – Menschen fliehen ohnehin nie (Nutzer: so ersetzt). |
| Weiser 5 – Wissen weitergeben | Wer in seiner Aura erwacht, bekommt mit 50 % einen ruhigen Zug – Weiser, Unschuldiger oder Fürsorger, gleich verteilt (Nutzer: „vorerst ok“). |
| Weiser 10 – Begabung wecken | Alle 300 Spielsekunden mit 20 %: der begabteste Mensch in seiner Sicht, der nicht sammeln kann, wird Qi-begabt. Ohne Bibliothek. |
| Magier 5 – Zauberkampf | Greift aus 3 Feldern an (Alarm, Jagd, Herausforderung, Mitkämpfen) und bleibt dafür stehen; jeder Angriff über 1 Feld kostet 2 Qi, ohne Qi Nahkampf. |
| Magier 10 – Steine erschaffen | Alle 600 Spielsekunden, wenn sein Qi mindestens halb voll ist: 25 % seines Qi-Maximums → +1 Spirit Stone auf seiner Kachel (bis 5, nicht auf Wasser/Fels/Bauen). Schreibt `WorldTile` und den Terrain-Cache (`SteineAendern`). |
| Entdecker 3 – kartiert | Alle Menschen seiner Familie und seiner Herrschaft prüfen beim Streifzug 16 statt 8 Ziele und bei der Bauplatzsuche 32 statt 16 Kandidaten. |
| Entdecker 5 – neues Land | Teilt sich seine Familie, geht er mit der jüngeren Hälfte und wird ihr Gründer (ist er selbst der Gründer der alten Familie, bleibt er). Die neue Familie verlässt die Herrschaft (Nutzer) und zieht umher (Nutzer): 3 Etappen à 30–50 Felder, jeweils zum besten von 8 Wegpunkten (viel Gras, wenige Langhäuser im Umkreis 10), die Familie folgt ihm; danach (spätestens nach 900 s) sucht sie dort einen Bauplatz. Aktion `NeuesLand`. |
| Liebender 3 – Paare ringsum | Aura: Wartezeit für Kinder ×0,75. |
| Liebender 5 – Schönheit | Aura: Meditation ×1,25. |
| Jedermann 3 – Gemeinschaft | Aura (er selbst gehört dazu): reißt ein Mensch darunter Beute, essen die hungrigen Menschen unter der Aura in 8 Feldern mit (je 1/n wie im Rudel; Kräuter bleiben eine Mahlzeit für einen); Sammler darunter spenden doppelt so oft (300 statt 600 s). Nicht-Sammler seiner Familie/Herrschaft, die sonst wandern würden, sammeln sich um ihn (bis 3 Felder, aus höchstens 12; ein Jedermann einer anderen Familie nur, solange er im Zusammenhalt der eigenen liegt). Aktion `Versammeln`. |

Logzeile `Kultivierung Karte N` endet mit `hoehere stufen: patrouillen, fernangriffe, steine, geweckt, weitergegeben,
neues land, mitgegessen, versammelt` (seit letztem Log; `versammelt` zählt Ticks).

**Gemessen 16.12.2026** auf einer Kopie der Live-Welt (Wegwerf-Server, ~7.600 NPCs: ~3.800 Menschen auf Karte 2, ~3.700
Tiere auf Karte 1, Zeitraffer 1, 3 Kerne), alter und neuer Build abwechselnd je 8 min über denselben Daten: Tick
alt 719/736 ms, neu 734/725 ms – gleich innerhalb des Rauschens; `handeln` Karte 2 alt 345/372, neu 354/351 ms;
`laden_zuege` Karte 2 +3 ms (12,5 → 15,8 ms: neue Auren, Kartiert-Durchlauf, Takte). Im Betrieb pro Spielminute auf
Karte 2: einige Patrouillen, 2–12 ruhige Züge weitergegeben, ~800–1.400 Versammeln-Ticks, gelegentlich eine geweckte
Begabung (zwei Weise auf Stufe 10); Fernangriffe, Steine, neues Land und Mitessen kamen nicht vor (Kämpfe sind selten,
niemand ist Magier 10 oder Entdecker 5). Danach mit `publish.sh local` auf die Live-Welt gebracht (ohne Fehler).

## Später auszuarbeiten

- **Ressourcen**: Magierturm, Schöpfer (Weizenfelder, Werkzeuge, Werkstatt), Markt des Jedermann.
- **Rebell**: wird nochmal angepasst (Stufen, Bremse für Raub).
- **Narr**: höhere Stufen und Gebäude.
- **Gebäude allgemein**: alle Stufe-10-Gebäude brauchen ein Gebäudesystem (Tabelle, Platzierung, Wirkung im Umkreis).
- **Herrschaft**: neue Ebene über der Familie (Herrscher, Übernahme durch Kampf, Nachfolge).
- **Spieler-Klassen**: Wirkungen für Spieler übersetzen.
