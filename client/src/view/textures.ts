import * as Phaser from "phaser";
import { BODEN, bodenColorCss } from "@xianxia/gemeinsam/world";

// Programmatisch erzeugte Platzhalter-Grafiken - keine Asset-Dateien. Werden einmal in der
// BootScene angelegt und über die Keys unten von allen Szenen benutzt.

export const TEXTURES = {
  bodenTiles: "boden-tiles",
  player: "player",
  creature: "creature",
  ring: "ring",
} as const;

export const BODEN_COUNT = 11; // Boden-Enum in kern/Welt/Gelaende.cs: Wasser..Langhaus = 0..10

// 1 px Rand + 2 px Abstand zwischen den Tiles im Tileset, damit lineares Texture-Filtering bei
// gebrochenem Zoom keine Farbe des Nachbar-Tiles in den Rand blutet.
export const TILESET_MARGIN = 1;
export const TILESET_SPACING = 2;

/** Boden-Byte -> Tile-Index im Tileset (1:1). Unbekannte Werte -> leeres Tile. */
export function tileIndexForBoden(boden: number | null): number {
  return boden !== null && boden >= 0 && boden < BODEN_COUNT ? boden : -1;
}

/** Ursprung (Fußpunkt) der Figuren-Texturen, relativ - damit die Füße auf der Kachelmitte stehen. */
export const FEET_ORIGIN = {
  [TEXTURES.player]: { x: 0.5, y: 41 / 46 },
  [TEXTURES.creature]: { x: 0.5, y: 26 / 30 },
} as const;

export function createPlaceholderTextures(scene: Phaser.Scene, tileWidth: number, tileHeight: number): void {
  createBiomeTileset(scene, tileWidth, tileHeight);
  createPlayerTexture(scene);
  createCreatureTexture(scene);
  createRingTexture(scene);
}

/**
 * Ein Tile pro Biom als volles Rechteck. Die Grundfarbe wird um 1 px in Rand/Abstand des
 * Tilesets hinein "extrudiert" - so blutet bei gebrochenem Zoom (lineares Filtering) keine
 * fremde Farbe in die Tile-Kante, und es entstehen keine Haarlinien-Lücken zwischen Tiles.
 */
function createBiomeTileset(scene: Phaser.Scene, w: number, h: number): void {
  const width = TILESET_MARGIN * 2 + BODEN_COUNT * w + (BODEN_COUNT - 1) * TILESET_SPACING;
  const height = TILESET_MARGIN * 2 + h;
  const tex = scene.textures.createCanvas(TEXTURES.bodenTiles, width, height);
  if (!tex) throw new Error("Konnte Boden-Tileset-Textur nicht anlegen.");
  const ctx = tex.getContext();

  for (let boden = 0; boden < BODEN_COUNT; boden++) {
    const ox = TILESET_MARGIN + boden * (w + TILESET_SPACING);
    const oy = TILESET_MARGIN;

    ctx.fillStyle = bodenColorCss(boden);
    ctx.fillRect(ox - 1, oy - 1, w + 2, h + 2);

    drawBodenDetail(ctx, boden, ox, oy, w, h);

    // Dezente Kante unten/rechts -> das Gitter bleibt lesbar.
    ctx.fillStyle = "rgba(0,0,0,0.12)";
    ctx.fillRect(ox, oy + h - 2, w, 2);
    ctx.fillStyle = "rgba(0,0,0,0.07)";
    ctx.fillRect(ox + w - 1, oy, 1, h - 2);
  }
  tex.refresh();
}

