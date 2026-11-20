import * as Phaser from "phaser";
import { BIOM, biomColorCss } from "../world";

// Programmatisch erzeugte Platzhalter-Grafiken - keine Asset-Dateien. Werden einmal in der
// BootScene angelegt und über die Keys unten von allen Szenen benutzt.

export const TEXTURES = {
  biomeTiles: "biome-tiles",
  player: "player",
  creature: "creature",
  ring: "ring",
  huette: "gebaeude-huette",
  lager: "gebaeude-lager",
  feld: "gebaeude-feld",
} as const;

export const BIOM_COUNT = 6; // Biom-Enum in Lib.cs: Wasser..Schnee = 0..5

// 1 px Rand + 2 px Abstand zwischen den Tiles im Tileset, damit lineares Texture-Filtering bei
// gebrochenem Zoom keine Farbe des Nachbar-Tiles in den Rand blutet.
export const TILESET_MARGIN = 1;
export const TILESET_SPACING = 2;

/** Biom-Byte -> Tile-Index im Tileset (1:1). Unbekannte Werte -> leeres Tile. */
export function tileIndexForBiom(biom: number | null): number {
  return biom !== null && biom >= 0 && biom < BIOM_COUNT ? biom : -1;
}

/** Ursprung (Fußpunkt) der Figuren-Texturen, relativ - damit die Füße auf der Kachelmitte stehen. */
export const FEET_ORIGIN = {
  [TEXTURES.player]: { x: 0.5, y: 41 / 46 },
  [TEXTURES.creature]: { x: 0.5, y: 26 / 30 },
  [TEXTURES.huette]: { x: 0.5, y: 52 / 56 },
  [TEXTURES.lager]: { x: 0.5, y: 46 / 50 },
} as const;

export function createPlaceholderTextures(scene: Phaser.Scene, tileWidth: number, tileHeight: number): void {
  createBiomeTileset(scene, tileWidth, tileHeight);
  createPlayerTexture(scene);
  createCreatureTexture(scene);
  createRingTexture(scene);
  createHutTexture(scene);
  createStorehouseTexture(scene);
  createFieldTexture(scene, tileWidth, tileHeight);
}

/**
 * Ein Tile pro Biom als volles Rechteck. Die Grundfarbe wird um 1 px in Rand/Abstand des
 * Tilesets hinein "extrudiert" - so blutet bei gebrochenem Zoom (lineares Filtering) keine
 * fremde Farbe in die Tile-Kante, und es entstehen keine Haarlinien-Lücken zwischen Tiles.
 */
function createBiomeTileset(scene: Phaser.Scene, w: number, h: number): void {
  const width = TILESET_MARGIN * 2 + BIOM_COUNT * w + (BIOM_COUNT - 1) * TILESET_SPACING;
  const height = TILESET_MARGIN * 2 + h;
  const tex = scene.textures.createCanvas(TEXTURES.biomeTiles, width, height);
  if (!tex) throw new Error("Konnte Biom-Tileset-Textur nicht anlegen.");
  const ctx = tex.getContext();

  for (let biom = 0; biom < BIOM_COUNT; biom++) {
    const ox = TILESET_MARGIN + biom * (w + TILESET_SPACING);
    const oy = TILESET_MARGIN;

    ctx.fillStyle = biomColorCss(biom);
    ctx.fillRect(ox - 1, oy - 1, w + 2, h + 2);

    drawBiomeDetail(ctx, biom, ox, oy, w, h);

    // Dezente Kante unten/rechts -> das Gitter bleibt lesbar.
    ctx.fillStyle = "rgba(0,0,0,0.12)";
    ctx.fillRect(ox, oy + h - 2, w, 2);
    ctx.fillStyle = "rgba(0,0,0,0.07)";
    ctx.fillRect(ox + w - 1, oy, 1, h - 2);
  }
  tex.refresh();
}

