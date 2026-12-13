import type { DbConnection } from "@xianxia/gemeinsam/module_bindings";
import type {
  Kultivierung as KultivierungRow,
  Npc as NpcRow,
  Player as PlayerRow,
  WorldTile as WorldTileRow,
} from "@xianxia/gemeinsam/module_bindings/types";
import { isWalkableBoden, type WorldGrid } from "@xianxia/gemeinsam/world";
import type { Point } from "../logic/projection";
import { PredictedPosition, type Direction } from "../logic/movement";
import { nearestInRange } from "../logic/combat";
import { meditationsSchritt } from "../logic/meditation";
import { zwangsabmeldungsGrund } from "../logic/zwangsabmeldung";
import { Emitter } from "./emitter";
import { errorMessage } from "./errors";

export type NoticeKind = "info" | "success" | "warning" | "error";

export interface WorldSessionEvents {
  /** Insert oder Update einer Spielerzeile auf DIESER Karte (inkl. eigener Spieler). */
  playerChanged: [PlayerRow];
  playerRemoved: [bigint];
  npcChanged: [NpcRow];
  npcRemoved: [bigint];
  /** Kachel wurde (Karteneditor) geändert; worldGrid ist bereits aktualisiert. */
  tileChanged: [number, number];
  /** Vorhergesagte eigene Position hat sich geändert - eigener Schritt (false) oder Korrektur durch den Server (true). */
  localMoved: [Point, boolean];
  notice: [string, NoticeKind];
  /** Der eigene Spieler ist nicht mehr auf dieser Karte (versetzt oder gelöscht) - abmelden, Grund für die Login-Maske. */
  forcedLogout: [string];
}

/**
 * Live-Zustand der Karte, auf der der eingeloggte Spieler steht, plus alle Spiel-Aktionen
 * (Reducer-Aufrufe). Phaser-frei - WorldScene/HudScene hören nur auf `events` und lesen die
 * Maps; sie fassen das SDK nie direkt an.
 *
 * players/npcs sind auf die eigene Karte beschränkt: npc ist serverseitig gefiltert
 * abonniert, player bleibt ungefiltert (siehe GameClient) und wird hier per mapId gefiltert -
 * gleiche Aufteilung wie web_client.
 */
export class WorldSession {
  readonly events = new Emitter<WorldSessionEvents>();
  readonly worldGrid: WorldGrid;
  readonly localPlayerId: bigint;
  readonly mapId: number;
  readonly players = new Map<bigint, PlayerRow>();
  readonly npcs = new Map<bigint, NpcRow>();
  /** Qi/Stufe/Charakterzug der Menschen dieser Karte (NpcId -> Zeile), serverseitig gefiltert. */
  readonly kultivierung = new Map<bigint, KultivierungRow>();
  private readonly local: PredictedPosition;
  private abgemeldet = false;

  constructor(
    private readonly conn: DbConnection,
    localRow: PlayerRow,
    worldGrid: WorldGrid
  ) {
    this.worldGrid = worldGrid;
    this.localPlayerId = localRow.playerId;
    this.mapId = localRow.mapId;
    this.local = new PredictedPosition(localRow.posX, localRow.posY);

    for (const row of conn.db.player.iter()) {
      if (row.mapId === this.mapId) this.players.set(row.playerId, row);
    }
    for (const row of conn.db.npc.iter()) {
      if (row.mapId === this.mapId) this.npcs.set(row.npcId, row);
    }
    for (const row of conn.db.kultivierung.iter()) {
      if (row.mapId === this.mapId) this.kultivierung.set(row.npcId, row);
    }
  }

  get localPlayer(): PlayerRow | undefined {
    return this.players.get(this.localPlayerId);
  }

  /** Vorhergesagte eigene Kachel (was der Client zeigt und wovon der nächste Schritt ausgeht). */
  get localPosition(): Point {
    return { x: this.local.x, y: this.local.y };
  }

  /** NpcTicks pro echter Sekunde (SimUhr.Faktor) - bestimmt, wie schnell NPC-Schritte gleiten. */
  get zeitraffer(): number {
    return this.conn.db.simUhr.Id.find(0)?.faktor ?? 1;
  }

  /** Gleiche Regel wie IstBegehbar im Server: Boden weder Wasser noch Fels. */
  isWalkable(x: number, y: number): boolean {
    return isWalkableBoden(this.worldGrid.getBoden(x, y));
  }

  // ---- Aktionen ----

  /**
   * Ein Feld in Richtung `dir`: lokal vorhersagen (Kollision wie web_client) und per
   * UpdatePosition senden. Der Server prüft erneut (IstBegehbar) und bleibt die Autorität -
   * Abgleich in settleStep(), siehe PredictedPosition. Rückgabe: ob ein Schritt ausgelöst wurde.
   */
  step(dir: Direction): boolean {
    if (!this.localPlayer) return false;
    const target = this.local.tryStep(
      dir,
      (x, y) => this.isWalkable(x, y),
      this.worldGrid.breite,
      this.worldGrid.hoehe
    );
    if (!target) return false;
    this.events.emit("localMoved", target, false);
    this.conn.reducers.updatePosition({ x: target.x, y: target.y }).then(
      () => this.settleStep(),
      (exc) => {
        this.settleStep();
        this.notify(errorMessage(exc), "error");
      }
    );
    return true;
  }

