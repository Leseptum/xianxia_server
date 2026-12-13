// Abfragen über den Client-Cache der Verbindung (Baue, Einblick, Auswahlposition, ...), ohne DOM.
import type { Bau as BauRow, Npc as NpcRow, NpcEinblick as EinblickRow, OekoVerlauf as VerlaufRow } from "@xianxia/gemeinsam/module_bindings/types";
import { BODEN } from "@xianxia/gemeinsam/world";
import { BAU_BODEN, BAU_BREITE, BODEN_NAMES } from "./konstanten";
import { ed } from "./zustand";

/** Reads this tab's own editor_session row via the SDK's unique-index lookup on Owner. */
export function ownSessionAuthorized(): boolean {
  const session = ed.connection!.db.editorSession.Owner.find(ed.connection!.identity!);
  return !!session && session.authorized;
}

export function standardMapId(): number | null {
  return ed.connection!.db.standardMap.Id.find(0)?.mapId ?? null;
}

/** Baue der aktuellen Karte nach GruppeId (Tabelle Bau, eine Zeile pro Gruppe mit Bau). */
export function baueDerKarte(): Map<bigint, BauRow> {
  const baue = new Map<bigint, BauRow>();
  for (const b of ed.connection!.db.bau.iter()) if (b.mapId === ed.currentMapId) baue.set(b.gruppeId, b);
  return baue;
}

/** Wer wohnt im Bau auf (x, y)? Für die Hover-Zeile. */
export function bauBewohner(x: number, y: number): string {
  for (const bau of ed.connection!.db.bau.iter()) {
    if (bau.mapId !== ed.currentMapId || bau.y !== y || x < bau.x || x >= bau.x + (BAU_BREITE[bau.art] ?? 1)) continue;
    let anzahl = 0;
    for (const npc of ed.connection!.db.npc.iter()) if (npc.mapId === ed.currentMapId && npc.gruppeId === bau.gruppeId) anzahl++;
    if (bau.art === 2) return `Langhaus der Familie #${bau.gruppeId}, ${anzahl} ${anzahl === 1 ? "Mensch" : "Menschen"}`;
    return `Bau der Gruppe #${bau.gruppeId}, ${anzahl} ${anzahl === 1 ? "Tier" : "Tiere"}`;
  }
  return "ohne Gruppe (im Editor gemalt)";
}

/** Text zum Bau einer Gruppe für Auswahl und Tooltip. */
export function bauBeschreibung(gruppeId: bigint): string {
  if (gruppeId === 0n) return "keiner (Einzelgänger pflanzen sich nicht fort)";
  const bau = ed.connection!.db.bau.GruppeId.find(gruppeId);
  if (!bau) return "noch keiner - die Gruppe sucht einen Bauplatz";
  return `${BODEN_NAMES[BAU_BODEN[bau.art] ?? BODEN.HASENBAU]} bei (${bau.x}, ${bau.y})`;
}

/** "N Herrschaften (größte M Familien)" für die Bestandszeile der aktuellen Karte. */
export function herrschaftenText(): string {
  const groesse = new Map<bigint, number>();
  for (const l of ed.connection!.db.lehen.iter()) if (l.mapId === ed.currentMapId) groesse.set(l.herrscherId, (groesse.get(l.herrscherId) ?? 0) + 1);
  if (groesse.size === 0) return "keine Herrschaft";
  return `${groesse.size} Herrschaften (größte ${Math.max(...groesse.values())} Familien)`;
}

export function ownEinblick(): EinblickRow | undefined {
  if (!ed.connection?.identity) return undefined;
  return ed.connection.db.npcEinblick.Beobachter.find(ed.connection.identity) ?? undefined;
}

export function selectionPosition(): { x: number; y: number } | null {
  if (ed.selectedNpcId !== null) {
    const npc = ed.connection!.db.npc.NpcId.find(ed.selectedNpcId);
    return npc ? { x: npc.posX, y: npc.posY } : null;
  }
  if (ed.selectedPlayerId !== null) {
    const p = ed.connection!.db.player.PlayerId.find(ed.selectedPlayerId);
    return p ? { x: Math.floor(p.posX), y: Math.floor(p.posY) } : null;
  }
  return null;
}

export function findNpcAt(x: number, y: number): NpcRow | undefined {
  if (ed.currentMapId === null) return undefined;
  for (const row of ed.connection!.db.npc.iter()) {
    if (row.mapId === ed.currentMapId && row.posX === x && row.posY === y) return row;
  }
  return undefined;
}

export function verlaufZeilen(): VerlaufRow[] {
  return Array.from(ed.connection!.db.oekoVerlauf.iter())
    .filter((v) => v.mapId === ed.currentMapId)
    .sort((a, b) => (a.zeitUs < b.zeitUs ? -1 : a.zeitUs > b.zeitUs ? 1 : 0));
}
