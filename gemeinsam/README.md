# @xianxia/gemeinsam

Gemeinsamer Code der beiden Clients `client/` (Phaser-Spielclient) und `web_client/`
(Testclient + Karteneditor), als Paket eines npm-Workspace (`package.json` im Repo-Root).
Kein Build-Schritt: Vite und Vitest der Clients übersetzen die TypeScript-Quellen direkt.

| Modul | Inhalt |
|---|---|
| `module_bindings/` | vom CLI erzeugte Bindings (`spacetime generate`, nie von Hand ändern) |
| `server.ts` | Server-URI/Datenbank aus der Seiten-URL (`?server=`, `?db=`), Schrittintervall |
| `connection.ts` | `DbConnection` aufbauen, Identity/Token in `sessionStorage` |
| `world.ts` | `Biom`/`Boden`-Spiegel, `WorldGrid` (Kacheln + Minimap), `loadWorld` |
| `npc.ts` | NPC-Arten, Farben, Charakterzug-Namen, `kannSammeln`, `lebensdauerMitStufe` |
| `sha256.ts` | SHA-256 in reinem JS (Web Crypto braucht einen sicheren Kontext) |
| `kartengenerator.ts` | Kartengenerator, 1:1 mit `kern/Welt/Kartengenerator.cs` (ohne Importe, auch für Node-Skripte) |
| `importe.ts` | nur für die Architekturtests der drei Pakete (liest Importe, findet Zyklen; Node) |

Import in den Clients: `import { loadWorld } from "@xianxia/gemeinsam/world";`.

Regeln (geprüft in `src/architektur.test.ts`): kein Import aus `client/` oder `web_client/`,
kein Phaser, keine Zyklen; `kartengenerator.ts` bleibt ohne Importe.

```bash
npm test            # in gemeinsam/ oder im Repo-Root für alle Pakete
npm run typecheck
```
