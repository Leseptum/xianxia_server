import * as Phaser from "phaser";
import type { GameClient } from "../net/GameClient";
import type { NoticeKind, WorldSession } from "../net/WorldSession";
import { richtungAusVersatz, type TouchSteuerung } from "../logic/touch";
import { Button } from "../view/Button";
import { DPad } from "../view/DPad";
import { MapOverlay } from "../view/MapOverlay";
import { istTouchGeraet, safeArea } from "../view/safeArea";
import { SCENES, type HudSceneData } from "./keys";

const FONT = "system-ui, sans-serif";
const QI_BAR_WIDTH = 256;
const ACTION_W = 130;
const ACTION_H = 40;
const ACTION_H_TOUCH = 52; // Finger brauchen größere Ziele (~44 px Minimum)
const DPAD_RADIUS = 64;
const DPAD_TOTZONE = 14;
const GAP = 8;
const MARGIN = 12;
const HUD_DEPTH = 10; // über dem Karten-Overlay (Tiefe 0-2)
const PANEL_W = QI_BAR_WIDTH + 24;
const PANEL_H = 112;
const SMALL_W = 100;
const SMALL_H = 32;
const SMALL_H_TOUCH = 42;

const NOTICE_COLORS: Record<NoticeKind, string> = {
  info: "#dcdcdc",
  success: "#96e696",
  warning: "#f0c060",
  error: "#e67878",
};

/**
 * HUD als eigene Szene über der WorldScene: eigene Kamera (Zoom der Welt wirkt hier nicht),
 * liest nur aus der WorldSession und ruft deren Aktionen auf.
 */
export class HudScene extends Phaser.Scene {
  private client!: GameClient;
  private session!: WorldSession;
  private panel!: Phaser.GameObjects.Rectangle;
  private nameText!: Phaser.GameObjects.Text;
  private qiText!: Phaser.GameObjects.Text;
  private qiBarBg!: Phaser.GameObjects.Rectangle;
  private qiBarFill!: Phaser.GameObjects.Rectangle;
  private hpText!: Phaser.GameObjects.Text;
  private hpBarBg!: Phaser.GameObjects.Rectangle;
  private hpBarFill!: Phaser.GameObjects.Rectangle;
  private meditateButton!: Button;
  private attackButton!: Button;
  private mapButton!: Button;
  private logoutButton!: Button;
  private helpText!: Phaser.GameObjects.Text;
  private notice!: Phaser.GameObjects.Text;
  private noticeTimer: Phaser.Time.TimerEvent | null = null;
  private mapOverlay!: MapOverlay;
  private touch!: TouchSteuerung;
  /** Touch-Gerät: Steuerkreuz anzeigen, größere Knöpfe. */
  private touchModus = false;
  private dpad: DPad | null = null;
  /** Finger, die gerade das Steuerkreuz bedienen. */
  private readonly dpadFinger = new Set<number>();

  constructor() {
    super(SCENES.hud);
  }

  init(data: HudSceneData): void {
    this.client = data.client;
    this.session = data.session;
    this.touch = data.touch;
    this.noticeTimer = null;
    this.touchModus = istTouchGeraet();
    this.dpad = null;
    this.dpadFinger.clear();
  }

  private get actionH(): number {
    return this.touchModus ? ACTION_H_TOUCH : ACTION_H;
  }

  private get smallH(): number {
    return this.touchModus ? SMALL_H_TOUCH : SMALL_H;
  }

