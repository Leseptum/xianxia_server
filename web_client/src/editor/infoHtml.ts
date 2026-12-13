// HTML-Bausteine der Info-Anzeigen (Auswahl, Tooltip, Artprofile).
import type { Npc as NpcRow, NpcProfil as ProfilRow, Player as PlayerRow } from "@xianxia/gemeinsam/module_bindings/types";
import { CHARAKTERZUG_NAMEN, kannSammeln, lebensdauerMitStufe, NPC_ART_MENSCH, NPC_ART_NAMES } from "@xianxia/gemeinsam/npc";
import { bauBeschreibung, findNpcAt, ownEinblick } from "./abfragen";
import { AKTION_NAMEN, artenAusMaske, AUSDAUER_NAMEN, ERNAEHRUNG_NAMEN, escapeHtml, formatDauer, name, NPC_FORM, npcFarbe, zugWirkungen } from "./editorInfo";
import { ed } from "./zustand";

/** Kultivierung eines Menschen (Tabelle kultivierung) für die Auswahl-Info, mit Editor-Knöpfen. */
function kultivierungHtml(npc: NpcRow): string {
  const k = ed.connection!.db.kultivierung.NpcId.find(npc.npcId);
  if (!k) return zeile("Kultivierung", "noch keine (wird im nächsten Tick angelegt)");
  let html = zeile("Qi", `${k.qi}/${k.qiMaximum}`);
  html += balken(Number(k.qi) / Math.max(1, Number(k.qiMaximum)), null, kannSammeln(k) ? "" : "warn");
  html += zeile("Stufe", k.stufe >= 1 ? `<b>${k.stufe}</b> (erwacht)` : "0");
  html += zeile("Begabung", `${k.begabung} / 100`);
  const sammeln = k.qiBegabt ? "ja, Qi-begabt geboren" : k.stufe >= 1 ? "ja, seit dem Erwachen" : "nein - nur durch Spenden";
  html += zeile("Sammelt Qi", sammeln);
  html += zeile("Charakterzug", CHARAKTERZUG_NAMEN[k.charakterzug] || "noch keiner (ab Stufe 1)");
  if (k.charakterzug !== 0) {
    const { aktiv, gesperrt } = zugWirkungen(k.charakterzug, k.stufe);
    const liste =
      aktiv.map((w) => escapeHtml(w.text)).join("<br>") +
      gesperrt.map((w) => `<br><span class="leise">ab Stufe ${w.stufe}: ${escapeHtml(w.text)}</span>`).join("");
    html += zeile("Wirkungen", liste || `<span class="leise">noch keine umgesetzt</span>`);
  }
  html +=
    `<div class="knopf-zeile">` +
    `<button type="button" data-qi-aktion="begabt">${k.qiBegabt ? "Qi-Begabung entfernen" : "Qi-begabt machen"}</button>` +
    `<button type="button" data-qi-aktion="fuellen">Qi auffüllen</button>` +
    `</div>`;
  // Zum Testen: Charakterzug und Stufe direkt setzen (MenschZugSetzen).
  const optionen = CHARAKTERZUG_NAMEN.map(
    (n, i) => `<option value="${i}"${i === k.charakterzug ? " selected" : ""}>${i === 0 ? "– keiner –" : escapeHtml(n)}</option>`
  ).join("");
  html +=
    `<div class="knopf-zeile">` +
    `<select id="zug-select">${optionen}</select>` +
    `<input type="number" id="zug-stufe" min="0" max="30" value="${k.stufe}" style="width:3.5em" title="Stufe">` +
    `<button type="button" data-qi-aktion="zug">Zug setzen</button>` +
    `</div>`;
  return html;
}

