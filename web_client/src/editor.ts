// Karteneditor (editor.html): Einstieg - Login per Editor-Passwort, Start, Zeilen-Callbacks.
// Module unter src/editor/, Abhängigkeiten nur nach unten (geprüft in src/architektur.test.ts):
//   editor.ts -> neueKarte -> karten -> auswahl -> infoPanel -> infoHtml -> abfragen -> zustand
//   werkzeuge, zeiger -> kamera, hover, auswahl;  zeichnen -> hover -> kamera, herrschaften
//   herrschaften -> herrschaftsKarte (rein)
//   simulation, meldungen, konstanten, bedienung (rein), editorInfo (rein), kartenVorschau (rein), herrschaftsKarte (rein)
// scheduleRender (zustand.ts) ruft den hier angemeldeten Zeichner (zeichnen.ts/render).
import { connect } from "@xianxia/gemeinsam/connection";
import { tables } from "@xianxia/gemeinsam/module_bindings";
import { sha256Hex } from "@xianxia/gemeinsam/sha256";
import { ownEinblick, ownSessionAuthorized } from "./editor/abfragen";
import { bindSelectionButtons, selectNpc, selectPlayer, updateNpcPanel, updatePlayerPanel } from "./editor/auswahl";
import { bindInfoPanel, refreshAuswahl, renderProfiles } from "./editor/infoPanel";
import { bindPanelToggle, updateCanvasRand } from "./editor/kamera";
import { bindMapControls, karteVerschwunden, refreshMapList, selectMap, subscribeMapList } from "./editor/karten";
import { reportError, setLoginStatus, setStatus } from "./editor/meldungen";
import { bindKartenVorschau } from "./editor/neueKarte";
import { bindSimulationControls, refreshKartenPause, refreshSimulation } from "./editor/simulation";
import { herrschaftenVeraltet } from "./editor/herrschaften";
import { bindAnsichtControls, bindResourceInputs, bindToolTabs, bindZoomControls, buildNpcPalette, buildPalette } from "./editor/werkzeuge";
import { render } from "./editor/zeichnen";
import { bindCanvasEvents } from "./editor/zeiger";
import { ed, scheduleRender, zeichnerSetzen } from "./editor/zustand";

async function startEditor(): Promise<void> {
  document.getElementById("login-screen")!.classList.add("hidden");
  document.getElementById("editor-screen")!.classList.remove("hidden");

  ed.canvas = document.getElementById("editor-canvas") as HTMLCanvasElement;
  ed.canvasWrap = document.getElementById("editor-canvas-wrap");
  ed.ctx = ed.canvas.getContext("2d")!;

  buildPalette();
  bindResourceInputs();
  buildNpcPalette();
  bindToolTabs();
  bindZoomControls();
  bindAnsichtControls();
  bindCanvasEvents();
  window.addEventListener("resize", updateCanvasRand);
  bindPanelToggle();
  bindMapControls();
  bindKartenVorschau();
  bindSimulationControls();
  bindSelectionButtons();
  bindInfoPanel();

  try {
    await subscribeMapList();
  } catch (exc) {
    setStatus(`Fehler: ${exc instanceof Error ? exc.message : String(exc)}`);
    return;
  }
  // Profile spiegeln die gerade publizierten NPC_VERHALTEN-Konstanten.
  ed.connection!.reducers.npcProfileAbgleichen({}).catch(reportError);
  // Eine Beobachtung aus einer früheren Sitzung dieser Identity beenden.
  if (ownEinblick()) ed.connection!.reducers.npcBeobachten({ npcId: 0n }).catch(reportError);

  const firstMap = Array.from(ed.connection!.db.worldMeta.iter()).sort((a, b) => a.mapId - b.mapId)[0];
  if (!firstMap) {
    setStatus("Keine Karte vorhanden.");
    return;
  }
  await selectMap(firstMap.mapId);
}

async function attemptUnlock(): Promise<void> {
  const passwordInput = document.getElementById("editor-password-input") as HTMLInputElement;
  const unlockButton = document.getElementById("editor-unlock-button") as HTMLButtonElement;
  const password = passwordInput.value;
  if (!password) return;

  unlockButton.disabled = true;
  setLoginStatus("Prüfe Passwort...", false);
  try {
    const passwordHash = sha256Hex(password);
    await ed.connection!.reducers.editorLogin({ passwordHash });
    if (ownSessionAuthorized()) {
      await startEditor();
    } else {
      setLoginStatus("Falsches Passwort.", true);
    }
  } catch (exc) {
    setLoginStatus(exc instanceof Error ? exc.message : String(exc), true);
  } finally {
    unlockButton.disabled = false;
  }
}