  create(): void {
    this.mapOverlay = new MapOverlay(this, this.session);
    this.mapOverlay.setDepth(0);

    this.panel = this.add.rectangle(MARGIN, MARGIN, PANEL_W, PANEL_H, 0x0a0a14, 0.72).setOrigin(0, 0);
    this.panel.setStrokeStyle(1, 0x50505a, 0.8);
    this.nameText = this.add.text(0, 0, "", { fontFamily: FONT, fontSize: "16px", color: "#f0f0f0", fontStyle: "bold", resolution: 2 });
    this.qiBarBg = this.add.rectangle(0, 0, QI_BAR_WIDTH, 14, 0x23232d).setOrigin(0, 0).setStrokeStyle(1, 0x50505a);
    this.qiBarFill = this.add.rectangle(0, 0, 0, 14, 0x6ec8ff).setOrigin(0, 0);
    this.qiText = this.add.text(0, 0, "", { fontFamily: FONT, fontSize: "12px", color: "#c8c8d2", resolution: 2 });
    this.hpBarBg = this.add.rectangle(0, 0, QI_BAR_WIDTH, 14, 0x23232d).setOrigin(0, 0).setStrokeStyle(1, 0x50505a);
    this.hpBarFill = this.add.rectangle(0, 0, 0, 14, 0x5ad65a).setOrigin(0, 0);
    this.hpText = this.add.text(0, 0, "", { fontFamily: FONT, fontSize: "12px", color: "#c8c8d2", resolution: 2 });

    this.meditateButton = new Button(this, "Meditieren", ACTION_W, this.actionH, 0x4f5f8f, () => {
      void this.session.meditate();
    });
    this.attackButton = new Button(this, "Angreifen", ACTION_W, this.actionH, 0x9f3f3f, () => this.session.attack());
    const kartenText = this.touchModus ? "Karte" : "Karte (M)";
    this.mapButton = new Button(this, kartenText, SMALL_W, this.smallH, 0x3a3a4a, () => this.mapOverlay.toggle());
    this.logoutButton = new Button(this, "Logout", SMALL_W, this.smallH, 0x3a3a4a, () => this.client.logout());

    const hilfe = this.touchModus
      ? "Steuerkreuz: laufen · zwei Finger: Zoom"
      : "WASD / Pfeiltasten: laufen · Mausrad: Zoom · M: Karte";
    this.helpText = this.add
      .text(0, 0, hilfe, {
        fontFamily: FONT,
        fontSize: "12px",
        color: "#b4b4be",
        backgroundColor: "#00000080",
        padding: { x: 6, y: 3 },
        resolution: 2,
      })
      .setOrigin(0, 1);
    this.notice = this.add
      .text(0, 0, "", {
        fontFamily: FONT,
        fontSize: "14px",
        color: "#ffffff",
        backgroundColor: "#000000b0",
        padding: { x: 10, y: 6 },
        align: "center",
        resolution: 2,
      })
      .setOrigin(0.5, 0)
      .setVisible(false);

    for (const o of [
      this.panel,
      this.nameText,
      this.qiBarBg,
      this.qiBarFill,
      this.qiText,
      this.hpBarBg,
      this.hpBarFill,
      this.hpText,
      this.meditateButton,
      this.attackButton,
      this.mapButton,
      this.logoutButton,
      this.helpText,
      this.notice,
    ]) {
      o.setDepth(HUD_DEPTH);
    }
    if (this.touchModus) {
      this.dpad = new DPad(this, DPAD_RADIUS).setDepth(HUD_DEPTH);
      this.bindTouch();
    }

    this.input.keyboard?.on("keydown-M", () => this.mapOverlay.toggle());

    const localId = this.session.localPlayerId;
    const ev = this.session.events;
    const unsubscribe = [
      ev.on("playerChanged", (row) => {
        if (row.playerId === localId) this.refreshStats();
      }),
      ev.on("playerRemoved", (id) => {
        if (id === localId) this.refreshStats();
      }),
      ev.on("notice", (message, kind) => this.showNotice(message, kind)),
      ev.on("tileChanged", () => this.mapOverlay.markTileDirty()),
    ];
    this.scale.on(Phaser.Scale.Events.RESIZE, this.layout, this);
    this.events.once(Phaser.Scenes.Events.SHUTDOWN, () => {
      unsubscribe.forEach((off) => off());
      this.scale.off(Phaser.Scale.Events.RESIZE, this.layout, this);
    });

    this.layout();
    this.refreshStats();
  }