/** Herrschaft eines Menschen (Tabelle lehen, kern/Simulation/Herrschaft.cs): frei, Herrscher oder beherrscht. */
function herrschaftHtml(npc: NpcRow): string {
  const lehen = npc.gruppeId !== 0n ? ed.connection!.db.lehen.GruppeId.find(npc.gruppeId) : undefined;
  if (!lehen) return zeile("Herrschaft", npc.gruppeId === 0n ? "keine (ohne Familie)" : "frei");
  let familien = 0;
  for (const l of ed.connection!.db.lehen.iter()) if (l.mapId === ed.currentMapId && l.herrscherId === lehen.herrscherId) familien++;
  const umfang = `${familien} ${familien === 1 ? "Familie" : "Familien"}`;
  if (lehen.herrscherId === npc.npcId) return zeile("Herrschaft", `<b>regiert</b> ${umfang}`);
  const k = ed.connection!.db.kultivierung.NpcId.find(lehen.herrscherId);
  const titel = k ? `${CHARAKTERZUG_NAMEN[k.charakterzug] || "ohne Zug"}, Stufe ${k.stufe}` : "?";
  return zeile("Herrschaft", `Herrscher #${lehen.herrscherId} (${escapeHtml(titel)}), ${umfang}`);
}

/** Kleines Legendensymbol in Artfarbe (CSS-Klassen in editor.css). */
export function punktHtml(art: number): string {
  return `<span class="punkt ${NPC_FORM}" style="background:${npcFarbe(art)}"></span>`;
}

export function npcTipHtml(npc: NpcRow): string {
  let html = `<b>${NPC_ART_NAMES[npc.art] ?? `Art ${npc.art}`}</b> #${npc.npcId}<br>HP ${npc.hp}/${npc.hpMaximum} · (${npc.posX}, ${npc.posY})`;
  const einblick = ownEinblick();
  if (einblick && einblick.npcId === npc.npcId) html += `<br>${name(AKTION_NAMEN, einblick.aktion)}`;
  return html;
}

export function playerTipHtml(p: PlayerRow): string {
  return (
    `<b>${escapeHtml(p.name)}</b> (Spieler #${p.playerId})<br>` +
    `Stufe ${p.stufe} · HP ${p.hp}/${p.hpMaximum} · Qi ${p.qi}/${p.qiMaximum}<br>` +
    `${p.online ? "online" : "offline"} · ${p.tode} Tode`
  );
}

function zeile(schluessel: string, wert: string): string {
  return `<div class="zeile"><span class="schluessel">${schluessel}</span><span class="wert">${wert}</span></div>`;
}

function balken(anteil: number, marke: number | null, klasse: string): string {
  const pct = Math.min(Math.max(anteil, 0), 1) * 100;
  const m = marke !== null ? `<i style="left:${Math.min(Math.max(marke, 0), 1) * 100}%"></i>` : "";
  return `<div class="balken"><span class="${klasse}" style="width:${pct}%"></span>${m}</div>`;
}

function zielBeschreibung(x: number, y: number): string {
  let text = `(${x}, ${y})`;
  const ziel = findNpcAt(x, y);
  if (ziel) text += ` - ${NPC_ART_NAMES[ziel.art]} #${ziel.npcId}`;
  for (const p of ed.connection!.db.player.iter()) {
    if (p.mapId === ed.currentMapId && Math.floor(p.posX) === x && Math.floor(p.posY) === y) {
      text += ` - Spieler ${escapeHtml(p.name)}`;
      break;
    }
  }
  return text;
}

