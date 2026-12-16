import { describe, expect, it } from "vitest";
import { FREI, gebietsPixel, herrschaftsFarbe, herrschaftsGebiete, KEINER } from "./herrschaftsKarte";

const B = 20;
const H = 10;
const an = (g: Int32Array, x: number, y: number) => g[x + y * B];

describe("herrschaftsGebiete", () => {
  it("claims the Chebyshev square around a longhouse, both tiles of it", () => {
    const g = herrschaftsGebiete(B, H, [{ x: 5, y: 5, breite: 2, besitzer: 0 }], 2);
    expect(an(g, 5, 5)).toBe(0);
    expect(an(g, 6, 5)).toBe(0);
    expect(an(g, 3, 3)).toBe(0); // Diagonale zählt wie ein Schritt
    expect(an(g, 8, 7)).toBe(0); // 2 rechts der rechten Langhauskachel
    expect(an(g, 9, 5)).toBe(KEINER);
    expect(an(g, 2, 5)).toBe(KEINER);
    expect(an(g, 5, 8)).toBe(KEINER);
  });

  it("gives a contested tile to the nearer longhouse", () => {
    const g = herrschaftsGebiete(B, H, [
      { x: 2, y: 5, breite: 1, besitzer: 0 },
      { x: 10, y: 5, breite: 1, besitzer: 1 },
    ], 6);
    expect(an(g, 5, 5)).toBe(0);
    expect(an(g, 7, 5)).toBe(1);
    expect(an(g, 16, 5)).toBe(1);
    expect(an(g, 17, 5)).toBe(KEINER);
  });

  it("lets free families keep their surroundings", () => {
    const g = herrschaftsGebiete(B, H, [
      { x: 2, y: 5, breite: 1, besitzer: 0 },
      { x: 8, y: 5, breite: 1, besitzer: FREI },
    ], 6);
    expect(an(g, 4, 5)).toBe(0);
    expect(an(g, 6, 5)).toBe(FREI);
    expect(an(g, 12, 5)).toBe(FREI);
  });

  it("clips at the map edge and ignores longhouses outside", () => {
    const g = herrschaftsGebiete(B, H, [{ x: 0, y: 0, breite: 1, besitzer: 3 }, { x: 99, y: 99, breite: 1, besitzer: 4 }], 1);
    expect(an(g, 0, 0)).toBe(3);
    expect(an(g, 1, 1)).toBe(3);
    expect(Array.from(g).filter((b) => b !== KEINER)).toHaveLength(4);
  });
});

describe("gebietsPixel", () => {
  it("draws borders stronger than the inside and leaves free land transparent", () => {
    const g = herrschaftsGebiete(B, H, [{ x: 5, y: 5, breite: 1, besitzer: 0 }, { x: 15, y: 5, breite: 1, besitzer: FREI }], 2);
    const px = gebietsPixel(g, B, H, [[10, 20, 30]]);
    const alpha = (x: number, y: number) => px[(x + y * B) * 4 + 3];
    expect(Array.from(px.slice((5 + 5 * B) * 4, (5 + 5 * B) * 4 + 3))).toEqual([10, 20, 30]);
    expect(alpha(5, 5)).toBeLessThan(alpha(3, 5)); // innen < Rand
    expect(alpha(15, 5)).toBe(0);
    expect(alpha(0, 0)).toBe(0);
  });
});

describe("herrschaftsFarbe", () => {
  it("is stable per ruler and differs between rulers", () => {
    expect(herrschaftsFarbe(42n)).toEqual(herrschaftsFarbe(42n));
    expect(herrschaftsFarbe(42n)).not.toEqual(herrschaftsFarbe(43n));
    for (const c of herrschaftsFarbe(123456789n)) expect(c).toBeGreaterThanOrEqual(0);
  });
});