  /**
   * Finger verteilen: Steuerkreuz -> laufen (auch beim Weiterziehen des Fingers), Knöpfe -> nur als
   * HUD-Finger merken, damit die WorldScene sie nicht für den Zwei-Finger-Zoom zählt.
   */
  private bindTouch(): void {
    const I = Phaser.Input.Events;
    const richtung = (p: Phaser.Input.Pointer) =>
      richtungAusVersatz(p.x - this.dpad!.x, p.y - this.dpad!.y, DPAD_TOTZONE);
    this.input.on(I.POINTER_DOWN, (p: Phaser.Input.Pointer, over: Phaser.GameObjects.GameObject[]) => {
      if (this.dpad?.trifft(p.x, p.y)) {
        this.dpadFinger.add(p.id);
        this.touch.steuern(p.id, richtung(p));
        this.dpad.zeige(this.touch.richtung);
      } else if (over.length > 0) {
        this.touch.hudBeruehrt(p.id);
      }
    });
    this.input.on(I.POINTER_MOVE, (p: Phaser.Input.Pointer) => {
      if (!this.dpadFinger.has(p.id)) return;
      this.touch.steuern(p.id, richtung(p));
      this.dpad?.zeige(this.touch.richtung);
    });
    const loslassen = (p: Phaser.Input.Pointer) => {
      this.dpadFinger.delete(p.id);
      this.touch.loslassen(p.id);
      this.dpad?.zeige(this.touch.richtung);
    };
    this.input.on(I.POINTER_UP, loslassen);
    this.input.on(I.POINTER_UP_OUTSIDE, loslassen);
    // App im Hintergrund / Anruf: keine Finger "kleben" lassen, sonst liefe die Figur weiter.
    const allesLos = () => {
      this.dpadFinger.clear();
      this.touch.alleLoslassen();
      this.dpad?.zeige(null);
    };
    this.game.events.on(Phaser.Core.Events.BLUR, allesLos);
    this.game.events.on(Phaser.Core.Events.HIDDEN, allesLos);
    this.events.once(Phaser.Scenes.Events.SHUTDOWN, () => {
      this.game.events.off(Phaser.Core.Events.BLUR, allesLos);
      this.game.events.off(Phaser.Core.Events.HIDDEN, allesLos);
      allesLos();
    });
  }

  update(): void {
    // Hängt an der (vorhergesagten) eigenen Position und an NPC-Bewegungen - jeden Frame prüfen.
    this.attackButton.setEnabled(this.session.localPlayer !== undefined && this.session.nearestAttackTarget() !== null);
    this.mapOverlay.update();
  }

  private refreshStats(): void {
    const local = this.session.localPlayer;
    if (!local) {
      this.nameText.setText("Warte auf Server-Daten...");
      this.qiText.setText("");
      this.qiBarFill.setSize(0, 14);
      this.hpText.setText("");
      this.hpBarFill.setSize(0, 14);
      this.meditateButton.setEnabled(false);
      return;
    }
    this.nameText.setText(`${local.name} - Stufe ${local.stufe}`);
    this.qiText.setText(`Qi: ${local.qi} / ${local.qiMaximum}${local.begabung > 0 ? ` · Begabung ${local.begabung}` : ""}`);
    const ratio = local.qiMaximum === 0n ? 0 : Math.min(Number(local.qi) / Number(local.qiMaximum), 1);
    this.qiBarFill.setSize(QI_BAR_WIDTH * ratio, 14);
    this.hpText.setText(`HP: ${local.hp} / ${local.hpMaximum}`);
    const hpRatio = local.hpMaximum === 0 ? 0 : Math.min(Math.max(local.hp / local.hpMaximum, 0), 1);
    this.hpBarFill.setSize(QI_BAR_WIDTH * hpRatio, 14);
    this.hpBarFill.setFillStyle(hpRatio > 0.5 ? 0x5ad65a : hpRatio > 0.25 ? 0xe0c040 : 0xe05050);
    this.meditateButton.setEnabled(true);
  }