export function npcDetailHtml(npc: NpcRow): string {
  const profil = ed.connection!.db.npcProfil.Art.find(npc.art);
  let html = `<b>${NPC_ART_NAMES[npc.art]}</b> #${npc.npcId}`;
  html += zeile("HP", `${npc.hp}/${npc.hpMaximum}`) + balken(npc.hp / Math.max(1, npc.hpMaximum), null, "");
  html += zeile("Position", `(${npc.posX}, ${npc.posY})`);
  if (npc.art === NPC_ART_MENSCH) html += kultivierungHtml(npc) + herrschaftHtml(npc);

  const e = ownEinblick();
  if (!e || e.npcId !== npc.npcId) return html + `<p class="editor-hint">Verhalten wird geladen...</p>`;

  html += zeile("Tut gerade", `<b>${name(AKTION_NAMEN, e.aktion)}</b>`);
  if (e.hatZiel) html += zeile("Laufziel", zielBeschreibung(e.zielX, e.zielY));

  if (profil && profil.ernaehrung !== 0) {
    const verhungert = Math.max(1, profil.verhungertNachS);
    const anteil = e.sattSeitS / verhungert;
    const klasse = !e.hungrig ? "" : anteil > 0.75 ? "krit" : "warn";
    html += zeile(
      "Hunger",
      `${e.hungrig ? "<b>hungrig</b>" : "satt"} - letzte Mahlzeit vor ${formatDauer(e.sattSeitS)}<br>` +
        `hungrig ab ${formatDauer(profil.hungrigNachS)}, verhungert ab ${formatDauer(profil.verhungertNachS)}`
    );
    html += balken(anteil, profil.hungrigNachS / verhungert, klasse);
  } else if (profil) {
    html += zeile("Hunger", "braucht keine Nahrung");
  } else {
    html += zeile("Hunger", "Profil fehlt (Server kennt die Art noch nicht?)");
  }

  if (profil && profil.lebensdauerS > 0) {
    // Menschen leben pro Kultivierungsstufe länger (lebensdauerMitStufe).
    const stufe = npc.art === NPC_ART_MENSCH ? ed.connection!.db.kultivierung.NpcId.find(npc.npcId)?.stufe ?? 0 : 0;
    const leben = lebensdauerMitStufe(profil.lebensdauerS, stufe);
    html += zeile(
      "Alter",
      `${formatDauer(e.alterS)} von ${formatDauer(leben)}${stufe > 0 ? ` (Stufe ${stufe})` : ""} ${e.erwachsen ? "(erwachsen)" : `(erwachsen ab ${formatDauer(profil.erwachsenAbS)})`}`
    );
    html += balken(e.alterS / leben, profil.erwachsenAbS / leben, e.alterS > leben ? "krit" : "");
  } else if (profil) {
    html += zeile("Alter", `${formatDauer(e.alterS)} (unsterblich)`);
  } else {
    html += zeile("Alter", `${formatDauer(e.alterS)} (Profil fehlt)`);
  }

  let ausdauer = name(AUSDAUER_NAMEN, e.ausdauer);
  if (e.ausdauerRestS > 0) ausdauer += ` (noch ${formatDauer(e.ausdauerRestS)})`;
  html += zeile("Ausdauer", ausdauer);

  if (e.gruppeId !== 0n) {
    const gruender = e.gruppeId === npc.npcId ? "selbst Gründer" : `Gründer #${e.gruppeId}`;
    html += zeile("Gruppe", `${e.gruppenGroesse || "?"} Mitglieder, ${gruender}`);
  } else {
    html += zeile("Gruppe", "Einzelgänger");
  }
  html += zeile("Bau", bauBeschreibung(e.gruppeId));

  if (e.alarmRestS > 0) {
    let feind = "?";
    if (e.feindNpcId !== 0n) {
      const f = ed.connection!.db.npc.NpcId.find(e.feindNpcId);
      feind = f ? `${NPC_ART_NAMES[f.art]} #${f.npcId}` : `NPC #${e.feindNpcId}`;
    } else if (e.feindSpielerId !== 0n) {
      const f = ed.connection!.db.player.PlayerId.find(e.feindSpielerId);
      feind = f ? `Spieler ${escapeHtml(f.name)}` : `Spieler #${e.feindSpielerId}`;
    }
    html += zeile("Alarm", `<b>${feind}</b>, noch ${formatDauer(e.alarmRestS)}`);
  }

  if (e.streifzielX !== 0 || e.streifzielY !== 0) {
    html += zeile("Streifzugziel", `(${e.streifzielX}, ${e.streifzielY})`);
  }

  let fortpflanzung: string;
  if (!profil || profil.wurfgroesse === 0) fortpflanzung = "pflanzt sich nicht fort";
  else if (!e.erwachsen) fortpflanzung = "noch nicht erwachsen";
  else if (e.hungrig) fortpflanzung = "zu hungrig";
  else if (e.fortpflanzungInS > 0) fortpflanzung = `in ${formatDauer(e.fortpflanzungInS)}`;
  else fortpflanzung = "bereit (braucht ein ebenfalls bereites Gruppenmitglied am Bau)";
  html += zeile("Fortpflanzung", fortpflanzung);
  return html;
}

