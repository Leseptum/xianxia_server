// Kartengenerator: Höhe + Feuchtigkeit -> Biome, Flüsse/Seen, Ressourcen in Clustern.
//
// Reine Logik ohne SDK/DOM-Abhängigkeit (auch von scripts/karten_vorschau.mjs direkt unter Node
// geladen) - deshalb keine Imports. 1:1-Port in kern/Welt/Kartengenerator.cs (dort für Init,
// die Standardkarte): gleiche Reihenfolge der Operationen, nur double-Arithmetik (+, -, *, /,
// floor, sqrt - alles IEEE-exakt in V8 wie in WASM), eigener PRNG (Mulberry32) statt
// System.Random/Math.random, Schwellen über sortierte double-Arrays statt Rängen (Gleichstände
// sind damit egal). Der Editor schickt die fertigen Kacheln trotzdem als Bytes (KarteSpeichern),
// gespeichert wird also genau, was die Vorschau zeigt.

export const KARTE_BREITE = 256;
export const KARTE_HOEHE = 256;
export const BYTES_PRO_KACHEL = 5; // biom, kraeuter, spirit_stones, holz, erz

// Biom-Bytes wie das Biom-Enum in kern/Welt/Gelaende.cs.
export const B = { WASSER: 0, STRAND: 1, EBENE: 2, WALD: 3, BERG: 4, SCHNEE: 5, WUESTE: 6, SUMPF: 7 } as const;

export interface KartenParameter {
  seed: number; // int32
  wasserAnteil: number; // 0..0.9: Anteil Meer (Quantil, exakt)
  skala: number; // Rauschfrequenz pro Kachel, klein = große Kontinente
  oktaven: number; // 1..8
  persistenz: number; // 0.2..0.8: Amplitudenfaktor pro Oktave, groß = zerklüftet
  inselFalloff: number; // 0 = Land bis zum Rand, 1 = deutliche Insel
  feuchtigkeit: number; // 0 = trocken (viel Wüste), 0.5 neutral, 1 = nass (viel Wald/Sumpf)
  fluesse: number; // Anzahl Flüsse, 0..16
}

export const STANDARD_PARAMETER: KartenParameter = {
  seed: 42,
  wasserAnteil: 0.3,
  skala: 0.012,
  oktaven: 6,
  persistenz: 0.5,
  inselFalloff: 0.3,
  feuchtigkeit: 0.5,
  fluesse: 6,
};

export const PARAMETER_GRENZEN = {
  wasserAnteil: [0, 0.9],
  skala: [0.002, 0.2],
  oktaven: [1, 8],
  persistenz: [0.2, 0.8],
  inselFalloff: [0, 1],
  feuchtigkeit: [0, 1],
  fluesse: [0, 16],
} as const;

// Feste Generator-Konstanten (gleich in kern/Welt/Kartengenerator.cs).
const LACUNARITY = 2.0;
const GRAT_STAERKE = 0.8; // wie stark Grat-Rauschen Gebirgsketten aufwirft
const SCHNEE_ANTEIL = 0.03; // Anteile am Land (Quantile der Höhe)
const BERG_ANTEIL = 0.1; // unter dem Schnee
const HOCHLAND_ANTEIL = 0.17; // unter dem Berg: kein Sumpf, keine Wüste
const SUMPF_HOEHE = 0.35; // Sumpf nur im unteren Anteil des Landes
const FEUCHTE_NAEHE = 24; // Kacheln: Wassernähe macht feucht bis zu dieser Entfernung
const FLUSS_ABSTAND = 28; // Mindestabstand zwischen Flussquellen
const SEE_MAX = 260; // größter See, den eine Senke am Flusslauf füllt
const FURT_ABSTAND = 12; // jede n-te Flusskachel bleibt begehbar (Strand)