/** Ein paar deterministische Sprenkel pro Boden, damit die Flächen nicht völlig flach wirken. */
function drawBodenDetail(
  ctx: CanvasRenderingContext2D,
  boden: number,
  ox: number,
  oy: number,
  w: number,
  h: number
): void {
  let seed = 1 + boden * 7919;
  const rnd = () => (seed = (seed * 16807) % 2147483647) / 2147483647;
  const speckle = (count: number, color: string, sw: number, sh: number) => {
    ctx.fillStyle = color;
    for (let i = 0; i < count; i++) {
      const px = (rnd() * 2 - 1) * 0.8;
      const py = (rnd() * 2 - 1) * 0.75;
      ctx.fillRect(Math.round(ox + w / 2 + (px * w) / 2 - sw / 2), Math.round(oy + h / 2 + (py * h) / 2 - sh / 2), sw, sh);
    }
  };

  // Eingang eines Baus: dunkle Ellipse etwas unter der Kachelmitte.
  const hole = (rx: number, ry: number) => {
    ctx.fillStyle = "rgba(25,15,8,0.85)";
    ctx.beginPath();
    ctx.ellipse(ox + w / 2, oy + h * 0.56, w * rx, h * ry, 0, 0, Math.PI * 2);
    ctx.fill();
  };

  switch (boden) {
    case BODEN.WASSER:
      speckle(5, "rgba(255,255,255,0.28)", 6, 1); // Wellen
      break;
    case BODEN.SAND:
      speckle(8, "rgba(160,120,50,0.4)", 3, 1); // Dünenkämme
      speckle(6, "rgba(255,240,190,0.4)", 1, 1);
      break;
    case BODEN.GRAS:
      speckle(9, "rgba(60,120,40,0.45)", 2, 1); // Grasbüschel
      break;
    case BODEN.WALDBODEN:
      speckle(5, "rgba(15,60,25,0.6)", 5, 3); // Baumkronen
      break;
    case BODEN.FELS:
      speckle(6, "rgba(70,70,75,0.6)", 4, 2);
      speckle(4, "rgba(205,205,210,0.5)", 3, 1);
      break;
    case BODEN.SCHNEE:
      speckle(7, "rgba(170,180,205,0.5)", 2, 1);
      break;
    case BODEN.SCHLAMM:
      speckle(4, "rgba(40,80,110,0.55)", 6, 2); // Wasserlachen
      speckle(6, "rgba(40,80,40,0.6)", 1, 3); // Schilf
      break;
    case BODEN.ERDE:
      speckle(7, "rgba(90,60,30,0.55)", 3, 2); // Erdklumpen
      speckle(3, "rgba(120,160,70,0.35)", 1, 1); // letzte Halme
      break;
    case BODEN.HASENBAU:
      speckle(8, "rgba(60,120,40,0.55)", 2, 1); // Gras rund um den Erdhügel
      hole(0.2, 0.13);
      break;
    case BODEN.WOLFSBAU:
      speckle(4, "rgba(15,60,25,0.6)", 5, 3); // Wurzeln/Unterholz
      hole(0.3, 0.2);
      break;
    case BODEN.LANGHAUS: {
      // Ein Langhaus liegt auf zwei Kacheln nebeneinander: das Dach läuft links und rechts bis an die
      // Kachelkante, so ergeben zwei gleiche Kacheln ein durchgehendes Dach.
      const oben = oy + h * 0.14;
      const first = oy + h * 0.46;
      const traufe = oy + h * 0.8;
      ctx.fillStyle = "rgba(60,110,40,0.5)"; // Gras vor/hinter dem Haus
      ctx.fillRect(ox, oy, w, oben - oy);
      ctx.fillRect(ox, traufe, w, oy + h - traufe);
      ctx.fillStyle = "#8a5a2e"; // hintere Dachfläche (Stroh im Schatten)
      ctx.fillRect(ox, oben, w, first - oben);
      ctx.fillStyle = "#b07a3c"; // vordere Dachfläche
      ctx.fillRect(ox, first, w, traufe - first);
      ctx.fillStyle = "rgba(70,40,15,0.45)"; // Strohlagen
      for (let i = 1; i < 4; i++) ctx.fillRect(ox, Math.round(first + ((traufe - first) * i) / 4), w, 1);
      ctx.fillStyle = "#5a3618"; // First und Traufe
      ctx.fillRect(ox, Math.round(first) - 1, w, 2);
      ctx.fillRect(ox, Math.round(traufe) - 1, w, 2);
      ctx.fillStyle = "rgba(30,18,8,0.85)"; // Tür in der Traufseite
      ctx.fillRect(Math.round(ox + w * 0.42), Math.round(traufe), Math.round(w * 0.16), Math.round(h * 0.12));
      break;
    }
  }
}

// Figuren sind weiß gezeichnet und werden per setTint eingefärbt (Spieler/NPC-Art);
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
