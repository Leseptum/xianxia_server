// Zeichnet die Karte: Gelände (Minimap-Raster), Herrschaftsgebiete, Bau-Linien, Auswahl, NPCs, Spieler.
import { kannSammeln, NPC_ART_MENSCH, NPC_ART_NAMES } from "@xianxia/gemeinsam/npc";
import { baueDerKarte, ownEinblick, selectionPosition } from "./abfragen";
import { type Form, kontrast, NPC_FORM, npcFarbe, SPIELER_FARBE, SPIELER_FORM } from "./editorInfo";
import { drawHerrschaften } from "./herrschaften";
import { updateHover } from "./hover";
import { centerOn } from "./kamera";
import { BAU_BREITE, RING_ERWACHT, RING_QI_BEGABT } from "./konstanten";
import { ed } from "./zustand";

export function render(): void {
  if (!ed.worldGrid || !ed.ctx || !ed.canvas || ed.currentMapId === null) return;

  if (ed.followSelection) {
    const pos = selectionPosition();
    if (pos) centerOn(pos.x, pos.y);
  }

  ed.ctx.imageSmoothingEnabled = false;
  ed.ctx.drawImage(ed.worldGrid.minimapCanvas, 0, 0, ed.worldGrid.breite, ed.worldGrid.hoehe, 0, 0, ed.canvas.width, ed.canvas.height);
  drawHerrschaften();
  drawBauLinien();
  drawSelectionOverlay();
  drawNpcs();
  drawPlayers();
  updateHover();
}

/** Je Tier eine dünne Linie zum Bau seiner Gruppe (Npc.GruppeId), Baue mit Rahmen in Artfarbe. */
function drawBauLinien(): void {
  if (ed.bauLinien === "aus") return;
  const baue = baueDerKarte();
  if (baue.size === 0) return;
  const zeigt = (art: number) =>
    ed.bauLinien === "alle" || (ed.bauLinien === "woelfe" && art === 1) || (ed.bauLinien === "menschen" && art === 2);
  const c = ed.ctx!;
  const mitte = (v: number) => v * ed.scale + ed.scale / 2;
  // Ein Pfad pro Art: tausende einzelne stroke()-Aufrufe wären zu langsam.
  for (let art = 0; art < NPC_ART_NAMES.length; art++) {
    if (!zeigt(art)) continue;
    c.beginPath();
    for (const npc of ed.connection!.db.npc.iter()) {
      if (npc.mapId !== ed.currentMapId || npc.art !== art) continue;
      const bau = baue.get(npc.gruppeId);
      if (!bau) continue;
      c.moveTo(mitte(npc.posX), mitte(npc.posY));
      c.lineTo(mitte(bau.x) + ((BAU_BREITE[bau.art] ?? 1) - 1) * ed.scale * 0.5, mitte(bau.y));
    }
    c.strokeStyle = npcFarbe(art);
    c.globalAlpha = art === 0 ? 0.35 : 0.7;
    c.lineWidth = 1;
    c.stroke();
    c.globalAlpha = 1;
  }
  const r = Math.max(ed.scale, 4);
  for (const bau of baue.values()) {
    if (!zeigt(bau.art)) continue;
    c.strokeStyle = npcFarbe(bau.art);
    c.lineWidth = 2;
    const breite = ((BAU_BREITE[bau.art] ?? 1) - 1) * ed.scale; // Langhaus: Rahmen über beide Kacheln
    c.strokeRect(mitte(bau.x) - r / 2 - 1, mitte(bau.y) - r / 2 - 1, r + 2 + breite, r + 2);
  }
}

/** NPCs als Figuren in Artfarbe; Menschen mit Qi-Ring je nach ed.erwachte (Ringe / nur Erwachte hervorheben / aus). */
function drawNpcs(): void {
  const radius = Math.max(ed.scale / 2 - 1, 2);
  const c = ed.ctx!;
  const grundAlpha = ed.herrschaften === "aus" ? 1 : 0.45;
  for (const npc of ed.connection!.db.npc.iter()) {
    if (npc.mapId !== ed.currentMapId) continue;
    const px = npc.posX * ed.scale + ed.scale / 2;
    const py = npc.posY * ed.scale + ed.scale / 2;
    const selected = npc.npcId === ed.selectedNpcId;
    const k = npc.art === NPC_ART_MENSCH && ed.erwachte !== "aus" ? ed.connection!.db.kultivierung.NpcId.find(npc.npcId) : undefined;
    const erwacht = !!k && k.stufe >= 1;
    // Hervorheben: alles außer Erwachten (und der Auswahl) blass, damit die wenigen Erwachten auffallen;
    // bei eingeblendeten Herrschaften alle NPCs halb durchsichtig, sonst verdecken die Dörfer ihre Gebiete.
    const blass = ed.erwachte === "hervorheben" && !erwacht && !selected;
    c.globalAlpha = blass ? 0.25 : selected ? 1 : grundAlpha;
    const farbe = npcFarbe(npc.art);
    formPfad(NPC_FORM, px, py, selected ? radius + 1 : radius);
    c.fillStyle = farbe;
    c.fill();
    c.lineWidth = selected ? 2 : 1;
    c.strokeStyle = selected ? "#fff" : npc.npcId === ed.hoverNpcId ? "#ffe680" : kontrast(farbe) === "#000000" ? "#000" : "#bbb";
    c.stroke();
    if (k && kannSammeln(k) && (erwacht || ed.erwachte === "ringe")) {
      // Gold = erwacht (Stufe 1+), hellblau = Qi-begabt geboren, noch nicht aufgestiegen.
      const r = (selected ? radius + 1 : radius) + 2;
      if (ed.erwachte === "hervorheben") {
        formPfad(NPC_FORM, px, py, r + 1); // dunkle Kontur, damit Gold auch auf Sand/Schnee absticht
        c.lineWidth = 4;
        c.strokeStyle = "#000";
        c.stroke();
      }
      formPfad(NPC_FORM, px, py, ed.erwachte === "hervorheben" ? r + 1 : r);
      c.lineWidth = 2;
      c.strokeStyle = erwacht ? RING_ERWACHT : RING_QI_BEGABT;
      c.stroke();
    }
  }
  c.globalAlpha = 1;
}

