// Reine Hilfsfunktionen für die Kartenvorschau im Editor (editor.ts) - ohne DOM und SDK,
// damit sie testbar bleiben. Generiert wird in kartengenerator.ts.

import { BYTES_PRO_KACHEL, B, PARAMETER_GRENZEN, STANDARD_PARAMETER, type KartenParameter } from "@xianxia/gemeinsam/kartengenerator";

export type VorschauModus = "biome" | "kraeuter" | "holz" | "erz";

export const BIOM_ANZAHL = 8;

type Rgb = readonly [number, number, number];

function mische(a: Rgb, b: Rgb, t: number): Rgb {
  return [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];
}

const DUNKEL: Rgb = [20, 20, 20];
const KRAUT: Rgb = [120, 255, 80];
const HOLZ: Rgb = [170, 110, 40];
const ERZ: Rgb = [255, 60, 40];
const STEIN: Rgb = [60, 240, 255];

/**
 * RGBA-Pixel (1 Pixel pro Kachel) für ImageData. "biome" zeigt die Biomfarben, die anderen
 * Modi die Menge der Ressource hell über abgedunkeltem Biom (Erz rot, Spirit Stones cyan).
 */
export function vorschauPixel(
  kacheln: Uint8Array,
  breite: number,
  hoehe: number,
  modus: VorschauModus,
  biomRgb: (biom: number) => Rgb
): Uint8ClampedArray {
  const n = breite * hoehe;
  const px = new Uint8ClampedArray(n * 4);
  for (let i = 0; i < n; i++) {
    const o = i * BYTES_PRO_KACHEL;
    const biom = kacheln[o];
    const basis = biomRgb(biom);
    let farbe: Rgb = basis;
    if (modus !== "biome") {
      const dunkel = mische(basis, DUNKEL, 0.65);
      if (biom === B.WASSER) farbe = dunkel;
      else if (modus === "kraeuter") farbe = mische(dunkel, KRAUT, Math.min(kacheln[o + 1] / 8, 1));
      else if (modus === "holz") farbe = mische(dunkel, HOLZ, Math.min(kacheln[o + 3] / 6, 1));
      else {
        farbe = mische(dunkel, ERZ, Math.min(kacheln[o + 4] / 4, 1));
        if (kacheln[o + 2] > 0) farbe = mische(farbe, STEIN, Math.min(0.35 + 0.13 * kacheln[o + 2], 1));
      }
    }
    px[i * 4] = farbe[0];
    px[i * 4 + 1] = farbe[1];
    px[i * 4 + 2] = farbe[2];
    px[i * 4 + 3] = 255;
  }
  return px;
}

/** Anteil je Biom-Byte (0..1), Index = Biom. */
export function biomAnteile(kacheln: Uint8Array): number[] {
  const anzahl = new Array<number>(BIOM_ANZAHL).fill(0);
  const n = kacheln.length / BYTES_PRO_KACHEL;
  for (let i = 0; i < n; i++) {
    const b = kacheln[i * BYTES_PRO_KACHEL];
    if (b < BIOM_ANZAHL) anzahl[b]++;
  }
  return anzahl.map((a) => (n > 0 ? a / n : 0));
}

function klemme(v: number, [min, max]: readonly [number, number]): number {
  return Math.min(Math.max(v, min), max);
}

/**
 * Reglerwerte -> gültige Parameter: geklemmt auf PARAMETER_GRENZEN, Ganzzahlen gerundet,
 * Unlesbares (NaN) fällt auf den Standardwert zurück.
 */
export function parameterBereinigen(roh: Partial<Record<keyof KartenParameter, number>>): KartenParameter {
  const wert = (k: keyof KartenParameter) => {
    const v = roh[k];
    return v === undefined || Number.isNaN(v) ? STANDARD_PARAMETER[k] : v;
  };
  return {
    seed: Math.trunc(wert("seed")) | 0,
    wasserAnteil: klemme(wert("wasserAnteil"), PARAMETER_GRENZEN.wasserAnteil),
    skala: klemme(wert("skala"), PARAMETER_GRENZEN.skala),
    oktaven: Math.round(klemme(wert("oktaven"), PARAMETER_GRENZEN.oktaven)),
    persistenz: klemme(wert("persistenz"), PARAMETER_GRENZEN.persistenz),
    inselFalloff: klemme(wert("inselFalloff"), PARAMETER_GRENZEN.inselFalloff),
    feuchtigkeit: klemme(wert("feuchtigkeit"), PARAMETER_GRENZEN.feuchtigkeit),
    fluesse: Math.round(klemme(wert("fluesse"), PARAMETER_GRENZEN.fluesse)),
  };
}

export function gleicheParameter(a: KartenParameter, b: KartenParameter): boolean {
  return (Object.keys(a) as (keyof KartenParameter)[]).every((k) => a[k] === b[k]);
}

/**
 * WorldMeta speichert WasserAnteil/Skala als float32 - auf die Reglergenauigkeit runden, damit
 * "Werte der Karte laden" wieder dieselbe Vorschau ergibt.
 */
export function gerundet(v: number, stellen: number): number {
  return Number(v.toFixed(stellen));
}
