// Zustand des Karteneditors: eine Verbindung, eine gewählte Karte, eine Auswahl, ein Zoom - ein Objekt
// `ed`, das alle Editor-Module lesen und schreiben (vorher Modulvariablen in editor.ts). Hängt von keinem
// anderen Editor-Modul ab; die Module darüber siehe editor.ts.
import type { DbConnection } from "@xianxia/gemeinsam/module_bindings";
import { BODEN, type Tile, type WorldGrid } from "@xianxia/gemeinsam/world";

/** Terrain-Pinsel: Boden + Ressourcen. Das Biom malt der Editor nicht (Generatorwert). */
export type Pinsel = Omit<Tile, "biom">;

export type Tool = "info" | "terrain" | "npc" | "player";
export const TOOLS: Tool[] = ["info", "terrain", "npc", "player"];

/** Linien von jedem Tier zum Bau seiner Gruppe: nur Wölfe (Standard), nur Menschen, alle oder aus. */
export type BauLinien = "woelfe" | "menschen" | "alle" | "aus";

export const ed = {
  connection: null as DbConnection | null,

  scale: 4, // pixel/Kachel, per Zoom verstellbar (siehe setScale in kamera.ts)
  brush: { boden: BODEN.GRAS, kraeuter: 0, spiritStones: 0, holz: 0, erz: 0 } as Pinsel,
  npcBrush: { art: 0 },

  currentMapId: null as number | null,
  currentTool: "info" as Tool,
  selectedNpcId: null as bigint | null,
  selectedPlayerId: null as bigint | null,
  draggingNpcId: null as bigint | null,
  draggingPlayerId: null as bigint | null,
  hoverNpcId: null as bigint | null,
  hoverPlayerId: null as bigint | null,
  followSelection: false,
  bauLinien: (localStorage.getItem("editor.bauLinien") as BauLinien | null) ?? "woelfe",

  worldGrid: null as WorldGrid | null,
  canvas: null as HTMLCanvasElement | null,
  canvasWrap: null as HTMLElement | null,
  ctx: null as CanvasRenderingContext2D | null,
  painting: false,
  lastPaintedTile: null as { x: number; y: number } | null,
  lastMouse: null as { clientX: number; clientY: number } | null,
  panning: null as { startX: number; startY: number; scrollLeft: number; scrollTop: number } | null,
};

// ---- Neu zeichnen ----
// Das Zeichnen (zeichnen.ts) liegt über fast allen Modulen; damit Kamera, Auswahl & Co. trotzdem neu zeichnen
// lassen können, ohne zeichnen.ts zu importieren, meldet editor.ts die Zeichenfunktion hier an.

let zeichner: () => void = () => {};
let renderPending = false;

export function zeichnerSetzen(f: () => void): void {
  zeichner = f;
}

/** Fasst viele Zeilen-Callbacks (hunderte NPC-Updates pro Tick) zu einem Frame zusammen. */
export function scheduleRender(): void {
  if (renderPending) return;
  renderPending = true;
  requestAnimationFrame(() => {
    renderPending = false;
    zeichner();
  });
}
