// Maus auf der Karte: Werkzeug-Aktionen (Malen, NPCs setzen/ziehen, Spieler ziehen), Rechts-Ziehen, Rad-Zoom.
import { BIOM } from "@xianxia/gemeinsam/world";
import { findNpcAt } from "./abfragen";
import { selectNpc, selectPlayer, setFollow } from "./auswahl";
import { anzahlBegrenzen, zoomStufen } from "./bedienung";
import { updateHover } from "./hover";
import { pickNpc, pickPlayer, setScale, tileFromEvent } from "./kamera";
import { clearError, reportError } from "./meldungen";
import { ed, scheduleRender } from "./zustand";

const rad = { rest: 0 }; // Mausrad-Rest für zoomStufen (Trackpads)

async function paintTerrain(tile: { x: number; y: number }): Promise<void> {
  if (ed.currentMapId === null) return;
  try {
    await ed.connection!.reducers.editTile({
      mapId: ed.currentMapId,
      x: tile.x,
      y: tile.y,
      boden: ed.brush.boden,
      kraeuterMenge: ed.brush.kraeuter,
      spiritStones: ed.brush.spiritStones,
      holz: ed.brush.holz,
      erz: ed.brush.erz,
    });
    const biom = ed.worldGrid!.getBiom(tile.x, tile.y) ?? BIOM.EBENE; // bleibt beim Malen unverändert
    ed.worldGrid!.setTile(tile.x, tile.y, { biom, ...ed.brush });
    scheduleRender();
    clearError();
  } catch (exc) {
    reportError(exc);
  }
}

function handleInfoPointer(e: MouseEvent): void {
  const npc = pickNpc(e);
  const player = pickPlayer(e);
  // Wie beim Hover: liegt ein Spieler im Fangradius, gewinnt er.
  if (player) {
    selectPlayer(player.playerId);
  } else if (npc) {
    selectNpc(npc.npcId);
  } else {
    selectNpc(null);
    selectPlayer(null);
  }
}

function handleNpcPointer(tile: { x: number; y: number }, e: MouseEvent, firstPress: boolean): void {
  if (ed.currentMapId === null) return;
  if (ed.draggingNpcId !== null) {
    if (findNpcAt(tile.x, tile.y)?.npcId === ed.draggingNpcId) return;
    ed.connection!.reducers
      .npcVerschieben({ npcId: ed.draggingNpcId, x: tile.x, y: tile.y })
      .then(clearError)
      .catch(reportError);
    return;
  }
  if (!firstPress) return; // Ziehen ohne gegriffenen NPC platziert keine NPC-Spur

  const existing = pickNpc(e);
  if (existing) {
    selectNpc(existing.npcId);
    ed.draggingNpcId = existing.npcId;
    return;
  }

  const anzahl = npcAnzahl();
  const erstellt =
    anzahl > 1
      ? ed.connection!.reducers.npcGruppeErstellen({ mapId: ed.currentMapId, art: ed.npcBrush.art, x: tile.x, y: tile.y, anzahl })
      : ed.connection!.reducers.npcErstellen({
          mapId: ed.currentMapId,
          art: ed.npcBrush.art,
          x: tile.x,
          y: tile.y,
        });
  erstellt.then(clearError).catch(reportError);
}

/** Wert aus dem Anzahl-Feld im NPC-Tab, begrenzt auf 1..12 (wie NpcGruppeErstellen). */
function npcAnzahl(): number {
  const wert = Number((document.getElementById("npc-anzahl-input") as HTMLInputElement | null)?.value ?? 1);
  return anzahlBegrenzen(wert);
}

function handlePlayerPointer(tile: { x: number; y: number }, e: MouseEvent, firstPress: boolean): void {
  if (ed.draggingPlayerId !== null) {
    ed.connection!.reducers
      .spielerVerschieben({ playerId: ed.draggingPlayerId, x: tile.x, y: tile.y })
      .then(clearError)
      .catch(reportError);
    return;
  }
  if (!firstPress) return;

  const existing = pickPlayer(e);
  if (existing) {
    selectPlayer(existing.playerId);
    ed.draggingPlayerId = existing.playerId;
  }
  // Klick auf leere Kachel im Spieler-Werkzeug tut nichts - Spieler entstehen nur über Register.
}

function handlePointerAt(e: MouseEvent, firstPress: boolean): void {
  const tile = tileFromEvent(e);
  if (!tile) return;
  if (ed.lastPaintedTile && ed.lastPaintedTile.x === tile.x && ed.lastPaintedTile.y === tile.y) return;
  ed.lastPaintedTile = tile;

  if (ed.currentTool === "info") {
    if (firstPress) handleInfoPointer(e);
  } else if (ed.currentTool === "terrain") paintTerrain(tile);
  else if (ed.currentTool === "npc") handleNpcPointer(tile, e, firstPress);
  else handlePlayerPointer(tile, e, firstPress);
}

export function bindCanvasEvents(): void {
  ed.canvas!.addEventListener("contextmenu", (e) => e.preventDefault());

  ed.canvas!.addEventListener("mousedown", (e) => {
    if (e.button === 2) {
      // Rechte Maustaste gedrückt halten: Kamera greifen und ziehen.
      e.preventDefault();
      ed.panning = {
        startX: e.clientX,
        startY: e.clientY,
        scrollLeft: ed.canvasWrap!.scrollLeft,
        scrollTop: ed.canvasWrap!.scrollTop,
      };
      setFollow(false);
      ed.canvasWrap!.classList.add("panning");
      updateHover();
      return;
    }
    if (e.button !== 0) return;
    ed.painting = true;
    ed.lastPaintedTile = null;
    handlePointerAt(e, true);
  });

  window.addEventListener("mouseup", (e) => {
    if (e.button === 2) {
      if (ed.panning) {
        ed.panning = null;
        ed.canvasWrap!.classList.remove("panning");
        updateHover();
      }
      return;
    }
    ed.painting = false;
    ed.lastPaintedTile = null;
    ed.draggingNpcId = null;
    ed.draggingPlayerId = null;
  });

  window.addEventListener("mousemove", (e) => {
    if (!ed.panning) return;
    ed.canvasWrap!.scrollLeft = ed.panning.scrollLeft - (e.clientX - ed.panning.startX);
    ed.canvasWrap!.scrollTop = ed.panning.scrollTop - (e.clientY - ed.panning.startY);
  });

  ed.canvas!.addEventListener("mousemove", (e) => {
    ed.lastMouse = { clientX: e.clientX, clientY: e.clientY };
    if (ed.panning) return;
    updateHover();
    if (ed.painting) handlePointerAt(e, false);
  });

  ed.canvas!.addEventListener("mouseleave", () => {
    ed.lastMouse = null;
    updateHover();
  });

  // Auf dem ganzen Kartenbereich (auch dem freien Rand um die Karte, updateCanvasRand) - nur auf dem Canvas
  // scrollte das Rad über dem Rand die Ansicht, statt zu zoomen. Seitliches Scrollen bleibt Scrollen.
  ed.canvasWrap!.addEventListener(
    "wheel",
    (e) => {
      if (e.deltaY === 0) return;
      e.preventDefault();
      const stufen = zoomStufen(rad, e.deltaY, e.deltaMode);
      if (stufen !== 0) setScale(ed.scale + stufen, e);
    },
    { passive: false }
  );
}
