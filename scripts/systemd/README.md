# Xianxia als Dienst (systemd, ohne root)

Drei systemd-**User**-Dienste, zusammengefasst unter `xianxia.target`. Sie ersetzen das
manuelle Starten im `screen`:

| Dienst | Was | Port | Arbeitsverzeichnis |
|---|---|---|---|
| `xianxia-spacetime` | `spacetime start` mit der lokalen Datenbank (`~/.local/share/spacetime/data`) | 3000 | Repo |
| `xianxia-client` | Spielclient, Vite (`client/`) | 5173 | `client/` |
| `xianxia-editor` | Testclient + Karteneditor, Vite (`web_client/`) | 5174 | `web_client/` |

Aufrufe im Browser: `http://<host>:5173/` (Spiel), `http://<host>:5174/editor.html` (Editor),
`http://<host>:5174/` (Testclient). Die Clients verbinden sich selbst mit `ws://<host>:3000`.

Die Dienste starten mit dem System (Linger ist an), starten nach einem Absturz nach 5 s neu
und schreiben ins systemd-Journal.

## Bedienung

Alles über `scripts/service.sh` (Kurznamen `spacetime`, `client`, `editor`; ohne Namen: alle):

```bash
scripts/service.sh status                 # Zustand aller Dienste
scripts/service.sh restart                # alle neu starten
scripts/service.sh restart client         # nur den Spielclient
scripts/service.sh stop / start [name]
scripts/service.sh logs                   # Logs aller Dienste
scripts/service.sh logs spacetime -f      # live mitlesen
scripts/service.sh logs client --since "1 hour ago"
scripts/service.sh logs -p warning        # nur Warnungen/Fehler
scripts/service.sh disable editor         # Editor beim nächsten Start weglassen (enable = wieder an)
```

`logs` reicht alle weiteren Optionen an `journalctl` durch (`-f`, `--since`, `--until`, `-n 200`,
`-g <Regex>`, `-p err`, `-o cat` …). Direkt geht auch
`journalctl --user -u xianxia-spacetime -f` bzw. `systemctl --user status xianxia-client`.

Das Modul wird weiterhin separat veröffentlicht – der Server-Dienst muss dafür laufen:

```bash
scripts/publish.sh local
```

## Logging

- **Prozess-Ausgabe** (SpacetimeDB-Server, Vite) → systemd-Journal, je Dienst mit eigenem
  Kennzeichen (`SyslogIdentifier` = Dienstname). Das Journal liegt persistent unter
  `/var/log/journal` und wird von journald rotiert (Größe/Alter: `/etc/systemd/journald.conf`).
  Farbcodes sind über `NO_COLOR`/`FORCE_COLOR` in der Konfiguration abgeschaltet.
- **Modul-Logs** (alles, was die Reducer mit `Log.Info` schreiben: Ökologie, NpcTick-Dauer,
  Karten anlegen/löschen) stehen *nicht* im Journal, sondern wie bisher bei SpacetimeDB:
  `spacetime logs -s local xianxia -f` bzw. die Tagesdateien unter
  `~/.local/share/spacetime/data/replicas/*/module_logs/` – die liest auch
  `scripts/oeko_log.py`, `scripts/tick_dauer.sh` nutzt `spacetime logs`.

## Konfiguration

`~/.config/xianxia/dienst.env` (legt `install` einmal an, danach wird sie nicht mehr
überschrieben):

| Variable | Standard | Bedeutung |
|---|---|---|
| `PATH` | nvm-Node-Verzeichnis + System | systemd kennt die nvm-Shell nicht; nach einem Node-Update anpassen |
| `SPACETIME_LISTEN` | `0.0.0.0:3000` | Adresse des SpacetimeDB-Servers |
| `CLIENT_MODUS` / `EDITOR_MODUS` | `dev` | `dev` = Vite mit Hot Reload; `preview` = beim Start `npm run build`, dann `dist/` ausliefern (schneller im Browser, Codeänderungen erst nach `restart`) |
| `CLIENT_PORT` / `EDITOR_PORT` | `5173` / `5174` | Vite-Ports (`--strictPort`: belegter Port = Fehler statt Ausweichen) |

Nach Änderungen: `scripts/service.sh restart`.

## Einrichten, Ändern, Entfernen

```bash
scripts/service.sh install     # Units erzeugen und aktivieren (danach: start)
scripts/service.sh linger      # mit dem System starten, auch ohne Anmeldung
scripts/service.sh uninstall   # stoppen, deaktivieren, Units entfernen (Konfig und Daten bleiben)
```

Die Units werden aus den Vorlagen in diesem Ordner erzeugt (`*.service.in`, `xianxia.target`;
`@REPO@` und `@SPACETIME@` ersetzt `install` durch die echten Pfade) und landen in
`~/.config/systemd/user/`. Nach Änderungen an den Vorlagen oder wenn das Repo umzieht:
`scripts/service.sh install` erneut ausführen, dann `restart`. `vite_dienst.sh` startet Vite
im jeweiligen Modus.

`linger` braucht auf manchen Systemen root – dann gibt es den passenden
`sudo loginctl enable-linger <user>`-Befehl aus. Ohne Linger laufen die Dienste nur, solange
der Benutzer angemeldet ist.

## Stolperfallen

- **Nicht zusätzlich im `screen` starten**: dieselben Ports – der zweite Start bricht ab
  (`--non-interactive`/`--strictPort`). Vorher `scripts/service.sh stop`.
- **`npm install`** im Repo-Root ist Voraussetzung (npm-Workspace, Vite liegt in `node_modules/`
  der Wurzel); fehlt es, bricht der Dienst mit einem Hinweis im Log ab.
- **Stoppen von SpacetimeDB** wartet bis zu 60 s auf sauberes Herunterfahren, dann wird hart
  beendet.
- Isolierte Test-Server (Port 3010 usw., siehe `CLAUDE.md`) sind von den Diensten unabhängig.
