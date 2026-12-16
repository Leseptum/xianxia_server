// Herrschaftsgebiete als Kachelraster (rein, ohne SDK/DOM, getestet in herrschaftsKarte.test.ts).
// Jedes Langhaus beansprucht die Kacheln in GEBIET_RADIUS um sich (Chebyshev); liegt eine Kachel bei
// mehreren Langhäusern, gehört sie dem nächsten (gleich nah: der zuerst übergebenen Quelle). Freie Familien
// sind auch Quellen (besitzer FREI): ihr Umland zählt zu keiner Herrschaft, statt dem Nachbarn zuzufallen.

/** Kacheln um ein Langhaus, die zum Gebiet zählen. Langhaus-Abstand der Menschen ist 6 (Herrscher-Umland
 *  dichter), die Herausforderungs-Reichweite 18 (HERRSCHAFT_REICHWEITE) wäre als Fläche viel zu groß. */
export const GEBIET_RADIUS = 6;

/** Besitzer-Werte im Raster: >= 0 = Index der Herrschaft, FREI = Umland einer freien Familie, KEINER = niemand. */
export const FREI = -1;
export const KEINER = -2;

export interface GebietsQuelle {
  x: number;
  y: number;
  /** Kacheln nach rechts (Langhaus 2). */
  breite: number;
  besitzer: number;
}

/** Besitzer je Kachel (Index x + y·breite) per Breitensuche über 8 Nachbarn ab allen Langhauskacheln zugleich. */
export function herrschaftsGebiete(breite: number, hoehe: number, quellen: readonly GebietsQuelle[], radius = GEBIET_RADIUS): Int32Array {
  const besitzer = new Int32Array(breite * hoehe).fill(KEINER);
  const abstand = new Int32Array(breite * hoehe).fill(-1);
  const schlange = new Int32Array(breite * hoehe);
  let kopf = 0;
  let ende = 0;
  for (const q of quellen) {
    for (let dx = 0; dx < q.breite; dx++) {
      const x = q.x + dx;
      if (x < 0 || x >= breite || q.y < 0 || q.y >= hoehe) continue;
      const i = x + q.y * breite;
      if (abstand[i] === 0) continue;
      abstand[i] = 0;
      besitzer[i] = q.besitzer;
      schlange[ende++] = i;
    }
  }
  while (kopf < ende) {
    const i = schlange[kopf++];
    const d = abstand[i];
    if (d >= radius) continue;
    const x = i % breite;
    const y = (i - x) / breite;
    for (let ny = y - 1; ny <= y + 1; ny++) {
      if (ny < 0 || ny >= hoehe) continue;
      for (let nx = x - 1; nx <= x + 1; nx++) {
        if (nx < 0 || nx >= breite) continue;
        const n = nx + ny * breite;
        if (abstand[n] !== -1) continue;
        abstand[n] = d + 1;
        besitzer[n] = besitzer[i];
        schlange[ende++] = n;
      }
    }
  }
  return besitzer;
}

/** RGBA-Pixel (eine Kachel = ein Pixel): Gebiet halbdurchsichtig in der Farbe seiner Herrschaft, Grenzkacheln
 *  (ein 4-Nachbar gehört jemand anderem) kräftiger. FREI und KEINER bleiben durchsichtig. */
export function gebietsPixel(besitzer: Int32Array, breite: number, hoehe: number, farben: ReadonlyArray<readonly [number, number, number]>): Uint8ClampedArray<ArrayBuffer> {
  const px = new Uint8ClampedArray(breite * hoehe * 4);
  for (let y = 0; y < hoehe; y++) {
    for (let x = 0; x < breite; x++) {
      const i = x + y * breite;
      const b = besitzer[i];
      if (b < 0) continue;
      const grenze =
        (x > 0 && besitzer[i - 1] !== b) ||
        (x < breite - 1 && besitzer[i + 1] !== b) ||
        (y > 0 && besitzer[i - breite] !== b) ||
        (y < hoehe - 1 && besitzer[i + breite] !== b);
      const [r, g, bl] = farben[b] ?? [255, 255, 255];
      px[i * 4] = r;
      px[i * 4 + 1] = g;
      px[i * 4 + 2] = bl;
      px[i * 4 + 3] = grenze ? 210 : 70;
    }
  }
  return px;
}

/** Feste Farbe je Herrscher (aus der NpcId gestreut), damit eine Herrschaft ihre Farbe behält, wenn andere
 *  entstehen oder zerfallen. Kräftig und hell genug für alle Böden. */
export function herrschaftsFarbe(herrscherId: bigint): [number, number, number] {
  const n = Number(BigInt.asUintN(32, herrscherId * 2654435761n));
  const farbton = (n % 360) / 360;
  const saettigung = 0.75 + ((n >>> 9) % 20) / 100;
  const hell = 0.5 + ((n >>> 17) % 15) / 100;
  return hslZuRgb(farbton, saettigung, hell);
}

export function rgbCss([r, g, b]: readonly [number, number, number]): string {
  return `rgb(${r}, ${g}, ${b})`;
}

function hslZuRgb(h: number, s: number, l: number): [number, number, number] {
  const q = l < 0.5 ? l * (1 + s) : l + s - l * s;
  const p = 2 * l - q;
  const kanal = (t: number) => {
    if (t < 0) t += 1;
    if (t > 1) t -= 1;
    if (t < 1 / 6) return p + (q - p) * 6 * t;
    if (t < 1 / 2) return q;
    if (t < 2 / 3) return p + (q - p) * (2 / 3 - t) * 6;
    return p;
  };
  return [Math.round(kanal(h + 1 / 3) * 255), Math.round(kanal(h) * 255), Math.round(kanal(h - 1 / 3) * 255)];
}