  private showNotice(message: string, kind: NoticeKind): void {
    this.noticeTimer?.remove();
    this.tweens.killTweensOf(this.notice);
    this.notice.setText(message).setColor(NOTICE_COLORS[kind]).setAlpha(1).setVisible(true);
    this.noticeTimer = this.time.delayedCall(kind === "error" ? 6000 : 3500, () => {
      this.tweens.add({ targets: this.notice, alpha: 0, duration: 400 });
    });
  }

  private layout(): void {
    const { width, height } = this.scale;
    // Ränder: MARGIN plus das, was Notch/Home-Leiste verdecken (auf dem Desktop 0).
    const ins = safeArea();
    const links = MARGIN + ins.left, rechts = width - MARGIN - ins.right;
    const oben = MARGIN + ins.top, unten = height - MARGIN - ins.bottom;
    const actionH = this.actionH, smallH = this.smallH;

    this.panel.setPosition(links, oben);
    this.nameText.setPosition(links + 12, oben + 10);
    this.qiBarBg.setPosition(links + 12, oben + 36);
    this.qiBarFill.setPosition(links + 12, oben + 36);
    this.qiText.setPosition(links + 12, oben + 53);
    this.hpBarBg.setPosition(links + 12, oben + 74);
    this.hpBarFill.setPosition(links + 12, oben + 74);
    this.hpText.setPosition(links + 12, oben + 91);

    // Karte/Logout oben rechts - passt das nicht neben das Panel, rutschen sie darunter.
    const smallRowW = 2 * SMALL_W + GAP;
    const besidePanel = rechts - links >= PANEL_W + GAP + smallRowW;
    const smallY = besidePanel ? oben + smallH / 2 : oben + PANEL_H + GAP + smallH / 2;
    this.logoutButton.setPosition(rechts - SMALL_W / 2, smallY);
    this.mapButton.setPosition(rechts - SMALL_W - GAP - SMALL_W / 2, smallY);

    // Aktions-Buttons unten rechts: nebeneinander, oder bei schmalem Fenster übereinander.
    const actions = [this.meditateButton, this.attackButton];
    const rowWidth = actions.length * ACTION_W + (actions.length - 1) * GAP;
    const dpadBreite = this.dpad ? 2 * DPAD_RADIUS + GAP : 0;
    const asRow = rechts - links >= rowWidth + Math.max(340, dpadBreite + GAP);
    actions.forEach((button, i) => {
      if (asRow) {
        button.setPosition(rechts - rowWidth + i * (ACTION_W + GAP) + ACTION_W / 2, unten - actionH / 2);
      } else {
        const fromBottom = actions.length - 1 - i;
        button.setPosition(rechts - ACTION_W / 2, unten - actionH / 2 - fromBottom * (actionH + GAP));
      }
    });

    // Steuerkreuz unten links; die Hilfezeile steht dann darüber statt daneben.
    this.dpad?.setPosition(links + DPAD_RADIUS, unten - DPAD_RADIUS);
    this.helpText.setPosition(links, this.dpad ? unten - 2 * DPAD_RADIUS - GAP : unten);
    this.helpText.setWordWrapWidth(Math.max(120, rechts - links - (this.dpad ? 0 : (asRow ? rowWidth : ACTION_W) + MARGIN)));
    this.notice.setPosition(width / 2, besidePanel ? oben + PANEL_H + 2 * GAP : smallY + smallH / 2 + 2 * GAP);
    this.notice.setWordWrapWidth(Math.max(160, width - 4 * MARGIN));
    this.mapOverlay.layout(width, height);
  }
}
