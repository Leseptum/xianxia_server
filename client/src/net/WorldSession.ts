import type { DbConnection } from "../module_bindings";
import type {
  Gebaeude as GebaeudeRow,
  Npc as NpcRow,
  Player as PlayerRow,
  Ruf as RufRow,
  Siedlung as SiedlungRow,
  Sippe as SippeRow,
  WorldTile as WorldTileRow,
} from "../module_bindings/types";
import type { WorldGrid } from "../world";
import type { Point } from "../logic/projection";
import { isWalkableBiom, PredictedPosition, type Direction } from "../logic/movement";
import { nearestInRange } from "../logic/combat";
import { isBlockingBuilding, nearestSettlement, rufBeschreibung, SPENDE_MENGE, tileIndex } from "../logic/buildings";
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
  /** Gebäude gebaut/fortgeschritten bzw. entfernt (Siedlung verlassen). */
  gebaeudeChanged: [GebaeudeRow];
  gebaeudeRemoved: [bigint];
  siedlungChanged: [SiedlungRow];
  siedlungRemoved: [bigint];
  /** Sippe neu/geändert (Name, Farbe, Siedlung) - beeinflusst Beschriftung/Farbe ihrer NPCs. */
  sippeChanged: [SippeRow];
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
  readonly gebaeude = new Map<bigint, GebaeudeRow>();
  readonly siedlungen = new Map<bigint, SiedlungRow>();
  readonly sippen = new Map<bigint, SippeRow>();
  /** Eigener Ruf je Sippe (sippeId -> Wert); nur die eigenen Zeilen sind abonniert. */
  readonly ruf = new Map<bigint, number>();
  /** Gebäude nach Kachel (tileIndex) - für die Kollision der eigenen Vorhersage. */
  private readonly gebaeudeAnKachel = new Map<number, GebaeudeRow>();
  private readonly local: PredictedPosition;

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
    for (const row of conn.db.gebaeude.iter()) {
      if (row.mapId === this.mapId) this.setGebaeude(row);
    }
    for (const row of conn.db.siedlung.iter()) {
      if (row.mapId === this.mapId) this.siedlungen.set(row.siedlungId, row);
    }
    for (const row of conn.db.sippe.iter()) {
      if (row.mapId === this.mapId) this.sippen.set(row.sippeId, row);
    }
    for (const row of conn.db.ruf.iter()) this.applyRuf(row);
  }

  get localPlayer(): PlayerRow | undefined {
    return this.players.get(this.localPlayerId);
  }

  /** Vorhergesagte eigene Kachel (was der Client zeigt und wovon der nächste Schritt ausgeht). */
  get localPosition(): Point {
    return { x: this.local.x, y: this.local.y };
  }

  /** Gleiche Regel wie IstBegehbar im Server: Biom (Wasser/Berg) + fertige Hütten/Lager. */
  isWalkable(x: number, y: number): boolean {
    if (!isWalkableBiom(this.worldGrid.getBiom(x, y))) return false;
    const g = this.gebaeudeAnKachel.get(tileIndex(x, y, this.worldGrid.breite));
    return !g || !isBlockingBuilding(g);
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

  collectQi(): void {
    this.conn.reducers.qiSammeln({}).catch((exc) => this.notify(errorMessage(exc), "error"));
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

  /** Siedlung in Spendenreichweite (nur UX - der Server prüft selbst). */
  nearestDonationTarget(): SiedlungRow | null {
    return nearestSettlement(this.local.x, this.local.y, this.siedlungen.values());
  }

  /** Spendet SPENDE_MENGE Qi an die nächste Siedlung und meldet den neuen Ruf. */
  async donate(): Promise<void> {
    const ziel = this.nearestDonationTarget();
    const me = this.localPlayer;
    if (!ziel || !me) return;
    if (me.qi < SPENDE_MENGE) {
      this.notify(`Zu wenig Qi - eine Spende kostet ${SPENDE_MENGE} Qi.`, "warning");
      return;
    }
    try {
      await this.conn.reducers.qiSpenden({ siedlungId: ziel.siedlungId, menge: SPENDE_MENGE });
    } catch (exc) {
      this.notify(errorMessage(exc), "error");
      return;
    }
    const sippe = this.sippen.get(ziel.sippeId);
    const wert = this.ruf.get(ziel.sippeId) ?? 0;
    this.notify(`${SPENDE_MENGE} Qi an ${ziel.name} gespendet - Ruf bei ${sippe?.name ?? "der Sippe"}: ${wert} (${rufBeschreibung(wert)}).`, "success");
  }

  notify(message: string, kind: NoticeKind): void {
    this.events.emit("notice", message, kind);
  }

  // ---- Eingehende Row-Diffs (von GameClient weitergeleitet) ----

  applyPlayer(row: PlayerRow): void {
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

  applyGebaeude(row: GebaeudeRow): void {
    if (row.mapId !== this.mapId) return;
    this.setGebaeude(row);
    this.events.emit("gebaeudeChanged", row);
  }

  removeGebaeude(row: GebaeudeRow): void {
    if (!this.gebaeude.delete(row.gebaeudeId)) return;
    const key = tileIndex(row.x, row.y, this.worldGrid.breite);
    if (this.gebaeudeAnKachel.get(key)?.gebaeudeId === row.gebaeudeId) this.gebaeudeAnKachel.delete(key);
    this.events.emit("gebaeudeRemoved", row.gebaeudeId);
  }

  applySiedlung(row: SiedlungRow): void {
    if (row.mapId !== this.mapId) return;
    this.siedlungen.set(row.siedlungId, row);
    this.events.emit("siedlungChanged", row);
  }

  removeSiedlung(siedlungId: bigint): void {
    if (this.siedlungen.delete(siedlungId)) this.events.emit("siedlungRemoved", siedlungId);
  }

  applySippe(row: SippeRow): void {
    if (row.mapId !== this.mapId) return;
    this.sippen.set(row.sippeId, row);
    this.events.emit("sippeChanged", row);
  }

  removeSippe(sippeId: bigint): void {
    this.sippen.delete(sippeId);
  }

  applyRuf(row: RufRow): void {
    if (row.playerId === this.localPlayerId) this.ruf.set(row.sippeId, row.wert);
  }

  private setGebaeude(row: GebaeudeRow): void {
    this.gebaeude.set(row.gebaeudeId, row);
    this.gebaeudeAnKachel.set(tileIndex(row.x, row.y, this.worldGrid.breite), row);
  }

  applyTile(row: WorldTileRow): void {
    if (row.mapId !== this.mapId) return;
    this.worldGrid.setTile(row.x, row.y, {
      biom: row.biomTyp,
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
