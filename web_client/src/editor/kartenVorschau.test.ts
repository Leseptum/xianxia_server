import { describe, expect, it } from "vitest";
import { B, BYTES_PRO_KACHEL, PARAMETER_GRENZEN, STANDARD_PARAMETER } from "@xianxia/gemeinsam/kartengenerator";
import { biomAnteile, gerundet, gleicheParameter, parameterBereinigen, vorschauPixel } from "./kartenVorschau";

const farbe = (biom: number): [number, number, number] => [biom * 10, 100, 200];

function kacheln(...tiles: number[][]): Uint8Array {
  const k = new Uint8Array(tiles.length * BYTES_PRO_KACHEL);
  tiles.forEach((t, i) => k.set(t, i * BYTES_PRO_KACHEL));
  return k;
}

describe("vorschauPixel", () => {
  const k = kacheln([B.WALD, 8, 0, 6, 0], [B.WASSER, 0, 0, 0, 0], [B.BERG, 0, 5, 0, 4]);

  it("zeigt im Biom-Modus die Biomfarbe, deckend", () => {
    const px = vorschauPixel(k, 3, 1, "biome", farbe);
    expect(Array.from(px.slice(0, 4))).toEqual([30, 100, 200, 255]);
    expect(Array.from(px.slice(4, 8))).toEqual([0, 100, 200, 255]);
  });

  it("hebt volle Ressourcen hervor und dunkelt Wasser ab", () => {
    const kraut = vorschauPixel(k, 3, 1, "kraeuter", farbe);
    expect(Array.from(kraut.slice(0, 3))).toEqual([120, 255, 80]); // 8 Kräuter = volle Kräuterfarbe
    const wasserDunkel = Array.from(kraut.slice(4, 7));
    expect(wasserDunkel[2]).toBeLessThan(200);
    const erz = vorschauPixel(k, 3, 1, "erz", farbe);
    expect(Array.from(erz.slice(8, 11))).toEqual([60, 240, 255]); // Spirit Stones überdecken Erz
  });
});

describe("biomAnteile", () => {
  it("zählt Anteile je Biom", () => {
    const a = biomAnteile(kacheln([B.WALD, 0, 0, 0, 0], [B.WALD, 0, 0, 0, 0], [B.SUMPF, 0, 0, 0, 0], [B.WASSER, 0, 0, 0, 0]));
    expect(a[B.WALD]).toBe(0.5);
    expect(a[B.SUMPF]).toBe(0.25);
    expect(a[B.WASSER]).toBe(0.25);
    expect(a.length).toBe(8);
  });
});

describe("parameterBereinigen", () => {
  it("klemmt auf die Grenzen und rundet Ganzzahlen", () => {
    const p = parameterBereinigen({ seed: 12.7, wasserAnteil: 2, skala: 0, oktaven: 4.6, fluesse: 99, feuchtigkeit: -1 });
    expect(p.seed).toBe(12);
    expect(p.wasserAnteil).toBe(PARAMETER_GRENZEN.wasserAnteil[1]);
    expect(p.skala).toBe(PARAMETER_GRENZEN.skala[0]);
    expect(p.oktaven).toBe(5);
    expect(p.fluesse).toBe(16);
    expect(p.feuchtigkeit).toBe(0);
  });

  it("fällt bei fehlenden oder unlesbaren Werten auf Standardwerte zurück", () => {
    const p = parameterBereinigen({ persistenz: NaN });
    expect(gleicheParameter(p, STANDARD_PARAMETER)).toBe(true);
  });

  it("hält den Seed im int32-Bereich", () => {
    expect(parameterBereinigen({ seed: 2 ** 31 + 5 }).seed).toBe(-(2 ** 31) + 5);
  });
});

describe("gerundet", () => {
  it("entfernt float32-Rauschen aus WorldMeta-Werten", () => {
    expect(gerundet(Math.fround(0.012), 3)).toBe(0.012);
    expect(gerundet(Math.fround(0.3), 2)).toBe(0.3);
  });
});
