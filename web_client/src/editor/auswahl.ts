// Auswahl von NPC/Spieler, Folgen-Schalter, Auswahlzeilen der Werkzeug-Tabs.
import { NPC_ART_NAMES } from "@xianxia/gemeinsam/npc";
import { ownSessionAuthorized } from "./abfragen";
import { refreshAuswahl } from "./infoPanel";
import { clearError, reportError } from "./meldungen";
import { ed, scheduleRender } from "./zustand";

export function setFollow(on: boolean): void {
  ed.followSelection = on && (ed.selectedNpcId !== null || ed.selectedPlayerId !== null);
  const checkbox = document.getElementById("follow-checkbox") as HTMLInputElement;
  checkbox.checked = ed.followSelection;
  checkbox.disabled = ed.selectedNpcId === null && ed.selectedPlayerId === null;
  if (ed.followSelection) scheduleRender();
}

/** Wählt einen NPC aus (null = Auswahl aufheben) und meldet ihn beim Server zur Beobachtung an. */
export function selectNpc(npcId: bigint | null): void {
  if (npcId !== null) ed.selectedPlayerId = null;
  if (npcId !== ed.selectedNpcId) {
    ed.selectedNpcId = npcId;
    if (ed.connection && ownSessionAuthorized()) {
      ed.connection.reducers.npcBeobachten({ npcId: npcId ?? 0n }).catch(reportError);
    }
  }
  if (npcId === null && ed.selectedPlayerId === null) setFollow(false);
  else setFollow(ed.followSelection);
  updateNpcPanel();
  updatePlayerPanel();
  refreshAuswahl();
  scheduleRender();
}

export function selectPlayer(playerId: bigint | null): void {
  if (playerId !== null && ed.selectedNpcId !== null) selectNpc(null);
  ed.selectedPlayerId = playerId;
  if (playerId === null && ed.selectedNpcId === null) setFollow(false);
  else setFollow(ed.followSelection);
  updatePlayerPanel();
  refreshAuswahl();
  scheduleRender();
}

export function updateNpcPanel(): void {
  const info = document.getElementById("npc-selected-info")!;
  const deleteButton = document.getElementById("npc-delete-button") as HTMLButtonElement;
  const npc = ed.selectedNpcId !== null ? ed.connection?.db.npc.NpcId.find(ed.selectedNpcId) : undefined;
  if (!npc) {
    info.textContent = "Kein NPC ausgewählt.";
    deleteButton.disabled = true;
    return;
  }
  info.textContent = `${NPC_ART_NAMES[npc.art]} (#${npc.npcId}) - HP ${npc.hp}/${npc.hpMaximum} bei (${npc.posX}, ${npc.posY})`;
  deleteButton.disabled = false;
}

export function updatePlayerPanel(): void {
  const info = document.getElementById("player-selected-info")!;
  const deleteButton = document.getElementById("player-delete-button") as HTMLButtonElement;
  const player = ed.selectedPlayerId !== null ? ed.connection?.db.player.PlayerId.find(ed.selectedPlayerId) : undefined;
  if (!player) {
    info.textContent = "Kein Spieler ausgewählt.";
    deleteButton.disabled = true;
    return;
  }
  info.textContent = `${player.name} (#${player.playerId}) - Stufe ${player.stufe} bei (${Math.floor(player.posX)}, ${Math.floor(player.posY)})`;
  deleteButton.disabled = false;
}

export function bindSelectionButtons(): void {
  document.getElementById("npc-delete-button")!.addEventListener("click", () => {
    if (ed.selectedNpcId === null) return;
    ed.connection!.reducers
      .npcLoeschen({ npcId: ed.selectedNpcId })
      .then(clearError)
      .catch(reportError);
    ed.draggingNpcId = null;
    selectNpc(null);
  });
  document.getElementById("player-delete-button")!.addEventListener("click", () => {
    if (ed.selectedPlayerId === null) return;
    ed.connection!.reducers
      .spielerLoeschen({ playerId: ed.selectedPlayerId })
      .then(clearError)
      .catch(reportError);
    ed.draggingPlayerId = null;
    selectPlayer(null);
  });
}