/** Mulberry32 - 32-bit-Zustand, identisch in C# (uint-Arithmetik). Liefert [0, 1). */
export class Zufall {
  private a: number;
  constructor(seed: number) {
    this.a = seed | 0;
  }
  naechste(): number {
    this.a = (this.a + 0x6d2b79f5) | 0;
    let t = Math.imul(this.a ^ (this.a >>> 15), 1 | this.a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  }
  /** Ganzzahl in [0, n). */
  ganz(n: number): number {
    return Math.floor(this.naechste() * n);
  }
}

/** Abgeleiteter Seed für Teil-Rauschfelder (int32-Überlauf wie unchecked in C#). */
function teilSeed(seed: number, k: number): number {
  return (seed + Math.imul(k, 7919)) | 0;
}

function permutation(seed: number): Int32Array {
  const p = new Int32Array(256);
  for (let i = 0; i < 256; i++) p[i] = i;
  const z = new Zufall(seed);
  for (let i = 255; i > 0; i--) {
    const j = z.ganz(i + 1);
    const t = p[i];
    p[i] = p[j];
    p[j] = t;
  }
  const perm = new Int32Array(512);
  for (let i = 0; i < 512; i++) perm[i] = p[i & 255];
  return perm;
}

function fade(t: number): number {
  return t * t * t * (t * (t * 6 - 15) + 10);
}

function lerp(a: number, b: number, t: number): number {
  return a + t * (b - a);
}

function grad(hash: number, x: number, y: number): number {
  const h = hash & 7;
  const u = h < 4 ? x : y;
  const v = h < 4 ? y : x;
  return ((h & 1) === 0 ? u : -u) + ((h & 2) === 0 ? v : -v);
}

function noise2d(perm: Int32Array, x: number, y: number): number {
  const fx = Math.floor(x);
  const fy = Math.floor(y);
  const xi = fx & 255;
  const yi = fy & 255;
  const xf = x - fx;
  const yf = y - fy;
  const u = fade(xf);
  const v = fade(yf);
  const aa = perm[perm[xi] + yi];
  const ab = perm[perm[xi] + yi + 1];
  const ba = perm[perm[xi + 1] + yi];
  const bb = perm[perm[xi + 1] + yi + 1];
  return lerp(lerp(grad(aa, xf, yf), grad(ba, xf - 1, yf), u), lerp(grad(ab, xf, yf - 1), grad(bb, xf - 1, yf - 1), u), v);
}

/** Fraktales Rauschen, normiert auf die Amplitudensumme (grob -0.7..0.7). */
function fbm(perm: Int32Array, x: number, y: number, oktaven: number, persistenz: number): number {
  let wert = 0;
  let amplitude = 1;
  let frequenz = 1;
  let summe = 0;
  for (let i = 0; i < oktaven; i++) {
    wert += noise2d(perm, x * frequenz, y * frequenz) * amplitude;
    summe += amplitude;
    amplitude *= persistenz;
    frequenz *= LACUNARITY;
  }
  return wert / summe;
}

function klemme01(v: number): number {
  return v < 0 ? 0 : v > 1 ? 1 : v;
}

function glatt(a: number, b: number, v: number): number {
  const t = klemme01((v - a) / (b - a));
  return t * t * (3 - 2 * t);
}

/** Wert am Quantil q (0..1) eines aufsteigend sortierten Arrays. */
function quantil(sortiert: Float64Array, q: number): number {
  const n = sortiert.length;
  if (n === 0) return 0;
  let i = Math.floor(klemme01(q) * (n - 1));
  if (i < 0) i = 0;
  if (i > n - 1) i = n - 1;
  return sortiert[i];
}

function sortiertKopie(werte: Float64Array): Float64Array {
  const s = Float64Array.from(werte);
  s.sort();
  return s;
}

/** Binärer Min-Heap über (Wert, Index) - der Index macht die Ordnung total und damit die
 * Abarbeitung unabhängig von der Heap-Implementierung (C# nutzt dieselbe). */
class Heap {
  private werte: number[] = [];
  private idx: number[] = [];
  get groesse(): number {
    return this.idx.length;
  }
  private kleiner(a: number, b: number): boolean {
    const wa = this.werte[a];
    const wb = this.werte[b];
    return wa < wb || (wa === wb && this.idx[a] < this.idx[b]);
  }
  private tausch(a: number, b: number): void {
    const w = this.werte[a];
    this.werte[a] = this.werte[b];
    this.werte[b] = w;
    const i = this.idx[a];
    this.idx[a] = this.idx[b];
    this.idx[b] = i;
  }
  push(wert: number, index: number): void {
    this.werte.push(wert);
    this.idx.push(index);
    let k = this.idx.length - 1;
    while (k > 0) {
      const p = (k - 1) >> 1;
      if (!this.kleiner(k, p)) break;
      this.tausch(k, p);
      k = p;
    }
  }
  pop(): number {
    const oben = this.idx[0];
    const letzter = this.idx.length - 1;
    this.tausch(0, letzter);
    this.werte.pop();
    this.idx.pop();
    let k = 0;
    const n = this.idx.length;
    for (;;) {
      const l = 2 * k + 1;
      const r = l + 1;
      let m = k;
      if (l < n && this.kleiner(l, m)) m = l;
      if (r < n && this.kleiner(r, m)) m = r;
      if (m === k) break;
      this.tausch(k, m);
      k = m;
    }
    return oben;
  }
}

const DX4 = [1, -1, 0, 0];
const DY4 = [0, 0, 1, -1];

/** Chebyshev-Abstand (8er-Nachbarschaft) jeder Kachel zur nächsten Quelle, gekappt bei `max`. */
function abstandZu(quelle: Uint8Array, w: number, h: number, max: number): Int32Array {
  const n = w * h;
  const dist = new Int32Array(n).fill(max);
  const schlange = new Int32Array(n);
  let kopf = 0;
  let ende = 0;
  for (let i = 0; i < n; i++)
    if (quelle[i]) {
      dist[i] = 0;
      schlange[ende++] = i;
    }
  while (kopf < ende) {
    const i = schlange[kopf++];
    const d = dist[i] + 1;
    if (d >= max) continue;
    const x = i % w;
    const y = (i - x) / w;
    for (let dy = -1; dy <= 1; dy++)
      for (let dx = -1; dx <= 1; dx++) {
        const nx = x + dx;
        const ny = y + dy;
        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
        const j = nx + ny * w;
        if (dist[j] <= d) continue;
        dist[j] = d;
        schlange[ende++] = j;
      }
  }
  return dist;
}

export interface KartenErgebnis {
  breite: number;
  hoehe: number;
  /** BYTES_PRO_KACHEL Bytes pro Kachel, Index x + y*breite - Format von KarteSpeichern. */
  kacheln: Uint8Array;
  /** Normierte Höhe 0..1 pro Kachel (WorldTile.NoiseWert). */
  hoehenwerte: Float64Array;
}

export function karteGenerieren(p: KartenParameter, breite = KARTE_BREITE, hoehe = KARTE_HOEHE): KartenErgebnis {
  const w = breite;
  const h = hoehe;
  const n = w * h;
  const seed = p.seed | 0;
  const oktaven = Math.max(1, Math.min(8, Math.floor(p.oktaven)));

  const permHoehe = permutation(seed);
  const permGrat = permutation(teilSeed(seed, 1));
  const permFeuchte = permutation(teilSeed(seed, 2));
  const permKraut = permutation(teilSeed(seed, 3));
  const permHolz = permutation(teilSeed(seed, 4));
  const permErz = permutation(teilSeed(seed, 5));
  const permStein = permutation(teilSeed(seed, 6));
  const zufall = new Zufall(teilSeed(seed, 7));

  // ---- 1. Höhe: fBm + Grat-Rauschen (Gebirgsketten) - Insel-Falloff, normiert auf 0..1
  const roh = new Float64Array(n);
  let min = Infinity;
  let max = -Infinity;
  for (let y = 0; y < h; y++)
    for (let x = 0; x < w; x++) {
      const nx = x * p.skala;
      const ny = y * p.skala;
      const basis = fbm(permHoehe, nx, ny, oktaven, p.persistenz);
      let grat = 1 - Math.abs(fbm(permGrat, nx * 1.1 + 17.31, ny * 1.1 + 41.77, 4, 0.45) * 2.6);
      grat = klemme01(grat);
      grat = grat * grat * grat * grat;
      // Grate heben nur an, was ohnehin Land-Tendenz hat - sonst Gebirgsketten mitten im Meer.
      let v = basis + GRAT_STAERKE * grat * glatt(-0.25, 0.15, basis);
      const dx = (2 * x) / (w - 1) - 1;
      const dy = (2 * y) / (h - 1) - 1;
      // Abstand zum Rand als Superellipse (am Rand überall >= 1, sonst ragen randnahe Gipfel bei
      // vollem Falloff aus dem Meer), verrauscht - ein glattes Gefälle ließe Flüsse schnurgerade
      // zur Küste laufen und machte die Küstenlinie zum Rechteck.
      const dx2 = dx * dx;
      const dy2 = dy * dy;
      const d = Math.sqrt(Math.sqrt(dx2 * dx2 + dy2 * dy2)) + 0.25 * fbm(permFeuchte, nx * 1.7 + 71.3, ny * 1.7 + 23.9, 3, 0.5);
      v -= p.inselFalloff * 3.0 * glatt(0.4, 1.0, d);
      roh[x + y * w] = v;
      if (v < min) min = v;
      if (v > max) max = v;
    }
  const spanne = max - min > 0 ? max - min : 1;
  for (let i = 0; i < n; i++) roh[i] = (roh[i] - min) / spanne;

  const meeresspiegel = p.wasserAnteil <= 0 ? -1 : quantil(sortiertKopie(roh), p.wasserAnteil);
  const wasser = new Uint8Array(n);
  for (let i = 0; i < n; i++) wasser[i] = roh[i] <= meeresspiegel ? 1 : 0;

  // ---- 2. Flüsse und Seen: Priority-Flood vom Meer und Kartenrand aus. Jede Kachel merkt sich,
  // von wo sie erreicht wurde (abfluss) - dieser Kette folgt ein Fluss bis ins Meer, auch durch
  // Senken (gefuellt > roh), die dabei zu Seen volllaufen.
  const fluss = new Uint8Array(n); // 1 = Fluss/See (Wasser), 2 = Furt (Strand)
  const anzahlFluesse = Math.max(0, Math.min(16, Math.floor(p.fluesse)));
  if (anzahlFluesse > 0) {
    const gefuellt = new Float64Array(n);
    const abfluss = new Int32Array(n).fill(-1);
    const besucht = new Uint8Array(n);
    const heap = new Heap();
    for (let i = 0; i < n; i++) {
      const x = i % w;
      const y = (i - x) / w;
      if (wasser[i] || x === 0 || y === 0 || x === w - 1 || y === h - 1) {
        besucht[i] = 1;
        gefuellt[i] = roh[i];
        heap.push(roh[i], i);
      }
    }
    while (heap.groesse > 0) {
      const i = heap.pop();
      const x = i % w;
      const y = (i - x) / w;
      for (let k = 0; k < 4; k++) {
        const nx = x + DX4[k];
        const ny = y + DY4[k];
        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
        const j = nx + ny * w;
        if (besucht[j]) continue;
        besucht[j] = 1;
        gefuellt[j] = roh[j] > gefuellt[i] ? roh[j] : gefuellt[i];
        abfluss[j] = i;
        heap.push(gefuellt[j], j);
      }
    }

    // Quellen: Land im oberen Drittel der Landhöhen, aber unter dem Berg-Band.
    let landAnzahl = 0;
    for (let i = 0; i < n; i++) if (!wasser[i]) landAnzahl++;
    const landHoehen = new Float64Array(landAnzahl);
    for (let i = 0, k = 0; i < n; i++) if (!wasser[i]) landHoehen[k++] = roh[i];
    landHoehen.sort();
    const quelleMin = quantil(landHoehen, 0.72);
    const quelleMax = quantil(landHoehen, 1 - SCHNEE_ANTEIL - BERG_ANTEIL);

    const quellen: number[] = [];
    const flussId = new Int32Array(n); // welcher Fluss eine Kachel belegt (0 = keiner)
    for (let versuch = 0; versuch < anzahlFluesse * 60 && quellen.length < anzahlFluesse; versuch++) {
      const i = zufall.ganz(n);
      if (wasser[i] || flussId[i] !== 0 || roh[i] < quelleMin || roh[i] > quelleMax) continue;
      const x = i % w;
      const y = (i - x) / w;
      let nah = false;
      for (const q of quellen) {
        const qx = q % w;
        const qy = (q - qx) / w;
        if (Math.abs(qx - x) < FLUSS_ABSTAND && Math.abs(qy - y) < FLUSS_ABSTAND) {
          nah = true;
          break;
        }
      }
      if (nah) continue;
      quellen.push(i);
      const id = quellen.length;

      // Lauf bis zum Meer, zum Kartenrand oder in einen anderen Fluss; durch den eigenen See hindurch.
      // Ist eine Senke größer als SEE_MAX, endet der Fluss in ihr (See ohne Abfluss) - sonst liefe
      // er in der aufgefüllten, flachen Senke schnurgerade weiter.
      let laenge = 0;
      let c = i;
      while (c >= 0 && !wasser[c]) {
        if (flussId[c] !== 0 && flussId[c] !== id) break;
        if (flussId[c] === 0) {
          laenge++;
          flussId[c] = id;
          fluss[c] = laenge % FURT_ABSTAND === 0 ? 2 : 1;
          if (gefuellt[c] > roh[c] && !seeFuellen(c, gefuellt[c], id)) break;
        }
        c = abfluss[c];
      }
    }

    // Senke unterhalb des Überlaufspiegels als See: tiefste Kacheln zuerst (Heap), höchstens SEE_MAX.
    // true = die ganze Senke ist voll, der Fluss läuft am Überlauf weiter.
    function seeFuellen(start: number, spiegel: number, id: number): boolean {
      const offen = new Heap();
      const gesehen = new Set<number>([start]);
      offen.push(roh[start], start);
      let gefuellteKacheln = 0;
      while (offen.groesse > 0 && gefuellteKacheln < SEE_MAX) {
        const i = offen.pop();
        gefuellteKacheln++;
        if (flussId[i] === 0) {
          flussId[i] = id;
          fluss[i] = 1;
        }
        const x = i % w;
        const y = (i - x) / w;
        for (let k = 0; k < 4; k++) {
          const nx = x + DX4[k];
          const ny = y + DY4[k];
          if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
          const j = nx + ny * w;
          if (gesehen.has(j) || wasser[j] || roh[j] >= spiegel) continue;
          gesehen.add(j);
          offen.push(roh[j], j);
        }
      }
      return offen.groesse === 0;
    }
  }

  // ---- 3. Feuchtigkeit: eigenes Rauschfeld + Nähe zu Meer, Flüssen und Seen.
  const nass = new Uint8Array(n);
  for (let i = 0; i < n; i++) nass[i] = wasser[i] || fluss[i] === 1 ? 1 : 0;
  const wasserAbstand = abstandZu(nass, w, h, FEUCHTE_NAEHE);
  const meerAbstand = abstandZu(wasser, w, h, 3);
  const feuchte = new Float64Array(n);
  for (let y = 0; y < h; y++)
    for (let x = 0; x < w; x++) {
      const i = x + y * w;
      const f = fbm(permFeuchte, x * p.skala * 1.3 + 103.7, y * p.skala * 1.3 + 59.3, 4, 0.5);
      const naehe = 1 - wasserAbstand[i] / FEUCHTE_NAEHE;
      feuchte[i] = f + 0.45 * naehe * naehe;
    }

  // Schwellen als Quantile über das Land (ohne Flüsse) - Anteile unabhängig vom Seed.
  let landAnzahl = 0;
  for (let i = 0; i < n; i++) if (!wasser[i] && !fluss[i]) landAnzahl++;
  const landH = new Float64Array(landAnzahl);
  const landF = new Float64Array(landAnzahl);
  for (let i = 0, k = 0; i < n; i++)
    if (!wasser[i] && !fluss[i]) {
      landH[k] = roh[i];
      landF[k] = feuchte[i];
      k++;
    }
  landH.sort();
  landF.sort();
  const schneeH = quantil(landH, 1 - SCHNEE_ANTEIL);
  const bergH = quantil(landH, 1 - SCHNEE_ANTEIL - BERG_ANTEIL);
  const hochH = quantil(landH, 1 - SCHNEE_ANTEIL - BERG_ANTEIL - HOCHLAND_ANTEIL);
  const sumpfH = quantil(landH, SUMPF_HOEHE);
  const nassVerschiebung = p.feuchtigkeit - 0.5; // -0.5..0.5
  const wuesteF = quantil(landF, 0.16 - 0.3 * nassVerschiebung); // trockenster Anteil
  const waldF = quantil(landF, 0.55 - 0.4 * nassVerschiebung);
  const sumpfF = quantil(landF, 0.88 - 0.16 * nassVerschiebung);

  // ---- 4. Biome und Ressourcen
  const kacheln = new Uint8Array(n * BYTES_PRO_KACHEL);
  for (let y = 0; y < h; y++)
    for (let x = 0; x < w; x++) {
      const i = x + y * w;
      const v = roh[i];
      const m = feuchte[i];
      let biom: number;
      if (wasser[i] || fluss[i] === 1) biom = B.WASSER;
      else if (fluss[i] === 2) biom = B.STRAND;
      else if (v > schneeH) biom = B.SCHNEE;
      else if (v > bergH) biom = B.BERG;
      else if (meerAbstand[i] <= 1 && v <= sumpfH) biom = B.STRAND; // Küste
      else if (v > hochH) biom = m > waldF ? B.WALD : B.EBENE;
      else if (m <= wuesteF) biom = B.WUESTE;
      else if (m > sumpfF && v <= sumpfH) biom = B.SUMPF;
      else if (m > waldF) biom = B.WALD;
      else biom = B.EBENE;

      // Cluster-Felder 0..1 (niederfrequent) + Zufall für stochastisches Runden.
      const sx = x * p.skala * 2.5;
      const sy = y * p.skala * 2.5;
      const kraut = klemme01(0.5 + 1.6 * fbm(permKraut, sx + 7.1, sy + 3.3, 3, 0.5));
      const holz = klemme01(0.5 + 1.6 * fbm(permHolz, sx + 11.9, sy + 5.7, 3, 0.5));
      const ader = klemme01(1 - Math.abs(fbm(permErz, x * p.skala * 4 + 2.3, y * p.skala * 4 + 9.1, 2, 0.5)) * 8);
      const stein = klemme01((fbm(permStein, x * p.skala * 5 + 13.3, y * p.skala * 5 + 1.9, 2, 0.5) - 0.25) * 4);
      const r1 = zufall.naechste();
      const r2 = zufall.naechste();
      const r3 = zufall.naechste();
      const r4 = zufall.naechste();

      let kraeuter = 0;
      let holzMenge = 0;
      let erz = 0;
      let steine = 0;
      switch (biom) {
        case B.EBENE:
          kraeuter = Math.floor(2 * kraut + r1);
          holzMenge = Math.floor(2 * glatt(0.55, 0.9, holz) + r2 * 0.999);
          erz = Math.floor(2 * ader + r3 * 0.15);
          steine = Math.floor(1.5 * stein + r4 * 0.1);
          break;
        case B.WALD:
          kraeuter = Math.floor(2 + 6 * kraut + r1);
          holzMenge = Math.floor(2 + 4 * holz + r2);
          erz = Math.floor(2 * ader + r3 * 0.1);
          steine = Math.floor(2 * stein + r4 * 0.1);
          break;
        case B.SUMPF:
          kraeuter = Math.floor(1 + 4 * kraut + r1);
          holzMenge = Math.floor(holz + r2 * 0.6);
          steine = Math.floor(2 * stein + r4 * 0.15);
          break;
        case B.WUESTE:
          kraeuter = Math.floor(kraut * r1 * 1.2);
          erz = Math.floor(3 * ader + r3 * 0.3);
          steine = Math.floor(2.5 * stein + r4 * 0.1);
          break;
        case B.STRAND:
          erz = Math.floor(ader + r3 * 0.1);
          break;
        case B.BERG:
          erz = Math.floor(1 + 3 * ader + r3 * 0.999);
          steine = Math.floor(5 * stein + r4 * 0.7);
          break;
        case B.SCHNEE:
          steine = Math.floor(5 * stein + r4 * 0.999);
          break;
      }

      const o = i * BYTES_PRO_KACHEL;
      kacheln[o] = biom;
      kacheln[o + 1] = Math.min(kraeuter, 8);
      kacheln[o + 2] = Math.min(steine, 5);
      kacheln[o + 3] = Math.min(holzMenge, 6);
      kacheln[o + 4] = Math.min(erz, 4);
    }

  return { breite: w, hoehe: h, kacheln, hoehenwerte: roh };
}

/** Kompakte Prüfsumme (FNV-1a 32 bit) über die Kachel-Bytes - für Vergleiche TS <-> C#. */
export function kachelPruefsumme(kacheln: Uint8Array): string {
  let hsh = 0x811c9dc5;
  for (let i = 0; i < kacheln.length; i++) {
    hsh ^= kacheln[i];
    hsh = Math.imul(hsh, 0x01000193);
  }
  return (hsh >>> 0).toString(16).padStart(8, "0");
}