/** Legt den Pfad einer Figur um (px, py) mit "Radius" r an (Kreis, Dreieck). */
function formPfad(form: Form, px: number, py: number, r: number): void {
  const c = ed.ctx!;
  c.beginPath();
  switch (form) {
    case "dreieck":
      c.moveTo(px, py - r * 1.15);
      c.lineTo(px + r, py + r * 0.85);
      c.lineTo(px - r, py + r * 0.85);
      c.closePath();
      break;
    default:
      c.arc(px, py, r, 0, 2 * Math.PI);
  }
}

function drawPlayers(): void {
  const radius = Math.max(ed.scale / 2 - 1, 2);
  for (const player of ed.connection!.db.player.iter()) {
    if (player.mapId !== ed.currentMapId) continue;
    const px = player.posX * ed.scale + ed.scale / 2;
    const py = player.posY * ed.scale + ed.scale / 2;
    const selected = player.playerId === ed.selectedPlayerId;
    formPfad(SPIELER_FORM, px, py, (selected ? radius + 1 : radius) + 1);
    ed.ctx!.fillStyle = SPIELER_FARBE;
    ed.ctx!.fill();
    ed.ctx!.lineWidth = selected ? 2 : 1;
    ed.ctx!.strokeStyle = selected ? "#fff" : player.playerId === ed.hoverPlayerId ? "#ffe680" : "#000";
    ed.ctx!.stroke();
  }
}

/** Wahrnehmungsradius, Laufziel und Streifzugziel des ausgewählten NPCs. */
function drawSelectionOverlay(): void {
  if (ed.selectedNpcId === null) return;
  const npc = ed.connection!.db.npc.NpcId.find(ed.selectedNpcId);
  if (!npc || npc.mapId !== ed.currentMapId) return;
  const cx = npc.posX * ed.scale + ed.scale / 2;
  const cy = npc.posY * ed.scale + ed.scale / 2;

  const profil = ed.connection!.db.npcProfil.Art.find(npc.art);
  if (profil) {
    const r = profil.wahrnehmungsradius;
    ed.ctx!.fillStyle = "rgba(255,255,255,0.08)";
    ed.ctx!.fillRect((npc.posX - r) * ed.scale, (npc.posY - r) * ed.scale, (2 * r + 1) * ed.scale, (2 * r + 1) * ed.scale);
    ed.ctx!.strokeStyle = "rgba(255,255,255,0.5)";
    ed.ctx!.lineWidth = 1;
    ed.ctx!.strokeRect((npc.posX - r) * ed.scale + 0.5, (npc.posY - r) * ed.scale + 0.5, (2 * r + 1) * ed.scale - 1, (2 * r + 1) * ed.scale - 1);
  }

  const eigenerBau = npc.gruppeId !== 0n ? ed.connection!.db.bau.GruppeId.find(npc.gruppeId) : undefined;
  if (eigenerBau) {
    ed.ctx!.beginPath();
    ed.ctx!.moveTo(cx, cy);
    ed.ctx!.lineTo(eigenerBau.x * ed.scale + ed.scale / 2, eigenerBau.y * ed.scale + ed.scale / 2);
    ed.ctx!.strokeStyle = "#fff";
    ed.ctx!.lineWidth = 2;
    ed.ctx!.setLineDash([2, 3]);
    ed.ctx!.stroke();
    ed.ctx!.setLineDash([]);
    ed.ctx!.strokeRect(eigenerBau.x * ed.scale - 1, eigenerBau.y * ed.scale - 1, ed.scale + 2, ed.scale + 2);
  }

  const einblick = ownEinblick();
  if (!einblick || einblick.npcId !== npc.npcId) return;
  const linie = (x: number, y: number, farbe: string) => {
    ed.ctx!.beginPath();
    ed.ctx!.moveTo(cx, cy);
    ed.ctx!.lineTo(x * ed.scale + ed.scale / 2, y * ed.scale + ed.scale / 2);
    ed.ctx!.strokeStyle = farbe;
    ed.ctx!.lineWidth = 2;
    ed.ctx!.stroke();
    ed.ctx!.strokeRect(x * ed.scale, y * ed.scale, ed.scale, ed.scale);
  };
  if (einblick.streifzielX !== 0 || einblick.streifzielY !== 0) {
    ed.ctx!.setLineDash([4, 3]);
    linie(einblick.streifzielX, einblick.streifzielY, "#80c0ff");
    ed.ctx!.setLineDash([]);
  }
  if (einblick.hatZiel) {
    const flucht = einblick.aktion === 4 || einblick.aktion === 5;
    linie(einblick.zielX, einblick.zielY, flucht ? "#ff8080" : "#ffe680");
  }
}
