// Reine Rechenregeln der Editor-Bedienung (Zoom, Eingabefelder) - ohne DOM und SDK, testbar
// (bedienung.test.ts). Benutzt von kamera.ts, werkzeuge.ts und zeiger.ts.

/** Zoom des Editors in Pixel pro Kachel. */
export const ZOOM_MIN = 1;
export const ZOOM_MAX = 16;

export function clampScale(s: number): number {
  return Math.min(Math.max(s, ZOOM_MIN), ZOOM_MAX);
}

/** Ressourcenwert eines Pinsel-Felds (byte-Spalte von WorldTile). */
export function clamp255(v: number): number {
  return Math.min(Math.max(Math.round(v), 0), 255);
}

/** Anzahl-Feld im NPC-Tab, begrenzt auf 1..12 (wie NpcGruppeErstellen); Unsinn -> 1. */
export function anzahlBegrenzen(wert: number): number {
  return Number.isFinite(wert) ? Math.min(12, Math.max(1, Math.round(wert))) : 1;
}

/** Aufgelaufene kleine Mausrad-Bewegungen (Trackpad) bis zur nächsten Zoomstufe. */
export interface RadRest {
  rest: number;
}

/**
 * Mausrad -> Zoomstufen: eine Raste (Zeilenmodus oder >= 50 px) ist eine Stufe; die vielen kleinen Ereignisse
 * eines Trackpads werden aufsummiert (100 px = eine Stufe), sonst sprang der Zoom bei jedem Wisch mehrere Stufen.
 * Ergebnis +1 = hineinzoomen, -1 = herauszoomen, 0 = noch keine Stufe.
 */
export function zoomStufen(rad: RadRest, deltaY: number, deltaMode: number): number {
  if (deltaMode !== 0 || Math.abs(deltaY) >= 50) {
    rad.rest = 0;
    return deltaY < 0 ? 1 : -1;
  }
  rad.rest += deltaY;
  if (Math.abs(rad.rest) < 100) return 0;
  const stufe = rad.rest < 0 ? 1 : -1;
  rad.rest = 0;
  return stufe;
}