  /**
   * Meditieren: Qi sammeln, bis es voll ist (dann ein Hinweis), bei vollem Qi den Durchbruch
   * versuchen (meditationsSchritt). Ein Knopf für beides.
   */
  async meditate(): Promise<void> {
    const me = this.localPlayer;
    if (!me) return;
    if (meditationsSchritt(me.qi, me.qiMaximum) === "durchbruch") {
      await this.breakthrough();
      return;
    }
    try {
      await this.conn.reducers.qiSammeln({});
    } catch (exc) {
      this.notify(errorMessage(exc), "error");
      return;
    }
    const after = this.localPlayer;
    if (after && meditationsSchritt(after.qi, after.qiMaximum) === "durchbruch") {
      this.notify("Dein Qi ist voll - meditiere weiter, um den Durchbruch zu wagen.", "info");
    }
  }

  /** Durchbruch-Versuch; das Ergebnis (Stufe gestiegen / Qi halbiert) wird als notice gemeldet. */
  async breakthrough(): Promise<void> {
    const before = this.localPlayer;
    if (!before) return;
    try {
      await this.conn.reducers.durchbruch({});
    } catch (exc) {
      this.notify(errorMessage(exc), "error");
      return;
    }
    // Promise erfüllt => Row-Diffs sind bereits im Cache/angewendet (siehe GameClient.register).
    const after = this.localPlayer;
    if (!after) return;
    if (after.stufe > before.stufe) {
      this.notify(`Durchbruch gelungen! Jetzt Stufe ${after.stufe}.`, "success");
    } else if (after.qi !== before.qi) {
      this.notify("Durchbruch fehlgeschlagen - das Qi ist auf die Hälfte gefallen.", "warning");
    }
  }

  /** Nächster angreifbarer NPC (alle 8 Nachbarfelder), oder null. Nur UX - der Server prüft selbst. */
  nearestAttackTarget(): NpcRow | null {
    return nearestInRange(this.local.x, this.local.y, this.npcs.values());
  }

  attack(): void {
    const target = this.nearestAttackTarget();
    if (!target) return;
    this.conn.reducers.angreifen({ npcId: target.npcId }).catch((exc) => this.notify(errorMessage(exc), "error"));
  }

  notify(message: string, kind: NoticeKind): void {
    this.events.emit("notice", message, kind);
  }

  // ---- Eingehende Row-Diffs (von GameClient weitergeleitet) ----

  applyPlayer(row: PlayerRow): void {
    if (row.playerId === this.localPlayerId && this.zwangsabmeldungPruefen(row)) return;
    if (row.mapId !== this.mapId) {
      this.removePlayer(row.playerId);
      return;
    }
    const before = this.players.get(row.playerId);
    this.players.set(row.playerId, row);
    if (row.playerId === this.localPlayerId) {
      // Tod: der Server setzt HP/Position zurück und zählt `tode` hoch. Die Respawn-Position
      // ist ein Teleport, der laufende Schritte überholt - Vorhersage hart zurücksetzen.
      if (before && row.tode > before.tode) {
        this.local.reset(row.posX, row.posY);
        this.events.emit("localMoved", this.localPosition, true);
        this.notify("Du wurdest besiegt - zurück am Startpunkt, die Hälfte deines Qi ist verloren.", "error");
      } else if (this.local.serverUpdate({ x: row.posX, y: row.posY })) {
        this.events.emit("localMoved", this.localPosition, true);
      }
    }
    this.events.emit("playerChanged", row);
  }

  removePlayer(playerId: bigint): void {
    if (this.players.delete(playerId)) this.events.emit("playerRemoved", playerId);
    // Eigene Zeile gelöscht (Editor "Spieler löschen"). Für den eigenen Spieler kommt removePlayer nur aus dem
    // Delete-Callback - einen Kartenwechsel fängt applyPlayer vorher ab.
    if (playerId === this.localPlayerId) this.zwangsabmeldungPruefen(null);
  }

  /** Erzwungener Logout, sobald die eigene Zeile die Karte verlässt oder verschwindet (zwangsabmeldungsGrund), nur einmal. */
  private zwangsabmeldungPruefen(eigeneZeile: PlayerRow | null): boolean {
    if (this.abgemeldet) return true;
    const grund = zwangsabmeldungsGrund(this.mapId, eigeneZeile);
    if (!grund) return false;
    this.abgemeldet = true;
    this.events.emit("forcedLogout", grund);
    return true;
  }

  applyNpc(row: NpcRow): void {
    if (row.mapId !== this.mapId) {
      this.removeNpc(row.npcId);
      return;
    }
    this.npcs.set(row.npcId, row);
    this.events.emit("npcChanged", row);
  }

  removeNpc(npcId: bigint): void {
    if (this.npcs.delete(npcId)) this.events.emit("npcRemoved", npcId);
  }

  /** Kultivierung eines Menschen geändert: als npcChanged melden, damit Label/Ring neu gesetzt werden. */
  applyKultivierung(row: KultivierungRow): void {
    if (row.mapId !== this.mapId) return;
    this.kultivierung.set(row.npcId, row);
    const npc = this.npcs.get(row.npcId);
    if (npc) this.events.emit("npcChanged", npc);
  }

  removeKultivierung(npcId: bigint): void {
    this.kultivierung.delete(npcId);
  }

  applyTile(row: WorldTileRow): void {
    if (row.mapId !== this.mapId) return;
    this.worldGrid.setTile(row.x, row.y, {
      biom: row.biomTyp,
      boden: row.boden,
      kraeuter: row.kraeuterMenge,
      spiritStones: row.spiritStones,
      holz: row.holz,
      erz: row.erz,
    });
    this.events.emit("tileChanged", row.x, row.y);
  }

  private settleStep(): void {
    const row = this.conn.db.player.PlayerId.find(this.localPlayerId);
    if (this.local.settle(row ? { x: row.posX, y: row.posY } : null)) {
      this.events.emit("localMoved", this.localPosition, true);
    }
  }
}
