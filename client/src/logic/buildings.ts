// Spiegelt GebaeudeTyp / GebaeudeBlockiert aus spacetimedb/Sippen.cs - nur für die
// Client-Vorhersage (Kollision) und die Darstellung. Der Server bleibt die Autorität.

export const GEBAEUDE_TYP = { huette: 0, lager: 1, feld: 2 } as const;

export const GEBAEUDE_NAMEN: Record<number, string> = {
  [GEBAEUDE_TYP.huette]: "Hütte",
  [GEBAEUDE_TYP.lager]: "Lager",
  [GEBAEUDE_TYP.feld]: "Feld",
};

export interface BuildingLike {
  typ: number;
  fortschritt: number;
  x: number;
  y: number;
}

/** Fertige Hütten/Lager blockieren ihre Kachel, Felder und Baustellen nicht. */
export function isBlockingBuilding(b: BuildingLike): boolean {
  return b.fortschritt >= 100 && (b.typ === GEBAEUDE_TYP.huette || b.typ === GEBAEUDE_TYP.lager);
}

/** Kachelschlüssel innerhalb einer Karte (wie x + y*Breite im Server). */
export function tileIndex(x: number, y: number, width: number): number {
  return x + y * width;
}

/** 0xRRGGBB (Sippe.farbe) -> CSS-Farbe. */
export function colorCss(rgb: number): string {
  return `#${(rgb & 0xffffff).toString(16).padStart(6, "0")}`;
}

// Spiegelt SPENDE_REICHWEITE / RUF_FEINDLICH / RUF_FREUNDLICH aus Sippen.cs (nur UX).
export const SPENDE_REICHWEITE = 8;
export const SPENDE_MENGE = 10n;
export const RUF_FEINDLICH = -30;
export const RUF_FREUNDLICH = 20;

export function rufBeschreibung(wert: number): string {
  if (wert <= RUF_FEINDLICH) return "feindlich";
  if (wert >= RUF_FREUNDLICH) return "freundlich";
  return "neutral";
}

export interface SettlementLike {
  zentrumX: number;
  zentrumY: number;
}

/** Nächste Siedlung, deren Zentrum höchstens `range` (Tschebyschew) entfernt ist. */
export function nearestSettlement<T extends SettlementLike>(x: number, y: number, settlements: Iterable<T>, range = SPENDE_REICHWEITE): T | null {
  let best: T | null = null;
  let bestDist = Infinity;
  for (const s of settlements) {
    const d = Math.max(Math.abs(x - s.zentrumX), Math.abs(y - s.zentrumY));
    if (d <= range && d < bestDist) {
      best = s;
      bestDist = d;
    }
  }
  return best;
}