/** Ein paar deterministische Sprenkel pro Biom, damit die Flächen nicht völlig flach wirken. */
function drawBiomeDetail(
  ctx: CanvasRenderingContext2D,
  biom: number,
  ox: number,
  oy: number,
  w: number,
  h: number
): void {
  let seed = 1 + biom * 7919;
  const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
  const speckle = (count: number, color: string, sw: number, sh: number) => {
    ctx.fillStyle = color;
    for (let i = 0; i < count; i++) {
      const px = (rnd() * 2 - 1) * 0.8;
      const py = (rnd() * 2 - 1) * 0.75;
      ctx.fillRect(Math.round(ox + w / 2 + (px * w) / 2 - sw / 2), Math.round(oy + h / 2 + (py * h) / 2 - sh / 2), sw, sh);
    }
  };

  switch (biom) {
    case BIOM.WASSER:
      speckle(5, "rgba(255,255,255,0.28)", 6, 1); // Wellen
      break;
    case BIOM.STRAND:
      speckle(10, "rgba(150,120,60,0.35)", 1, 1);
      break;
    case BIOM.EBENE:
      speckle(9, "rgba(60,120,40,0.45)", 2, 1); // Grasbüschel
      break;
    case BIOM.WALD:
      speckle(5, "rgba(15,60,25,0.6)", 5, 3); // Baumkronen
      break;
    case BIOM.BERG:
      speckle(6, "rgba(70,70,75,0.6)", 4, 2);
      speckle(4, "rgba(205,205,210,0.5)", 3, 1);
      break;
    case BIOM.SCHNEE:
      speckle(7, "rgba(170,180,205,0.5)", 2, 1);
      break;
  }
}

// Figuren sind weiß gezeichnet und werden per setTint eingefärbt (Spieler/NPC-Kategorie);
// Schatten und Kontur sind schwarz und bleiben unter dem Tint schwarz.

function createPlayerTexture(scene: Phaser.Scene): void {
  const tex = scene.textures.createCanvas(TEXTURES.player, 28, 46);
  if (!tex) throw new Error("Konnte Spieler-Textur nicht anlegen.");
  const ctx = tex.getContext();

  ctx.fillStyle = "rgba(0,0,0,0.35)";
  ctx.beginPath();
  ctx.ellipse(14, 41, 10, 4, 0, 0, Math.PI * 2);
  ctx.fill();

  ctx.fillStyle = "#ffffff";
  ctx.strokeStyle = "#1a1a1a";
  ctx.lineWidth = 1.5;
  ctx.beginPath(); // Robe
  ctx.moveTo(14, 15);
  ctx.lineTo(23, 39);
  ctx.quadraticCurveTo(14, 44, 5, 39);
  ctx.closePath();
  ctx.fill();
  ctx.stroke();
  ctx.beginPath(); // Kopf
  ctx.arc(14, 10, 6.5, 0, Math.PI * 2);
  ctx.fill();
  ctx.stroke();
  tex.refresh();
}

function createCreatureTexture(scene: Phaser.Scene): void {
  const tex = scene.textures.createCanvas(TEXTURES.creature, 32, 30);
  if (!tex) throw new Error("Konnte NPC-Textur nicht anlegen.");
  const ctx = tex.getContext();

  ctx.fillStyle = "rgba(0,0,0,0.35)";
  ctx.beginPath();
  ctx.ellipse(16, 26, 11, 3.5, 0, 0, Math.PI * 2);
  ctx.fill();

  ctx.fillStyle = "#ffffff";
  ctx.strokeStyle = "#1a1a1a";
  ctx.lineWidth = 1.5;
  ctx.beginPath();
  ctx.ellipse(16, 17, 12, 9, 0, 0, Math.PI * 2);
  ctx.fill();
  ctx.stroke();

  ctx.fillStyle = "#1a1a1a";
  for (const ex of [12, 20]) {
    ctx.beginPath();
    ctx.arc(ex, 15, 1.6, 0, Math.PI * 2);
    ctx.fill();
  }
  tex.refresh();
}

