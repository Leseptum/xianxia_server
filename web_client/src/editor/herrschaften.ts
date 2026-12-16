// Herrschaften der aktuellen Karte aus dem Client-Cache (Tabellen lehen, bau, npc): Gebiete als Bild,
// Lehenslinien von jedem Langhaus zum Langhaus des Herrschers, Abfrage für die Hover-Zeile. Das Gebietsbild
// wird nur neu gebaut, wenn sich Lehen/Baue, Karte oder Ansicht geändert haben (herrschaftenVeraltet).
import { CHARAKTERZUG_NAMEN, NPC_ART_MENSCH } from "@xianxia/gemeinsam/npc";
import { FREI, gebietsPixel, herrschaftsFarbe, herrschaftsGebiete, rgbCss, type GebietsQuelle } from "./herrschaftsKarte";
import { BAU_BREITE } from "./konstanten";
import { ed } from "./zustand";

export interface Herrschaft {
  herrscherId: bigint;
  familien: bigint[];
  farbe: [number, number, number];
}

interface Stand {
  mapId: number;
  ansicht: string;
  herrschaften: Herrschaft[];
  besitzer: Int32Array;
  bild: HTMLCanvasElement;
}

let stand: Stand | null = null;
let veraltet = true;

/** Von den Zeilen-Callbacks (lehen, bau) gerufen. */
export function herrschaftenVeraltet(): void {
  veraltet = true;
}

/** Herrschaften der Karte (nach der Ansicht gefiltert), stabil nach HerrscherId sortiert. */
function herrschaftenLesen(): Herrschaft[] {
  const familien = new Map<bigint, bigint[]>();
  for (const l of ed.connection!.db.lehen.iter()) {
    if (l.mapId !== ed.currentMapId) continue;
    const liste = familien.get(l.herrscherId);
    if (liste) liste.push(l.gruppeId);
    else familien.set(l.herrscherId, [l.gruppeId]);
  }
  const mindestens = ed.herrschaften === "mehrere" ? 2 : 1;
  return [...familien]
    .filter(([, f]) => f.length >= mindestens)
    .sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))
    .map(([herrscherId, f]) => ({ herrscherId, familien: f, farbe: herrschaftsFarbe(herrscherId) }));
}

function aktualisieren(): Stand | null {
  const grid = ed.worldGrid;
  if (!grid || ed.currentMapId === null) return null;
  if (!veraltet && stand && stand.mapId === ed.currentMapId && stand.ansicht === ed.herrschaften) return stand;
  veraltet = false;

  const herrschaften = herrschaftenLesen();
  const index = new Map<bigint, number>(); // GruppeId -> Index der Herrschaft
  herrschaften.forEach((h, i) => h.familien.forEach((g) => index.set(g, i)));
  // Alle Langhäuser der Karte sind Quellen; Familien ohne (gezeigte) Herrschaft halten ihr Umland frei.
  const quellen: GebietsQuelle[] = [];
  for (const bau of ed.connection!.db.bau.iter()) {
    if (bau.mapId !== ed.currentMapId || bau.art !== NPC_ART_MENSCH) continue;
    quellen.push({ x: bau.x, y: bau.y, breite: BAU_BREITE[bau.art] ?? 1, besitzer: index.get(bau.gruppeId) ?? FREI });
  }
  quellen.sort((a, b) => a.y - b.y || a.x - b.x); // gleich nahe Kacheln unabhängig von der Cache-Reihenfolge
  const besitzer = herrschaftsGebiete(grid.breite, grid.hoehe, quellen);

  const bild = stand?.bild ?? document.createElement("canvas");
  bild.width = grid.breite;
  bild.height = grid.hoehe;
  const pixel = gebietsPixel(besitzer, grid.breite, grid.hoehe, herrschaften.map((h) => h.farbe));
  bild.getContext("2d")!.putImageData(new ImageData(pixel, grid.breite, grid.hoehe), 0, 0);
  stand = { mapId: ed.currentMapId, ansicht: ed.herrschaften, herrschaften, besitzer, bild };
  return stand;
}

/** Gebiete, Lehenslinien (Langhaus jeder Familie -> Langhaus des Herrschers) und Herrscher-Langhäuser. */
export function drawHerrschaften(): void {
  if (ed.herrschaften === "aus") return;
  const s = aktualisieren();
  if (!s || s.herrschaften.length === 0) return;
  const c = ed.ctx!;
  c.imageSmoothingEnabled = false;
  c.drawImage(s.bild, 0, 0, s.bild.width, s.bild.height, 0, 0, ed.canvas!.width, ed.canvas!.height);

  const mitte = (bau: { x: number; y: number; art: number }) => ({
    x: bau.x * ed.scale + ((BAU_BREITE[bau.art] ?? 1) * ed.scale) / 2,
    y: bau.y * ed.scale + ed.scale / 2,
  });
  for (const h of s.herrschaften) {
    const herrscher = ed.connection!.db.npc.NpcId.find(h.herrscherId);
    const sitz = herrscher && herrscher.gruppeId !== 0n ? ed.connection!.db.bau.GruppeId.find(herrscher.gruppeId) : undefined;
    if (!sitz) continue;
    const ziel = mitte(sitz);
    const farbe = rgbCss(h.farbe);
    if (h.familien.length > 1) {
      c.beginPath();
      for (const g of h.familien) {
        if (g === herrscher!.gruppeId) continue;
        const bau = ed.connection!.db.bau.GruppeId.find(g);
        if (!bau) continue;
        const von = mitte(bau);
        c.moveTo(von.x, von.y);
        c.lineTo(ziel.x, ziel.y);
      }
      c.strokeStyle = farbe;
      c.lineWidth = 2;
      c.stroke();
    }
    // Sitz des Herrschers: kräftiger Rahmen mit dunkler Kontur über beide Langhauskacheln.
    const r = Math.max(ed.scale, 4);
    const breite = (BAU_BREITE[sitz.art] ?? 1) * ed.scale;
    const x = sitz.x * ed.scale + ed.scale / 2 - r / 2 - 2;
    const y = sitz.y * ed.scale + ed.scale / 2 - r / 2 - 2;
    const w = breite - ed.scale + r + 4;
    c.lineWidth = 4;
    c.strokeStyle = "#000";
    c.strokeRect(x, y, w, r + 4);
    c.lineWidth = 2;
    c.strokeStyle = farbe;
    c.strokeRect(x, y, w, r + 4);
  }
}

/** "Gebiet der Herrschaft von #id (Zug, Stufe N), M Familien" für die Hover-Zeile, oder null. */
export function herrschaftAn(x: number, y: number): string | null {
  if (ed.herrschaften === "aus") return null;
  const s = aktualisieren();
  if (!s || x < 0 || y < 0 || x >= s.bild.width || y >= s.bild.height) return null;
  const b = s.besitzer[x + y * s.bild.width];
  if (b === FREI) return "Umland einer freien Familie";
  const h = s.herrschaften[b];
  if (!h) return null;
  const k = ed.connection!.db.kultivierung.NpcId.find(h.herrscherId);
  const titel = k ? `${CHARAKTERZUG_NAMEN[k.charakterzug] || "ohne Zug"}, Stufe ${k.stufe}` : "?";
  return `Gebiet der Herrschaft von #${h.herrscherId} (${titel}), ${h.familien.length} ${h.familien.length === 1 ? "Familie" : "Familien"}`;
}
