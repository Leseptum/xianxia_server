# Xianxia MMORPG

Ein 2D Multiplayer-RPG im Xianxia/Kultivierungs-Stil.

## Tech Stack

- **Backend:** SpacetimeDB (C# Modul, `spacetimedb/`)
- **Spielclient:** `client/` — Phaser 3 + TypeScript (Vite, offizielles `spacetimedb`-SDK), Ansicht von oben (Norden = oben, quadratische Kacheln), siehe `client/README.md`. Ein Godot-Client ist nicht (mehr) geplant.
- **Testclient & Karteneditor:** `web_client/` — älterer TypeScript-Testclient (Top-Down, ohne Phaser) zum schnellen Ausprobieren der Reducer/Tabellen, plus der Karteneditor `web_client/editor.html`, siehe `web_client/README.md`.
- **Welt:** 256×256 Tilemap, prozedural generiert (fBm-Noise, Flüsse, Seen), 8 Biome

## Features

- Multiplayer über SpacetimeDB — Positions-Updates laufen live über WebSocket-Subscriptions (offizielles SDK, kein Polling), im Spielclient mit Interpolation zwischen den Updates
- Weltkarte von oben (Phaser-Tilemap, aufrechte Figuren nach Tiefe sortiert), Kamera folgt dem Spieler, Zoom per Mausrad
- Prozedural generierte Welt: Biome (Wasser, Strand, Ebene, Wald, Berg, Schnee, Wüste, Sumpf) aus dem Generator, dazu pro Kachel ein Boden (Wasser, Sand, Gras, Waldboden, Fels, Schnee, Schlamm, Erde sowie die Baue/Langhäuser der NPCs), der Begehbarkeit und Ressourcen bestimmt
- Qi-Kultivierungssystem mit Sammelbegabung und Durchbruch-Mechanik (für Spieler und NPC-Menschen)
- Login & Registrierung mit SHA256-Passwort-Hashing
- NPC-Ökologie: Hasen, Wölfe und Menschen-Familien mit Hunger, Jagd, Bauen/Langhäusern und Fortpflanzung, per Server-Tick mit Zeitraffer; Menschen kultivieren, spenden Qi und erwachen mit einem Charakterzug. NPCs sind angreifbar und wehren sich (HP-basiert, kein Loot bisher)
- Mehrere Karten parallel, Karteneditor (`web_client/editor.html`): neue Karten aus der Generator-Vorschau, Boden/Ressourcen malen, NPCs setzen und beobachten, Spieler verschieben, Simulation pausieren/beschleunigen

## Geplant

- Fraktionen & Sekten
- Geistbestien (Spirit Beasts)
- Alchemie-System
- PvP-Modi
- Spirit Crystal Wirtschaft
- OAuth Login (Discord / Google)

## Setup

### Voraussetzungen

- .NET SDK 8.0
- SpacetimeDB CLI (Modul nutzt `SpacetimeDB.Runtime` 2.3.x; getestete CLI-Version 2.7.0)
- Node.js 22+ (für `client/` und `web_client/`, jeweils Vite + `spacetimedb`-SDK)
- Linux (getestet unter Ubuntu 24.04 / WSL2)

### Als Dienst (empfohlen)

SpacetimeDB-Server, Spielclient (Port 5173) und Karteneditor (Port 5174) laufen als
systemd-User-Dienste, starten mit dem System und loggen ins Journal:

```bash
scripts/service.sh install && scripts/service.sh start   # einmalig
scripts/service.sh status | restart | logs [spacetime|client|editor] [-f]
scripts/publish.sh local                                 # Modul veröffentlichen
```

Details: `scripts/systemd/README.md`.

### Server starten (manuell)

```bash
spacetime start
scripts/publish.sh local
```

### Spielclient starten

```bash
cd client
npm install
npm run dev
```

Details und Steuerung siehe `client/README.md`; Testclient und Karteneditor siehe `web_client/README.md`.

## Lizenz

Privat – alle Rechte vorbehalten.
