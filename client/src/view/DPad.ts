import * as Phaser from "phaser";
import type { Richtung } from "../logic/touch";

const PFEILE: Record<Richtung, [number, number]> = { up: [0, -1], down: [0, 1], left: [-1, 0], right: [1, 0] };

/**
 * Steuerkreuz für Touch-Geräte: runde Fläche mit vier Pfeilen, die gedrückte Richtung leuchtet.
 * Nur Darstellung - welche Finger es bedienen, entscheidet die HudScene (logic/touch.ts).
 */
export class DPad extends Phaser.GameObjects.Container {
  private readonly grafik: Phaser.GameObjects.Graphics;
  private aktiv: Richtung | null = null;

  constructor(scene: Phaser.Scene, readonly radius: number) {
    super(scene, 0, 0);
    this.grafik = scene.add.graphics();
    this.add(this.grafik);
    this.zeichnen();
    scene.add.existing(this);
  }

  /** Liegt der Bildschirmpunkt (x, y) auf dem Steuerkreuz? */
  trifft(x: number, y: number): boolean {
    return this.visible && Math.hypot(x - this.x, y - this.y) <= this.radius;
  }

  zeige(richtung: Richtung | null): void {
    if (this.aktiv === richtung) return;
    this.aktiv = richtung;
    this.zeichnen();
  }

  private zeichnen(): void {
    const g = this.grafik;
    const r = this.radius;
    g.clear();
    g.fillStyle(0x0a0a14, 0.45);
    g.fillCircle(0, 0, r);
    g.lineStyle(2, 0xffffff, 0.25);
    g.strokeCircle(0, 0, r);
    for (const [richtung, [dx, dy]] of Object.entries(PFEILE) as [Richtung, [number, number]][]) {
      // Dreieck mit der Spitze nach außen (bei 0,82·r), Basis bei 0,42·r.
      const spitze = r * 0.82, basis = r * 0.42, breite = r * 0.24;
      const px = -dy, py = dx; // senkrecht zur Richtung
      g.fillStyle(0xffffff, richtung === this.aktiv ? 0.9 : 0.35);
      g.fillTriangle(
        dx * spitze, dy * spitze,
        dx * basis + px * breite, dy * basis + py * breite,
        dx * basis - px * breite, dy * basis - py * breite
      );
    }
  }
}
