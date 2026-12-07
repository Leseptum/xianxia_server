#!/usr/bin/env node
// Kartenvorschau ohne Server: rendert Karten aus web_client/src/kartengenerator.ts als PNG.
// Braucht Node >= 22.18/23.6 (lädt .ts direkt, Type-Stripping).
//
//   node scripts/karten_vorschau.mjs [ausgabe-dir] [--seeds 42,7,1234] [--param key=wert ...] [--varianten]
//
// Pro Karte ein PNG mit vier Feldern nebeneinander: Biome | Kräuter | Holz | Erz (rot) + Spirit
// Stones (cyan). Ohne --seeds: 42, 7, 1234, 99. --varianten rendert zusätzlich Seed 42 mit
// abweichenden Reglern (kein Falloff, trocken, nass, zerklüftet, viele Flüsse).
import { writeFileSync, mkdirSync } from "node:fs";
import { deflateSync } from "node:zlib";
import { join } from "node:path";
import {
  karteGenerieren,
  STANDARD_PARAMETER,
  BYTES_PRO_KACHEL,
  B,
  kachelPruefsumme,
} from "../web_client/src/kartengenerator.ts";

const FARBEN = {
  [B.WASSER]: [40, 90, 200],
  [B.STRAND]: [230, 210, 150],
  [B.EBENE]: [140, 200, 90],
  [B.WALD]: [40, 110, 50],
  [B.BERG]: [120, 120, 125],
  [B.SCHNEE]: [240, 240, 245],
  [B.WUESTE]: [214, 172, 92],
  [B.SUMPF]: [74, 112, 98],
};
const NAMEN = ["Wasser", "Strand", "Ebene", "Wald", "Berg", "Schnee", "Wüste", "Sumpf"];

const args = process.argv.slice(2);
let ausgabe = "karten_vorschau";
let seeds = [42, 7, 1234, 99];
let varianten = false;
const param = {};
for (let i = 0; i < args.length; i++) {
  const a = args[i];
  if (a === "--seeds") seeds = args[++i].split(",").map(Number);
  else if (a === "--param") {
    const [k, v] = args[++i].split("=");
    param[k] = Number(v);
  } else if (a === "--varianten") varianten = true;
  else ausgabe = a;
}
mkdirSync(ausgabe, { recursive: true });

const crcTabelle = new Int32Array(256).map((_, n) => {
  let c = n;
  for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c;
});
function crc32(buf) {
  let c = -1;
  for (const b of buf) c = crcTabelle[(c ^ b) & 255] ^ (c >>> 8);
  return (c ^ -1) >>> 0;
}
function chunk(typ, daten) {
  const len = Buffer.alloc(4);
  len.writeUInt32BE(daten.length);
  const td = Buffer.concat([Buffer.from(typ), daten]);
  const crc = Buffer.alloc(4);
  crc.writeUInt32BE(crc32(td));
  return Buffer.concat([len, td, crc]);
}
function png(breite, hoehe, rgb) {
  const roh = Buffer.alloc((breite * 3 + 1) * hoehe);
  for (let y = 0; y < hoehe; y++) {
    roh[y * (breite * 3 + 1)] = 0;
    rgb.copy(roh, y * (breite * 3 + 1) + 1, y * breite * 3, (y + 1) * breite * 3);
  }
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(breite, 0);
  ihdr.writeUInt32BE(hoehe, 4);
  ihdr[8] = 8;
  ihdr[9] = 2;
  return Buffer.concat([
    Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
    chunk("IHDR", ihdr),
    chunk("IDAT", deflateSync(roh)),
    chunk("IEND", Buffer.alloc(0)),
  ]);
}

function mische(a, b, t) {
  return [0, 1, 2].map((k) => Math.round(a[k] + (b[k] - a[k]) * t));
}

function rendern(ergebnis, datei) {
  const { breite: w, hoehe: h, kacheln } = ergebnis;
  const S = 2; // Pixel pro Kachel
  const felder = 4;
  const rand = 6;
  const bw = felder * w * S + (felder - 1) * rand;
  const bh = h * S;
  const rgb = Buffer.alloc(bw * bh * 3, 30);
  const setze = (feld, x, y, farbe) => {
    for (let sy = 0; sy < S; sy++)
      for (let sx = 0; sx < S; sx++) {
        const px = feld * (w * S + rand) + x * S + sx;
        const o = ((y * S + sy) * bw + px) * 3;
        rgb[o] = farbe[0];
        rgb[o + 1] = farbe[1];
        rgb[o + 2] = farbe[2];
      }
  };
  for (let y = 0; y < h; y++)
    for (let x = 0; x < w; x++) {
      const o = (x + y * w) * BYTES_PRO_KACHEL;
      const biom = kacheln[o];
      const basis = FARBEN[biom];
      const dunkel = mische(basis, [20, 20, 20], 0.65);
      setze(0, x, y, basis);
      setze(1, x, y, biom === B.WASSER ? dunkel : mische(dunkel, [120, 255, 80], kacheln[o + 1] / 8));
      setze(2, x, y, biom === B.WASSER ? dunkel : mische(dunkel, [170, 110, 40], kacheln[o + 3] / 6));
      let f = biom === B.WASSER ? dunkel : mische(dunkel, [255, 60, 40], kacheln[o + 4] / 4);
      if (kacheln[o + 2] > 0) f = mische(f, [60, 240, 255], 0.35 + 0.13 * kacheln[o + 2]);
      setze(3, x, y, f);
    }
  writeFileSync(datei, png(bw, bh, rgb));
}

function statistik(ergebnis) {
  const anzahl = new Array(8).fill(0);
  const n = ergebnis.breite * ergebnis.hoehe;
  for (let i = 0; i < n; i++) anzahl[ergebnis.kacheln[i * BYTES_PRO_KACHEL]]++;
  return anzahl.map((a, b) => `${NAMEN[b]} ${((a / n) * 100).toFixed(1)}%`).join(", ");
}

const auftraege = seeds.map((seed) => ({ name: `seed${seed}`, p: { ...STANDARD_PARAMETER, ...param, seed } }));
if (varianten) {
  const basis = { ...STANDARD_PARAMETER, ...param, seed: seeds[0] };
  auftraege.push(
    { name: "v_ohne_falloff", p: { ...basis, inselFalloff: 0 } },
    { name: "v_trocken", p: { ...basis, feuchtigkeit: 0.1 } },
    { name: "v_nass", p: { ...basis, feuchtigkeit: 0.9 } },
    { name: "v_zerklueftet", p: { ...basis, persistenz: 0.65, skala: 0.02 } },
    { name: "v_viele_fluesse", p: { ...basis, fluesse: 14 } },
    { name: "v_alt_skala", p: { ...basis, skala: 0.035, inselFalloff: 0, fluesse: 0 } }
  );
}

for (const { name, p } of auftraege) {
  const t0 = performance.now();
  const ergebnis = karteGenerieren(p);
  const ms = (performance.now() - t0).toFixed(0);
  const datei = join(ausgabe, `${name}.png`);
  rendern(ergebnis, datei);
  console.log(`${datei}  (${ms} ms, Prüfsumme ${kachelPruefsumme(ergebnis.kacheln)})`);
  console.log(`  ${JSON.stringify(p)}`);
  console.log(`  ${statistik(ergebnis)}`);
}