function boot(): void {
  ed.connection = connect(
    (conn) => {
      ed.connection = conn;

      conn.db.worldMeta.onInsert(() => refreshMapList());
      conn.db.worldMeta.onUpdate(() => {
        refreshMapList();
        refreshKartenPause();
      });
      conn.db.worldMeta.onDelete((_ctx, row) => karteVerschwunden(row.mapId));
      conn.db.standardMap.onInsert(() => refreshMapList());
      conn.db.standardMap.onUpdate(() => refreshMapList());
      // Jeder NpcTick schreibt die Uhr (Tick-Zähler) - nur eine Textzeile, billig.
      conn.db.simUhr.onInsert(() => refreshSimulation());
      conn.db.simUhr.onUpdate(() => refreshSimulation());

      // Gelände ändert sich auch ohne Editor (Kräuterfraß, Veröden, Erholung, Nachwachsen):
      // Kachel ins Raster übernehmen, Minimap-Pixel neu, einmal pro Frame neu zeichnen.
      conn.db.worldTile.onUpdate((_ctx, _old, row) => {
        if (!ed.worldGrid || row.mapId !== ed.currentMapId) return;
        ed.worldGrid.setTile(row.x, row.y, {
          biom: row.biomTyp,
          boden: row.boden,
          kraeuter: row.kraeuterMenge,
          spiritStones: row.spiritStones,
          holz: row.holz,
          erz: row.erz,
        });
        scheduleRender();
      });

      const herrschaftGeaendert = () => {
        herrschaftenVeraltet();
        scheduleRender();
      };
      conn.db.bau.onInsert(herrschaftGeaendert);
      conn.db.bau.onDelete(herrschaftGeaendert);
      conn.db.lehen.onInsert(herrschaftGeaendert);
      conn.db.lehen.onUpdate(herrschaftGeaendert);
      conn.db.lehen.onDelete(herrschaftGeaendert);
      conn.db.kultivierung.onInsert(() => scheduleRender());
      conn.db.kultivierung.onUpdate(() => scheduleRender());
      conn.db.npc.onInsert(() => scheduleRender());
      conn.db.npc.onUpdate((_ctx, _old, row) => {
        scheduleRender();
        if (row.npcId === ed.selectedNpcId) updateNpcPanel();
      });
      conn.db.npc.onDelete((_ctx, row) => {
        scheduleRender();
        if (row.npcId === ed.selectedNpcId) {
          ed.draggingNpcId = null;
          selectNpc(null);
        }
      });

      conn.db.player.onInsert(() => scheduleRender());
      conn.db.player.onUpdate((_ctx, _old, row) => {
        scheduleRender();
        if (row.playerId === ed.selectedPlayerId) updatePlayerPanel();
      });
      conn.db.player.onDelete((_ctx, row) => {
        scheduleRender();
        if (row.playerId === ed.selectedPlayerId) {
          ed.draggingPlayerId = null;
          selectPlayer(null);
        }
      });

      // Einblick: kommt einmal pro NpcTick für den beobachteten NPC.
      const einblickGeaendert = () => {
        refreshAuswahl();
        scheduleRender();
      };
      conn.db.npcEinblick.onInsert(einblickGeaendert);
      conn.db.npcEinblick.onUpdate(einblickGeaendert);
      conn.db.npcProfil.onInsert(() => renderProfiles());
      conn.db.npcProfil.onUpdate(() => renderProfiles());

      conn
        .subscriptionBuilder()
        .onApplied(() => {
          // Same tab/Identity already unlocked the editor earlier this session - skip the prompt.
          if (ownSessionAuthorized()) {
            startEditor();
            return;
          }
          document.getElementById("login-form")!.addEventListener("submit", (e) => {
            e.preventDefault();
            attemptUnlock();
          });
        })
        .onError((fehler) => {
          setLoginStatus(
            `Konnte nicht mit dem Server synchronisieren: ${fehler.event?.message ?? "unbekannter Fehler"}`,
            true
          );
        })
        .subscribe([tables.editorSession]);
    },
    (error) => setLoginStatus(error.message || String(error), true)
  );
}

zeichnerSetzen(render);

boot();