/** Markierungsring unter dem eigenen Spieler (flache Ellipse als Bodenmarkierung). */
function createRingTexture(scene: Phaser.Scene): void {
  const tex = scene.textures.createCanvas(TEXTURES.ring, 44, 22);
  if (!tex) throw new Error("Konnte Ring-Textur nicht anlegen.");
  const ctx = tex.getContext();
  ctx.strokeStyle = "#ffffff";
  ctx.lineWidth = 2;
  ctx.beginPath();
  ctx.ellipse(22, 11, 19, 9, 0, 0, Math.PI * 2);
  ctx.stroke();
  tex.refresh();
}

/** Hütte: Lehmwände + Strohdach, aufrecht, Fußpunkt unten (FEET_ORIGIN). */
function createHutTexture(scene: Phaser.Scene): void {
  const tex = scene.textures.createCanvas(TEXTURES.huette, 56, 56);
  if (!tex) throw new Error("Konnte Hütten-Textur nicht anlegen.");
  const ctx = tex.getContext();
  ctx.fillStyle = "rgba(0,0,0,0.35)";
  ctx.beginPath();
  ctx.ellipse(28, 52, 24, 5, 0, 0, Math.PI * 2);
  ctx.fill();
  ctx.strokeStyle = "#2a1a10";
  ctx.lineWidth = 1.5;
  ctx.fillStyle = "#b98a5a"; // Wände
  ctx.fillRect(9, 28, 38, 24);
  ctx.strokeRect(9, 28, 38, 24);
  ctx.fillStyle = "#5a3a20"; // Tür
  ctx.fillRect(24, 38, 9, 14);
  ctx.fillStyle = "#d8b45a"; // Strohdach
  ctx.beginPath();
  ctx.moveTo(3, 30);
  ctx.lineTo(28, 6);
  ctx.lineTo(53, 30);
  ctx.closePath();
  ctx.fill();
  ctx.stroke();
  tex.refresh();
}

/** Lager: breiter Holzschuppen mit Fässern. */
function createStorehouseTexture(scene: Phaser.Scene): void {
  const tex = scene.textures.createCanvas(TEXTURES.lager, 60, 50);
  if (!tex) throw new Error("Konnte Lager-Textur nicht anlegen.");
  const ctx = tex.getContext();
  ctx.fillStyle = "rgba(0,0,0,0.35)";
  ctx.beginPath();
  ctx.ellipse(30, 46, 27, 5, 0, 0, Math.PI * 2);
  ctx.fill();
  ctx.strokeStyle = "#20140a";
  ctx.lineWidth = 1.5;
  ctx.fillStyle = "#8a5a32"; // Bretterwand
  ctx.fillRect(5, 18, 50, 28);
  ctx.strokeRect(5, 18, 50, 28);
  ctx.strokeStyle = "rgba(32,20,10,0.5)";
  for (let x = 13; x < 55; x += 8) {
    ctx.beginPath();
    ctx.moveTo(x, 18);
    ctx.lineTo(x, 46);
    ctx.stroke();
  }
  ctx.strokeStyle = "#20140a";
  ctx.fillStyle = "#6a4a3a"; // Pultdach
  ctx.beginPath();
  ctx.moveTo(1, 20);
  ctx.lineTo(8, 6);
  ctx.lineTo(52, 6);
  ctx.lineTo(59, 20);
  ctx.closePath();
  ctx.fill();
  ctx.stroke();
  tex.refresh();
}

/** Feld: flaches Ackerrechteck mit Furchen, liegt auf dem Boden (eine Kachel groß). */
function createFieldTexture(scene: Phaser.Scene, w: number, h: number): void {
  const tex = scene.textures.createCanvas(TEXTURES.feld, w, h);
  if (!tex) throw new Error("Konnte Feld-Textur nicht anlegen.");
  const ctx = tex.getContext();
  ctx.fillStyle = "#7a5a32";
  ctx.fillRect(3, 3, w - 6, h - 6);
  ctx.strokeStyle = "#9cc85a";
  ctx.lineWidth = 3;
  for (let y = 10; y < h - 6; y += 9) {
    ctx.beginPath();
    ctx.moveTo(8, y);
    ctx.lineTo(w - 8, y);
    ctx.stroke();
  }
  tex.refresh();
}
