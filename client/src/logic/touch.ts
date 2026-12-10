import type { DirectionKeys } from "./movement";

// Touch-Steuerung für Handys/Tablets - Phaser-frei, damit testbar. Die HudScene schreibt hinein
// (Steuerkreuz, Knöpfe), die WorldScene liest daraus (Laufen, Pinch-Zoom).

export type Richtung = keyof DirectionKeys;

/**
 * Richtung aus dem Fingerversatz zur Mitte des Steuerkreuzes: die stärkere Achse gewinnt,
 * innerhalb der Totzone (Pixel) keine Richtung. Bildschirm-y wächst nach unten = Süden.
 */
export function richtungAusVersatz(dx: number, dy: number, totzone: number): Richtung | null {
  if (Math.hypot(dx, dy) < totzone) return null;
  if (Math.abs(dx) >= Math.abs(dy)) return dx < 0 ? "left" : "right";
  return dy < 0 ? "up" : "down";
}

/** Zoom bei zwei Fingern: Startzoom × Abstandsverhältnis, begrenzt auf [min, max]. */
export function pinchZoom(startAbstand: number, abstand: number, startZoom: number, min: number, max: number): number {
  if (startAbstand <= 0) return startZoom;
  return Math.min(max, Math.max(min, (startZoom * abstand) / startAbstand));
}

/**
 * Start-Zoom: so, dass auf die kürzere Bildschirmseite etwa `kacheln` Kacheln passen - auf dem
 * Desktop bleibt es beim Standard, auf dem Handy wird herausgezoomt.
 */
export function startZoom(breite: number, hoehe: number, kachelPx: number, kacheln: number, min: number, standard: number): number {
  const zoom = Math.min(breite, hoehe) / (kacheln * kachelPx);
  return Math.min(standard, Math.max(min, zoom));
}

/** Gemeinsamer Zustand zwischen HudScene (schreibt) und WorldScene (liest). */
export class TouchSteuerung {
  /** Finger auf dem Steuerkreuz: Pointer-Id -> Richtung (null = in der Totzone). */
  private readonly steuerkreuz = new Map<number, Richtung | null>();
  /** Finger, die im HUD begonnen haben (Steuerkreuz, Knöpfe) - zählen nicht für den Pinch-Zoom. */
  private readonly hudFinger = new Set<number>();

  steuern(pointerId: number, richtung: Richtung | null): void {
    this.steuerkreuz.set(pointerId, richtung);
    this.hudFinger.add(pointerId);
  }

  /** Finger auf einem HUD-Element (Knopf), ohne zu laufen. */
  hudBeruehrt(pointerId: number): void {
    this.hudFinger.add(pointerId);
  }

  loslassen(pointerId: number): void {
    this.steuerkreuz.delete(pointerId);
    this.hudFinger.delete(pointerId);
  }

  /** Alles loslassen (Fenster verliert den Fokus, Szene endet) - sonst liefe man weiter. */
  alleLoslassen(): void {
    this.steuerkreuz.clear();
    this.hudFinger.clear();
  }

  imHud(pointerId: number): boolean {
    return this.hudFinger.has(pointerId);
  }

  /** Richtung des Steuerkreuzes (der zuletzt aufgesetzte Finger gewinnt). */
  get richtung(): Richtung | null {
    let letzte: Richtung | null = null;
    for (const r of this.steuerkreuz.values()) letzte = r;
    return letzte;
  }

  /** Als gedrückte Tasten, zum Verodern mit der Tastatur (directionFromKeys). */
  get tasten(): DirectionKeys {
    const r = this.richtung;
    return { up: r === "up", down: r === "down", left: r === "left", right: r === "right" };
  }
}
