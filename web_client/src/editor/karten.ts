// Karten: Liste, Wechsel (Abos pro Karte), Standardkarte, Löschen.
import { tables } from "@xianxia/gemeinsam/module_bindings";
import { loadWorld } from "@xianxia/gemeinsam/world";
import { standardMapId } from "./abfragen";
import { selectNpc, selectPlayer } from "./auswahl";
import { refreshInfoPanel, renderProfiles } from "./infoPanel";
import { centerOn, updateCanvasRand } from "./kamera";
import { clearError, reportError, setStatus } from "./meldungen";
import { refreshKartenPause, refreshSimulation } from "./simulation";
import { render } from "./zeichnen";
import { ed } from "./zustand";

let mapSubscription: { unsubscribe(): void } | null = null;

export function refreshMapList(): void {
  const select = document.getElementById("map-select") as HTMLSelectElement;
  select.innerHTML = "";
  const standard = standardMapId();
  const maps = Array.from(ed.connection!.db.worldMeta.iter()).sort((a, b) => a.mapId - b.mapId);
  for (const m of maps) {
    const opt = document.createElement("option");
    opt.value = String(m.mapId);
    opt.textContent = `${m.name} (#${m.mapId})${m.mapId === standard ? " – Standard" : ""}${m.pausiert ? " – pausiert" : ""}`;
    select.appendChild(opt);
  }
  if (ed.currentMapId !== null) select.value = String(ed.currentMapId);
  const loeschen = document.getElementById("delete-map-button") as HTMLButtonElement;
  loeschen.disabled = ed.currentMapId === null || ed.currentMapId === standard;
  loeschen.title = ed.currentMapId === standard ? "Die Standardkarte kann nicht gelöscht werden." : "";
}

export function subscribeMapList(): Promise<void> {
  return new Promise((resolve, reject) => {
    ed.connection!
      .subscriptionBuilder()
      .onApplied(() => {
        refreshMapList();
        refreshSimulation();
        resolve();
      })
      .onError((fehler) => reject(fehler.event ?? new Error("Subscription auf world_meta fehlgeschlagen")))
      .subscribe([tables.worldMeta, tables.standardMap, tables.npcProfil, tables.npcEinblick, tables.simUhr]);
  });
}

function subscribeEntities(mapId: number): Promise<void> {
  if (mapSubscription) {
    try {
      mapSubscription.unsubscribe();
    } catch {
      // schon beendet (z. B. nach einem Fehler) - nichts zu tun
    }
    mapSubscription = null;
  }
  return new Promise((resolve, reject) => {
    mapSubscription = ed.connection!
      .subscriptionBuilder()
      .onApplied(() => resolve())
      .onError((fehler) => reject(fehler.event ?? new Error("Subscription auf die Karte fehlgeschlagen")))
      .subscribe([
        tables.npc.where((row) => row.mapId.eq(mapId)),
        tables.player.where((row) => row.mapId.eq(mapId)),
        tables.oekoVerlauf.where((row) => row.mapId.eq(mapId)),
        tables.bau.where((row) => row.mapId.eq(mapId)),
        tables.kultivierung.where((row) => row.mapId.eq(mapId)),
        tables.lehen.where((row) => row.mapId.eq(mapId)),
      ]);
  });
}

export async function selectMap(mapId: number): Promise<void> {
  ed.currentMapId = mapId;
  refreshKartenPause();
  selectNpc(null);
  selectPlayer(null);
  ed.draggingNpcId = null;
  ed.draggingPlayerId = null;

  setStatus("Lade Karte...");
  try {
    ed.worldGrid = await loadWorld(ed.connection!, mapId);
    await subscribeEntities(mapId);
  } catch (exc) {
    setStatus(`Fehler: ${exc instanceof Error ? exc.message : String(exc)}`);
    return;
  }

  ed.canvas!.width = ed.worldGrid.breite * ed.scale;
  ed.canvas!.height = ed.worldGrid.hoehe * ed.scale;
  updateCanvasRand();
  centerOn(ed.worldGrid.breite / 2, ed.worldGrid.hoehe / 2);
  setStatus(`Karte geladen (${ed.worldGrid.breite}x${ed.worldGrid.hoehe}).`);
  refreshMapList();
  renderProfiles();
  refreshInfoPanel();
  render();
}

/** Die aktuelle Karte wurde (von diesem oder einem anderen Editor) gelöscht -> Standardkarte zeigen. */
export function karteVerschwunden(mapId: number): void {
  refreshMapList();
  if (mapId !== ed.currentMapId) return;
  const ziel = standardMapId() ?? Array.from(ed.connection!.db.worldMeta.iter())[0]?.mapId ?? null;
  if (ziel !== null) selectMap(ziel);
  else {
    ed.currentMapId = null;
    ed.worldGrid = null;
    setStatus("Keine Karte vorhanden.");
    render();
  }
}

export function bindMapControls(): void {
  document.getElementById("map-select")!.addEventListener("change", (e) => {
    const mapId = Number((e.target as HTMLSelectElement).value);
    if (!Number.isNaN(mapId)) selectMap(mapId);
  });

  document.getElementById("set-standard-button")!.addEventListener("click", async () => {
    if (ed.currentMapId === null) return;
    try {
      await ed.connection!.reducers.karteAlsStandardSetzen({ mapId: ed.currentMapId });
      setStatus(`Karte #${ed.currentMapId} ist jetzt Standard für neue Registrierungen.`);
      refreshMapList();
      clearError();
    } catch (exc) {
      reportError(exc);
    }
  });

  document.getElementById("delete-map-button")!.addEventListener("click", async () => {
    if (ed.currentMapId === null) return;
    const mapId = ed.currentMapId;
    const meta = ed.connection!.db.worldMeta.MapId.find(mapId);
    const name = meta ? `"${meta.name}" (#${mapId})` : `#${mapId}`;
    const ok = window.confirm(
      `Karte ${name} endgültig löschen?\n\nGelände und alle NPCs dieser Karte werden ` +
        `entfernt. Spieler auf der Karte werden auf die Standardkarte versetzt.`
    );
    if (!ok) return;
    const button = document.getElementById("delete-map-button") as HTMLButtonElement;
    button.disabled = true;
    setStatus(`Lösche Karte ${name}...`);
    try {
      await ed.connection!.reducers.karteLoeschen({ mapId });
      setStatus(`Karte ${name} gelöscht.`);
      clearError();
      karteVerschwunden(mapId);
    } catch (exc) {
      reportError(exc);
      refreshMapList();
    }
  });
}
