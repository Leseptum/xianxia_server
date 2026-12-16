// Hover-Zeile unter der Karte und Tooltip neben dem Mauszeiger.
import { bauBewohner } from "./abfragen";
import { herrschaftAn } from "./herrschaften";
import { npcTipHtml, playerTipHtml } from "./infoHtml";
import { pickNpc, pickPlayer, tileFromEvent } from "./kamera";
import { BIOM_NAMES, BODEN_NAMES, istBauBoden } from "./konstanten";
import { ed, scheduleRender } from "./zustand";

export function updateHover(): void {
  const tip = document.getElementById("hover-tip")!;
  const line = document.getElementById("editor-hover")!;
  if (!ed.lastMouse || !ed.worldGrid || ed.panning) {
    tip.classList.add("hidden");
    setHover(null, null);
    return;
  }
  const tile = tileFromEvent(ed.lastMouse);
  if (!tile) {
    tip.classList.add("hidden");
    setHover(null, null);
    return;
  }

  let text = `Kachel: (${tile.x}, ${tile.y})`;
  const t = ed.worldGrid.getTile(tile.x, tile.y);
  if (t) {
    text += ` - ${BODEN_NAMES[t.boden] ?? `Boden ${t.boden}`} (Biom ${BIOM_NAMES[t.biom] ?? t.biom}) | Kräuter ${t.kraeuter}, Spirit Stones ${t.spiritStones}, Holz ${t.holz}, Erz ${t.erz}`;
    if (istBauBoden(t.boden)) text += ` | ${bauBewohner(tile.x, tile.y)}`;
  }
  const herrschaft = herrschaftAn(tile.x, tile.y);
  if (herrschaft) text += ` | ${herrschaft}`;
  line.textContent = text;

  const npc = pickNpc(ed.lastMouse);
  const player = pickPlayer(ed.lastMouse);
  setHover(player ? null : npc?.npcId ?? null, player?.playerId ?? null);

  let html = "";
  if (player) html = playerTipHtml(player);
  else if (npc) html = npcTipHtml(npc);
  if (!html) {
    tip.classList.add("hidden");
    return;
  }
  tip.innerHTML = html;
  tip.classList.remove("hidden");
  const breite = tip.offsetWidth;
  const hoehe = tip.offsetHeight;
  let left = ed.lastMouse.clientX + 16;
  let top = ed.lastMouse.clientY + 16;
  if (left + breite > window.innerWidth - 4) left = ed.lastMouse.clientX - breite - 12;
  if (top + hoehe > window.innerHeight - 4) top = ed.lastMouse.clientY - hoehe - 12;
  tip.style.left = `${Math.max(4, left)}px`;
  tip.style.top = `${Math.max(4, top)}px`;
}

function setHover(npcId: bigint | null, playerId: bigint | null): void {
  if (npcId === ed.hoverNpcId && playerId === ed.hoverPlayerId) return;
  ed.hoverNpcId = npcId;
  ed.hoverPlayerId = playerId;
  scheduleRender();
}
