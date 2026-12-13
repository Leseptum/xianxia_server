// Kamera: Zoom, Verschieben, Zentrieren, freier Rand, Seitenleiste; Bildschirm -> Kachel/NPC/Spieler.
import type { Npc as NpcRow, Player as PlayerRow } from "@xianxia/gemeinsam/module_bindings/types";
import { clampScale } from "./bedienung";
import { naechsterPunkt } from "./editorInfo";
import { ed, scheduleRender } from "./zustand";

/** Zoomt so, dass der Kartenpunkt unter `anker` (Bildschirmkoordinaten) stehen bleibt. */
export function setScale(newScale: number, anker?: { clientX: number; clientY: number }): void {
  const neu = clampScale(newScale);
  if (neu === ed.scale || !ed.worldGrid || !ed.canvas || !ed.canvasWrap) {
    ed.scale = neu;
    return;
  }
  const rect = ed.canvasWrap.getBoundingClientRect();
  const ax = anker ? anker.clientX - rect.left : ed.canvasWrap.clientWidth / 2;
  const ay = anker ? anker.clientY - rect.top : ed.canvasWrap.clientHeight / 2;
  const weltX = (ed.canvasWrap.scrollLeft + ax - ed.canvas.offsetLeft) / ed.scale;
  const weltY = (ed.canvasWrap.scrollTop + ay - ed.canvas.offsetTop) / ed.scale;

  ed.scale = neu;
  ed.canvas.width = ed.worldGrid.breite * ed.scale;
  ed.canvas.height = ed.worldGrid.hoehe * ed.scale;
  ed.canvasWrap.scrollLeft = weltX * ed.scale - ax + ed.canvas.offsetLeft;
  ed.canvasWrap.scrollTop = weltY * ed.scale - ay + ed.canvas.offsetTop;
  scheduleRender(); // höchstens einmal pro Frame zeichnen, auch wenn viele Rad-Ereignisse kommen
}

export function centerOn(x: number, y: number): void {
  if (!ed.canvasWrap || !ed.canvas) return;
  ed.canvasWrap.scrollLeft = (x + 0.5) * ed.scale + ed.canvas.offsetLeft - ed.canvasWrap.clientWidth / 2;
  ed.canvasWrap.scrollTop = (y + 0.5) * ed.scale + ed.canvas.offsetTop - ed.canvasWrap.clientHeight / 2;
}

/**
 * Freier Rand um die Karte: je eine halbe Fensterbreite/-höhe, damit sich jeder Kartenpunkt -
 * auch Ecken und Ränder - in die Mitte schieben lässt, statt am Fensterrand zu kleben.
 * Hält den sichtbaren Ausschnitt fest, wenn sich der Rand (Fenstergröße) ändert.
 */
export function updateCanvasRand(): void {
  if (!ed.canvas || !ed.canvasWrap) return;
  const randX = Math.round(ed.canvasWrap.clientWidth / 2);
  const randY = Math.round(ed.canvasWrap.clientHeight / 2);
  const dx = randX - ed.canvas.offsetLeft;
  const dy = randY - ed.canvas.offsetTop;
  if (dx === 0 && dy === 0) return;
  ed.canvas.style.margin = `${randY}px ${randX}px`;
  ed.canvasWrap.scrollLeft += dx;
  ed.canvasWrap.scrollTop += dy;
}

const PANEL_ZU_KEY = "editor.panelZu";

/** Klappt die Seitenleiste ein/aus; der Kartenpunkt in der Mitte des Ausschnitts bleibt in der Mitte. */
function setPanelZu(zu: boolean): void {
  let mitte: { x: number; y: number } | null = null;
  if (ed.canvas && ed.canvasWrap && ed.worldGrid) {
    mitte = {
      x: (ed.canvasWrap.scrollLeft + ed.canvasWrap.clientWidth / 2 - ed.canvas.offsetLeft) / ed.scale - 0.5,
      y: (ed.canvasWrap.scrollTop + ed.canvasWrap.clientHeight / 2 - ed.canvas.offsetTop) / ed.scale - 0.5,
    };
  }
  document.getElementById("editor-screen")!.classList.toggle("panel-zu", zu);
  const knopf = document.getElementById("panel-toggle")!;
  knopf.textContent = zu ? "‹" : "›";
  knopf.title = zu ? "Seitenleiste ausklappen (Taste S)" : "Seitenleiste einklappen (Taste S)";
  knopf.setAttribute("aria-expanded", String(!zu));
  try {
    localStorage.setItem(PANEL_ZU_KEY, zu ? "1" : "0");
  } catch {
    // Speicher gesperrt (privater Modus) - dann eben nur für diese Sitzung
  }
  updateCanvasRand();
  if (mitte) centerOn(mitte.x, mitte.y);
}

export function bindPanelToggle(): void {
  let zu = false;
  try {
    zu = localStorage.getItem(PANEL_ZU_KEY) === "1";
  } catch {
    // s. o.
  }
  setPanelZu(zu);
  const screen = document.getElementById("editor-screen")!;
  document.getElementById("panel-toggle")!.addEventListener("click", () =>
    setPanelZu(!screen.classList.contains("panel-zu"))
  );
  // Taste S klappt um - nicht beim Tippen in Eingabefeldern.
  window.addEventListener("keydown", (e) => {
    if (e.key.toLowerCase() !== "s" || e.repeat || e.ctrlKey || e.metaKey || e.altKey) return;
    const ziel = e.target as HTMLElement | null;
    if (ziel && (ziel.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(ziel.tagName))) return;
    e.preventDefault();
    setPanelZu(!screen.classList.contains("panel-zu"));
  });
}

function eventToWorld(e: { clientX: number; clientY: number }): { wx: number; wy: number } {
  const rect = ed.canvas!.getBoundingClientRect();
  return { wx: (e.clientX - rect.left) / ed.scale, wy: (e.clientY - rect.top) / ed.scale };
}

export function tileFromEvent(e: { clientX: number; clientY: number }): { x: number; y: number } | null {
  const { wx, wy } = eventToWorld(e);
  const x = Math.floor(wx);
  const y = Math.floor(wy);
  if (x < 0 || y < 0 || x >= ed.worldGrid!.breite || y >= ed.worldGrid!.hoehe) return null;
  return { x, y };
}

// Fangradius: mindestens die eigene Kachel, bei kleinem Zoom einige Pixel mehr, damit man
// die 4-px-Punkte überhaupt trifft.
function pickRadius(): number {
  return Math.max(0.75, 7 / ed.scale);
}

export function pickNpc(e: { clientX: number; clientY: number }): NpcRow | undefined {
  if (ed.currentMapId === null) return undefined;
  const { wx, wy } = eventToWorld(e);
  const npcs = Array.from(ed.connection!.db.npc.iter()).filter((n) => n.mapId === ed.currentMapId);
  const i = naechsterPunkt(npcs.map((n) => ({ x: n.posX + 0.5, y: n.posY + 0.5 })), wx, wy, pickRadius());
  return i >= 0 ? npcs[i] : undefined;
}

export function pickPlayer(e: { clientX: number; clientY: number }): PlayerRow | undefined {
  if (ed.currentMapId === null) return undefined;
  const { wx, wy } = eventToWorld(e);
  const players = Array.from(ed.connection!.db.player.iter()).filter((p) => p.mapId === ed.currentMapId);
  const i = naechsterPunkt(
    players.map((p) => ({ x: Math.floor(p.posX) + 0.5, y: Math.floor(p.posY) + 0.5 })),
    wx,
    wy,
    pickRadius()
  );
  return i >= 0 ? players[i] : undefined;
}
