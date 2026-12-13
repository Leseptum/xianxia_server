import { tables, type DbConnection } from "./module_bindings";

// Biom enum values match kern/Welt/Gelaende.cs's `Biom` byte enum. The biome is the map generator's
// value (which landscape a tile belongs to); gameplay (walkability, resources) uses the Boden.
export const BIOM = { WASSER: 0, STRAND: 1, EBENE: 2, WALD: 3, BERG: 4, SCHNEE: 5, WUESTE: 6, SUMPF: 7 } as const;
export type Biom = (typeof BIOM)[keyof typeof BIOM];

const BIOM_FARBEN: Record<number, [number, number, number]> = {
  [BIOM.WASSER]: [40, 90, 200],
  [BIOM.STRAND]: [230, 210, 150],
  [BIOM.EBENE]: [140, 200, 90],
  [BIOM.WALD]: [40, 110, 50],
  [BIOM.BERG]: [120, 120, 125],
  [BIOM.SCHNEE]: [240, 240, 245],
  [BIOM.WUESTE]: [214, 172, 92],
  [BIOM.SUMPF]: [74, 112, 98],
};

export function biomRgb(biom: number): [number, number, number] {
  return BIOM_FARBEN[biom] || [0, 0, 0];
}

export function biomColorCss(biom: number): string {
  const [r, g, b] = biomRgb(biom);
  return `rgb(${r},${g},${b})`;
}

// Boden enum values match kern/Welt/Gelaende.cs's `Boden` byte enum: what a tile is made of. Decides
// walkability (not Wasser/Fels) and resources; the client draws the ground by Boden.
export const BODEN = {
  WASSER: 0, SAND: 1, GRAS: 2, WALDBODEN: 3, FELS: 4, SCHNEE: 5, SCHLAMM: 6, ERDE: 7,
  HASENBAU: 8, // von Hasen auf Gras gegraben (kern/Simulation/Baue.cs), zerfällt, wenn die Herde ausstirbt
  WOLFSBAU: 9, // von Wölfen auf Waldboden gegraben
  LANGHAUS: 10, // von einer Menschenfamilie auf Gras gebaut, 2x1 Kacheln (Bau.x und Bau.x + 1)
} as const;
export type Boden = (typeof BODEN)[keyof typeof BODEN];

const BODEN_FARBEN: Record<number, [number, number, number]> = {
  [BODEN.WASSER]: [40, 90, 200],
  [BODEN.SAND]: [226, 198, 128],
  [BODEN.GRAS]: [140, 200, 90],
  [BODEN.WALDBODEN]: [40, 110, 50],
  [BODEN.FELS]: [120, 120, 125],
  [BODEN.SCHNEE]: [240, 240, 245],
  [BODEN.SCHLAMM]: [74, 112, 98],
  [BODEN.ERDE]: [146, 104, 64],
  [BODEN.HASENBAU]: [176, 140, 84],
  [BODEN.WOLFSBAU]: [92, 66, 44],
  [BODEN.LANGHAUS]: [168, 84, 52],
};

export function bodenRgb(boden: number): [number, number, number] {
  return BODEN_FARBEN[boden] || [0, 0, 0];
}

export function bodenColorCss(boden: number): string {
  const [r, g, b] = bodenRgb(boden);
  return `rgb(${r},${g},${b})`;
}

/** Same rule as BodenBegehbar on the server (IstBegehbar): neither water nor rock. */
export function isWalkableBoden(boden: number | null): boolean {
  return boden !== null && boden !== BODEN.WASSER && boden !== BODEN.FELS;
}

const BYTES_PER_TILE = 6; // biom, boden, kraeuter, spirit_stones, holz, erz

export interface Tile {
  biom: number;
  boden: number;
  kraeuter: number;
  spiritStones: number;
  holz: number;
  erz: number;
}

export class WorldGrid {
  breite: number;
  hoehe: number;
  tileData: Uint8Array; // BYTES_PER_TILE bytes per tile, indexed x + y*breite
  minimapCanvas: HTMLCanvasElement;

  constructor(breite: number, hoehe: number, tileData: Uint8Array) {
    this.breite = breite;
    this.hoehe = hoehe;
    this.tileData = tileData;
    this.minimapCanvas = this._buildMinimap();
  }

  private _offset(x: number, y: number): number {
    if (x < 0 || y < 0 || x >= this.breite || y >= this.hoehe) return -1;
    return (x + y * this.breite) * BYTES_PER_TILE;
  }

