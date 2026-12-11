// Reine Hilfsfunktionen und Beschriftungen für den Info-Tab des Editors (editor.ts) - ohne DOM
// und SDK, damit sie testbar bleiben. Die Namen-Arrays sind wie npc.ts von Hand mit den
// C#-Enums synchron zu halten: Aktion/Ausdauer (Einblick.cs), Ernaehrung (Npcs.cs).

import { NPC_ART_NAMES } from "./npc";

export const AKTION_NAMEN = [
  "wartet auf Tick",
  "nichts",
  "wandert",
  "verteidigt Gruppe",
  "flieht vor Angreifer",
  "flieht",
  "jagt",
  "frisst Kräuter",
  "sucht Futter",
  "auf Streifzug",
  "kehrt zur Gruppe zurück",
  "jagt mit dem Rudel",
  "geht zum Bau (paarungsbereit)",
  "sucht einen Bauplatz",
  "meditiert (sammelt Qi)",
  "spendet Qi",
];

export const AUSDAUER_NAMEN = ["kann nicht sprinten", "erholt", "sprintet", "erschöpft"];

export const ERNAEHRUNG_NAMEN = ["keine", "Pflanzen", "Fleisch", "Allesfresser"];

/**
 * Editor-Farbe je NpcArt (Karte, Palette, Tabellen). Kräftig und gegen die Biomfarben aus
 * world.ts abgesetzt (Grün, Blau, Beige, Grau).
 */
export const NPC_ART_FARBEN = [
  "#ffd23f", // Hase: gelb
  "#e01e2d", // Wolf: rot
  "#ff4fd8", // Mensch: magenta
];

export type Form = "kreis" | "dreieck";

/** NPCs sind Kreise, Spieler Dreiecke. */
export const NPC_FORM: Form = "kreis";
export const SPIELER_FORM: Form = "dreieck";
export const SPIELER_FARBE = "#ffffff";

export function npcFarbe(art: number): string {
  return NPC_ART_FARBEN[art] ?? "#888888";
}

/** Relative Helligkeit (0..1) einer #rrggbb-Farbe, für Schrift- und Randfarbe. */
export function helligkeit(hex: string): number {
  const m = /^#([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2})$/i.exec(hex);
  if (!m) return 0.5;
  const [r, g, b] = [m[1], m[2], m[3]].map((h) => parseInt(h, 16) / 255);
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

/** Kontrastfarbe für Text/Rand auf der Farbe hex. */
export function kontrast(hex: string): string {
  return helligkeit(hex) > 0.5 ? "#000000" : "#ffffff";
}

export function name(liste: readonly string[], index: number): string {
  return liste[index] ?? `#${index}`;
}

/** Bitmaske über NpcArt (wie Maske() in Npcs.cs) -> Artnamen. */
export function artenAusMaske(maske: number): string[] {
  const namen: string[] = [];
  for (let art = 0; art < NPC_ART_NAMES.length; art++) {
    if (maske & (1 << art)) namen.push(NPC_ART_NAMES[art]);
  }
  return namen;
}

/** Sekunden -> "45 s", "3 min 5 s", "2 h 10 min". */
export function formatDauer(sekunden: number): string {
  const s = Math.max(0, Math.round(sekunden));
  if (s < 60) return `${s} s`;
  if (s < 3600) {
    const rest = s % 60;
    return rest ? `${Math.floor(s / 60)} min ${rest} s` : `${s / 60} min`;
  }
  const min = Math.floor((s % 3600) / 60);
  return min ? `${Math.floor(s / 3600)} h ${min} min` : `${s / 3600} h`;
}

export interface VerlaufZeile {
  zeitUs: bigint;
  bestand: number[];
  geboren: number[];
  verhungert: number[];
  altersschwach: number[];
  gerissen: number[];
  durchSpieler: number[];
}

export interface Summen {
  geboren: number[];
  verhungert: number[];
  altersschwach: number[];
  gerissen: number[];
  durchSpieler: number[];
  zeilen: number;
}

/**
 * Summiert die Zähler der Verlaufszeilen der letzten `fensterMin` Minuten (relativ zur
 * neuesten Zeile). Jede Zeile zählt seit der vorigen, also etwa eine Minute.
 */
export function verlaufSummieren(zeilen: readonly VerlaufZeile[], fensterMin: number, arten: number): Summen {
  const leer = (): number[] => new Array<number>(arten).fill(0);
  const summen: Summen = {
    geboren: leer(),
    verhungert: leer(),
    altersschwach: leer(),
    gerissen: leer(),
    durchSpieler: leer(),
    zeilen: 0,
  };
  if (zeilen.length === 0) return summen;

  let neueste = zeilen[0].zeitUs;
  for (const z of zeilen) if (z.zeitUs > neueste) neueste = z.zeitUs;
  // Halbe Minute Puffer, weil die Zeilen nicht exakt im 60-s-Raster liegen.
  const ab = neueste - BigInt(Math.round((fensterMin * 60 - 30) * 1e6));

  for (const z of zeilen) {
    if (z.zeitUs <= ab) continue;
    summen.zeilen++;
    for (let a = 0; a < arten; a++) {
      summen.geboren[a] += z.geboren[a] ?? 0;
      summen.verhungert[a] += z.verhungert[a] ?? 0;
      summen.altersschwach[a] += z.altersschwach[a] ?? 0;
      summen.gerissen[a] += z.gerissen[a] ?? 0;
      summen.durchSpieler[a] += z.durchSpieler[a] ?? 0;
    }
  }
  return summen;
}

/**
 * Index des nächsten Punkts zu (wx, wy) innerhalb von maxAbstand (euklidisch, in Kacheln),
 * sonst -1. Punkte sind Kachelmittelpunkte.
 */
export function naechsterPunkt(
  punkte: ReadonlyArray<{ x: number; y: number }>,
  wx: number,
  wy: number,
  maxAbstand: number
): number {
  let best = -1;
  let bestD2 = maxAbstand * maxAbstand;
  for (let i = 0; i < punkte.length; i++) {
    const dx = punkte[i].x - wx;
    const dy = punkte[i].y - wy;
    const d2 = dx * dx + dy * dy;
    if (d2 <= bestD2) {
      best = i;
      bestD2 = d2;
    }
  }
  return best;
}

/** Werte -> Polylinien-Punkte in einem Rechteck breite×hoehe (y nach unten, Maximum oben). */
export function sparklinePunkte(werte: readonly number[], breite: number, hoehe: number): Array<[number, number]> {
  if (werte.length === 0) return [];
  const max = Math.max(1, ...werte);
  const schritt = werte.length > 1 ? breite / (werte.length - 1) : 0;
  return werte.map((w, i) => [i * schritt, hoehe - (w / max) * hoehe]);
}

export function escapeHtml(text: string): string {
  return text
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&#39;");
}