export function playerDetailHtml(p: PlayerRow): string {
  return (
    `<b>${escapeHtml(p.name)}</b> (Spieler #${p.playerId})` +
    zeile("Status", p.online ? "online" : "offline") +
    zeile("HP", `${p.hp}/${p.hpMaximum}`) +
    balken(p.hp / Math.max(1, p.hpMaximum), null, "") +
    zeile("Qi", `${p.qi}/${p.qiMaximum}`) +
    zeile("Begabung", p.begabung > 0 ? `${p.begabung} / 100` : "noch nicht gewürfelt (beim nächsten Login)") +
    zeile("Stufe", String(p.stufe)) +
    zeile("Tode", String(p.tode)) +
    zeile("Position", `(${p.posX.toFixed(1)}, ${p.posY.toFixed(1)})`)
  );
}

export function profilHtml(p: ProfilRow): string {
  const liste = (m: number) => artenAusMaske(m).join(", ") || "-";
  let html = "";
  html += zeile("HP / Schaden", `${p.hpMaximum} / ${p.schaden}`);
  html += zeile("Wahrnehmung", `${p.wahrnehmungsradius} Kacheln`);
  html += zeile("Ernährung", name(ERNAEHRUNG_NAMEN, p.ernaehrung));
  html += zeile("Jagt", liste(p.beuteMaske));
  html += zeile("Flieht vor", liste(p.bedrohungMaske) + (p.fliehtVorSpielern ? ", Spielern" : ""));
  html += zeile(
    "Spieler",
    [p.greiftSpielerAn ? "greift an" : "", p.fliehtVorSpielern ? "flieht" : ""]
      .filter(Boolean)
      .join(", ") || "ignoriert"
  );
  html += zeile(
    "Sprint",
    p.sprintSchritte > 1
      ? `${p.sprintSchritte} Felder/s für ${formatDauer(p.sprintDauerS)}, dann ${formatDauer(p.erholungS)} erschöpft`
      : "kein Sprint"
  );
  html += zeile("Masse", `${p.masse} kg`);
  if (p.ernaehrung !== 0) {
    html += zeile("Hunger", `hungrig nach ${formatDauer(p.hungrigNachS)}, verhungert nach ${formatDauer(p.verhungertNachS)}`);
  }
  html += zeile(
    "Leben",
    p.lebensdauerS > 0 ? `${formatDauer(p.lebensdauerS)} (erwachsen ab ${formatDauer(p.erwachsenAbS)})` : "unsterblich"
  );
  html += zeile(
    "Nachwuchs",
    p.wurfgroesse > 0 ? `${p.wurfgroesse} je Wurf, alle ${formatDauer(p.reproCooldownS)}` : "keiner"
  );
  html += zeile("Gruppe", p.gruppeMax > 1 ? `${p.gruppeMin}-${p.gruppeMax}` : "Einzelgänger");
  html += zeile("Wandern", p.wandertBeiLeerlauf ? `${Math.round(p.wanderChance * 100)} % pro Tick` : "bleibt stehen");
  html += zeile("Spawngewicht", String(p.spawnGewicht));
  return html;
}
