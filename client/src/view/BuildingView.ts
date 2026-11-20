import * as Phaser from "phaser";
import { GEBAEUDE_NAMEN, GEBAEUDE_TYP } from "../logic/buildings";
import { tileToWorld, type TileMetrics } from "../logic/projection";
import type { Gebaeude as GebaeudeRow } from "../module_bindings/types";
import { FEET_ORIGIN, TEXTURES } from "./textures";

const GROUND_DETAIL_DEPTH = -999_000; // über dem Boden (-1e6), unter allen Figuren
const LABEL_DEPTH = 1_000_000;

const LABEL_STYLE: Phaser.Types.GameObjects.Text.TextStyle = {
  fontFamily: "system-ui, sans-serif",
  fontSize: "11px",
  color: "#f0e0b0",
  stroke: "#000000",
  strokeThickness: 3,
  resolution: 2,
};

/**
 * Ein Gebäude auf seiner Kachel. Hütten/Lager stehen aufrecht und werden wie Figuren nach Y
 * sortiert, Felder liegen flach auf dem Boden. Baustellen (Fortschritt < 100) sind halb
 * durchsichtig und zeigen den Fortschritt.
 */
export class BuildingView {
  private readonly image: Phaser.GameObjects.Image;
  private readonly progress: Phaser.GameObjects.Text;

  constructor(scene: Phaser.Scene, metrics: TileMetrics, row: GebaeudeRow) {
    const center = tileToWorld(row.x, row.y, metrics);
    if (row.typ === GEBAEUDE_TYP.feld) {
      this.image = scene.add.image(center.x, center.y, TEXTURES.feld).setDepth(GROUND_DETAIL_DEPTH);
    } else {
      const key = row.typ === GEBAEUDE_TYP.lager ? TEXTURES.lager : TEXTURES.huette;
      const origin = FEET_ORIGIN[key];
      // Fußpunkt etwas unter die Kachelmitte, damit das Gebäude die Kachel ausfüllt.
      const feetY = center.y + metrics.tileHeight * 0.3;
      this.image = scene.add.image(center.x, feetY, key).setOrigin(origin.x, origin.y).setDepth(feetY);
    }
    this.progress = scene.add
      .text(center.x, center.y - metrics.tileHeight * 0.45, "", LABEL_STYLE)
      .setOrigin(0.5, 1)
      .setDepth(LABEL_DEPTH + center.y);
    this.apply(row);
  }

  apply(row: GebaeudeRow): void {
    const fertig = row.fortschritt >= 100;
    this.image.setAlpha(fertig ? 1 : 0.45);
    this.progress.setText(fertig ? "" : `${GEBAEUDE_NAMEN[row.typ] ?? "Bau"} ${row.fortschritt}%`);
  }

  setLabelVisible(visible: boolean): void {
    this.progress.setVisible(visible);
  }

  destroy(): void {
    this.image.destroy();
    this.progress.destroy();
  }
}