  getBiom(x: number, y: number): number | null {
    const o = this._offset(x, y);
    return o < 0 ? null : this.tileData[o];
  }

  getBoden(x: number, y: number): number | null {
    const o = this._offset(x, y);
    return o < 0 ? null : this.tileData[o + 1];
  }

  getTile(x: number, y: number): Tile | null {
    const o = this._offset(x, y);
    if (o < 0) return null;
    return {
      biom: this.tileData[o],
      boden: this.tileData[o + 1],
      kraeuter: this.tileData[o + 2],
      spiritStones: this.tileData[o + 3],
      holz: this.tileData[o + 4],
      erz: this.tileData[o + 5],
    };
  }

  /** Writes a tile locally (e.g. after a successful EditTile reducer call) and
   * repaints just that minimap pixel, without rebuilding the whole minimap. */
  setTile(x: number, y: number, tile: Tile): void {
    const o = this._offset(x, y);
    if (o < 0) return;
    this.tileData[o] = tile.biom;
    this.tileData[o + 1] = tile.boden;
    this.tileData[o + 2] = tile.kraeuter;
    this.tileData[o + 3] = tile.spiritStones;
    this.tileData[o + 4] = tile.holz;
    this.tileData[o + 5] = tile.erz;

    const ctx = this.minimapCanvas.getContext("2d")!;
    const [r, g, b] = bodenRgb(tile.boden);
    const pixel = ctx.createImageData(1, 1);
    pixel.data.set([r, g, b, 255]);
    ctx.putImageData(pixel, x, y);
  }

  private _buildMinimap(): HTMLCanvasElement {
    const canvas = document.createElement("canvas");
    canvas.width = this.breite;
    canvas.height = this.hoehe;
    const ctx = canvas.getContext("2d")!;
    const imageData = ctx.createImageData(this.breite, this.hoehe);
    for (let i = 0; i < this.breite * this.hoehe; i++) {
      const [r, g, b] = bodenRgb(this.tileData[i * BYTES_PER_TILE + 1]);
      imageData.data[i * 4] = r;
      imageData.data[i * 4 + 1] = g;
      imageData.data[i * 4 + 2] = b;
      imageData.data[i * 4 + 3] = 255;
    }
    ctx.putImageData(imageData, 0, 0);
    return canvas;
  }
}

/**
 * Subscribes to world_meta/world_tile (filtered to one map) and, once the
 * subscription is applied, packs the (one-time, static per map) world into a
 * WorldGrid. Replaces the old client.sql("SELECT * FROM world_tile") one-shot
 * fetch - the subscription itself is still only used for this single initial
 * load (a map's terrain never changes outside the map editor), so no ongoing
 * onInsert/onUpdate handling is needed here.
 */
export function loadWorld(connection: DbConnection, mapId: number): Promise<WorldGrid> {
  return new Promise((resolve, reject) => {
    connection
      .subscriptionBuilder()
      .onApplied(() => {
        const meta = connection.db.worldMeta.MapId.find(mapId);
        if (!meta) {
          reject(new Error(`world_meta für Karte ${mapId} ist leer - wurde diese Karte bereits generiert?`));
          return;
        }

        const breite = meta.breite;
        const hoehe = meta.hoehe;
        const tileData = new Uint8Array(breite * hoehe * BYTES_PER_TILE);
        for (const tile of connection.db.worldTile.iter()) {
          if (tile.mapId !== mapId) continue;
          const o = (tile.x + tile.y * breite) * BYTES_PER_TILE;
          tileData[o] = tile.biomTyp & 0xff;
          tileData[o + 1] = tile.boden & 0xff;
          tileData[o + 2] = tile.kraeuterMenge & 0xff;
          tileData[o + 3] = tile.spiritStones & 0xff;
          tileData[o + 4] = tile.holz & 0xff;
          tileData[o + 5] = tile.erz & 0xff;
        }

        resolve(new WorldGrid(breite, hoehe, tileData));
      })
      .onError((ctx) => reject(ctx.event ?? new Error("Subscription auf world_meta/world_tile fehlgeschlagen")))
      .subscribe([
        tables.worldMeta.where((row) => row.mapId.eq(mapId)),
        tables.worldTile.where((row) => row.mapId.eq(mapId)),
      ]);
  });
}
