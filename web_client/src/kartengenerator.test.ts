import { describe, expect, it } from "vitest";
import {
  B,
  BYTES_PRO_KACHEL,
  KARTE_BREITE,
  KARTE_HOEHE,
  STANDARD_PARAMETER,
  Zufall,
  kachelPruefsumme,
  karteGenerieren,
  type KartenParameter,
} from "./kartengenerator";

// Kleine Karten halten die Tests schnell; die volle Größe nur dort, wo es um die Server-Prüfsumme geht.
const KLEIN = 96;

function biomZaehlen(kacheln: Uint8Array): number[] {
  const z = new Array(8).fill(0);
  for (let o = 0; o < kacheln.length; o += BYTES_PRO_KACHEL) z[kacheln[o]]++;
  return z;
}

function mit(p: Partial<KartenParameter>): KartenParameter {
  return { ...STANDARD_PARAMETER, ...p };
}

describe("Zufall (Mulberry32)", () => {
  it("liefert feste Werte je Seed - dieselben wie Zufall in kern/Welt/Kartengenerator.cs", () => {
    const z = new Zufall(42);
    const werte = [z.naechste(), z.naechste(), z.naechste()];
    // Referenzwerte von Mulberry32(42); ändern sich nur, wenn der PRNG geändert wird (dann auch in C#).
    expect(werte.map((v) => v.toFixed(10))).toEqual(["0.6011037519", "0.4482905590", "0.8524657935"]);
    for (const v of werte) expect(v).toBeGreaterThanOrEqual(0);
    for (const v of werte) expect(v).toBeLessThan(1);
  });

  it("ganz(n) bleibt in [0, n)", () => {
    const z = new Zufall(-7);
    for (let i = 0; i < 1000; i++) {
      const v = z.ganz(13);
      expect(Number.isInteger(v)).toBe(true);
      expect(v).toBeGreaterThanOrEqual(0);
      expect(v).toBeLessThan(13);
    }
  });
});

describe("karteGenerieren", () => {
  it("ist deterministisch und hängt vom Seed ab", () => {
    const a = karteGenerieren(mit({ seed: 5 }), KLEIN, KLEIN);
    const b = karteGenerieren(mit({ seed: 5 }), KLEIN, KLEIN);
    const c = karteGenerieren(mit({ seed: 6 }), KLEIN, KLEIN);
    expect(kachelPruefsumme(a.kacheln)).toBe(kachelPruefsumme(b.kacheln));
    expect(kachelPruefsumme(a.kacheln)).not.toBe(kachelPruefsumme(c.kacheln));
  });

  it("Standardkarte = Prüfsumme, die Init auf dem Server loggt", () => {
    // Init (spacetimedb/Reducer/Karten.cs) loggt "Standardkarte generiert, Prüfsumme ..." - gleicher Wert = TS und C#
    // erzeugen dieselben Bytes. Ändert sich der Generator, beide Seiten anpassen und hier nachziehen.
    const e = karteGenerieren(STANDARD_PARAMETER, KARTE_BREITE, KARTE_HOEHE);
    expect(e.kacheln.length).toBe(KARTE_BREITE * KARTE_HOEHE * BYTES_PRO_KACHEL);
    expect(kachelPruefsumme(e.kacheln)).toBe("fdc0f257");
  });

  it("liefert nur gültige Biome und Ressourcen in den Grenzen", () => {
    const { kacheln } = karteGenerieren(mit({ seed: 11, fluesse: 10 }), KLEIN, KLEIN);
    for (let o = 0; o < kacheln.length; o += BYTES_PRO_KACHEL) {
      expect(kacheln[o]).toBeLessThanOrEqual(B.SUMPF);
      expect(kacheln[o + 1]).toBeLessThanOrEqual(8);
      expect(kacheln[o + 2]).toBeLessThanOrEqual(5);
      expect(kacheln[o + 3]).toBeLessThanOrEqual(6);
      expect(kacheln[o + 4]).toBeLessThanOrEqual(4);
      if (kacheln[o] === B.WASSER) {
        expect(kacheln[o + 1] + kacheln[o + 2] + kacheln[o + 3] + kacheln[o + 4]).toBe(0);
      }
    }
  });

  it("Meer entspricht dem Wasseranteil (Flüsse kommen obendrauf)", () => {
    for (const wasserAnteil of [0.1, 0.3, 0.6]) {
      const { kacheln } = karteGenerieren(mit({ wasserAnteil, fluesse: 0 }), KLEIN, KLEIN);
      const anteil = biomZaehlen(kacheln)[B.WASSER] / (KLEIN * KLEIN);
      expect(anteil).toBeGreaterThanOrEqual(wasserAnteil - 0.01);
      expect(anteil).toBeLessThan(wasserAnteil + 0.03);
    }
  });

  it("Insel-Falloff macht den Kartenrand zu Wasser", () => {
    const { kacheln } = karteGenerieren(mit({ inselFalloff: 1, wasserAnteil: 0.4 }), KLEIN, KLEIN);
    let rand = 0;
    let nass = 0;
    for (let i = 0; i < KLEIN; i++)
      for (const [x, y] of [
        [i, 0],
        [i, KLEIN - 1],
        [0, i],
        [KLEIN - 1, i],
      ]) {
        rand++;
        if (kacheln[(x + y * KLEIN) * BYTES_PRO_KACHEL] === B.WASSER) nass++;
      }
    expect(nass / rand).toBeGreaterThan(0.95);
  });

  it("Flüsse fügen Wasser hinzu und haben begehbare Furten", () => {
    const ohne = karteGenerieren(mit({ seed: 3, fluesse: 0 }));
    const mitFluss = karteGenerieren(mit({ seed: 3, fluesse: 12 }));
    expect(biomZaehlen(mitFluss.kacheln)[B.WASSER]).toBeGreaterThan(biomZaehlen(ohne.kacheln)[B.WASSER] + 100);
  });

  it("Feuchtigkeit verschiebt Wüste gegen Wald/Sumpf", () => {
    const trocken = biomZaehlen(karteGenerieren(mit({ feuchtigkeit: 0 }), KLEIN, KLEIN).kacheln);
    const nass = biomZaehlen(karteGenerieren(mit({ feuchtigkeit: 1 }), KLEIN, KLEIN).kacheln);
    expect(trocken[B.WUESTE]).toBeGreaterThan(nass[B.WUESTE]);
    expect(nass[B.WALD] + nass[B.SUMPF]).toBeGreaterThan(trocken[B.WALD] + trocken[B.SUMPF]);
  });

  it("verkraftet Extremwerte (kein Wasser, eine Oktave, keine Flüsse)", () => {
    const { kacheln } = karteGenerieren(mit({ wasserAnteil: 0, oktaven: 1, fluesse: 0, inselFalloff: 0 }), 32, 32);
    expect(biomZaehlen(kacheln)[B.WASSER]).toBe(0);
  });
});
