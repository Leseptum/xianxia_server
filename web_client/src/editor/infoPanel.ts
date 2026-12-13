// Info-Tab: Auswahl-Details, Bestand/Verlauf, Artprofile, Knöpfe der Kultivierung.
import { NPC_ART_MENSCH, NPC_ART_NAMES } from "@xianxia/gemeinsam/npc";
import { herrschaftenText, verlaufZeilen } from "./abfragen";
import { formatDauer, sparklinePunkte, verlaufSummieren } from "./editorInfo";
import { npcDetailHtml, playerDetailHtml, profilHtml, punktHtml } from "./infoHtml";
import { clearError, reportError } from "./meldungen";
import { ed } from "./zustand";

/** Klicks auf die Knöpfe in der Auswahl-Info (per Delegation: die Info wird sekündlich neu geschrieben). */
function bindKultivierungKnoepfe(): void {
  document.getElementById("auswahl-info")!.addEventListener("click", (e) => {
    const knopf = (e.target as HTMLElement).closest<HTMLButtonElement>("button[data-qi-aktion]");
    if (!knopf || ed.selectedNpcId === null) return;
    const k = ed.connection!.db.kultivierung.NpcId.find(ed.selectedNpcId);
    if (!k) return;
    if (knopf.dataset.qiAktion === "zug") {
      const zug = Number((document.getElementById("zug-select") as HTMLSelectElement).value);
      let stufe = Number((document.getElementById("zug-stufe") as HTMLInputElement).value) || 0;
      if (zug !== 0 && stufe === 0) stufe = 1; // ein Zug gibt es erst ab Stufe 1
      if (zug === 0) stufe = 0;
      ed.connection!.reducers
        .menschZugSetzen({ npcId: ed.selectedNpcId, charakterzug: zug, stufe })
        .then(clearError)
        .catch(reportError);
      return;
    }
    const begabt = knopf.dataset.qiAktion === "begabt" ? !k.qiBegabt : k.qiBegabt;
    const qi = knopf.dataset.qiAktion === "fuellen" ? k.qiMaximum : k.qi;
    ed.connection!.reducers.menschQiSetzen({ npcId: ed.selectedNpcId, qiBegabt: begabt, qi }).catch(reportError);
  });
}

export function refreshAuswahl(): void {
  const el = document.getElementById("auswahl-info");
  if (!el || !ed.connection) return;
  // Nicht neu zeichnen, während in der Auswahl-Info ein Feld bedient wird (Zug-Auswahl, Stufe) - sonst
  // setzt die sekündliche Auffrischung die Eingabe zurück.
  const fokus = document.activeElement;
  if (fokus && el.contains(fokus) && (fokus.tagName === "SELECT" || fokus.tagName === "INPUT")) return;
  if (ed.selectedNpcId !== null) {
    const npc = ed.connection.db.npc.NpcId.find(ed.selectedNpcId);
    el.innerHTML = npc ? npcDetailHtml(npc) : "NPC nicht mehr vorhanden.";
  } else if (ed.selectedPlayerId !== null) {
    const p = ed.connection.db.player.PlayerId.find(ed.selectedPlayerId);
    el.innerHTML = p ? playerDetailHtml(p) : "Spieler nicht mehr vorhanden.";
  } else {
    el.textContent = "Nichts ausgewählt - Linksklick auf einen NPC oder Spieler.";
  }
}

function refreshBestand(): void {
  const tabelle = document.getElementById("bestand-tabelle")!;
  const arten = NPC_ART_NAMES.length;
  const anzahl = new Array<number>(arten).fill(0);
  let gesamt = 0;
  for (const npc of ed.connection!.db.npc.iter()) {
    if (npc.mapId !== ed.currentMapId) continue;
    if (npc.art < arten) anzahl[npc.art]++;
    gesamt++;
  }
  let begabt = 0;
  let erwacht = 0;
  for (const k of ed.connection!.db.kultivierung.iter()) {
    if (k.mapId !== ed.currentMapId) continue;
    if (k.qiBegabt) begabt++;
    if (k.stufe >= 1) erwacht++;
  }
  document.getElementById("bestand-summe")!.textContent =
    anzahl[NPC_ART_MENSCH] > 0
      ? `${gesamt} NPCs · Kultivierung: ${begabt} Qi-begabt, ${erwacht} erwacht · ${herrschaftenText()}`
      : `${gesamt} NPCs`;

  const fenster = Number((document.getElementById("verlauf-fenster") as HTMLSelectElement).value) || 10;
  const verlauf = verlaufZeilen();
  const summen = verlaufSummieren(verlauf, fenster, arten);

  const zelle = (n: number, vorzeichen: string) => (n ? `<td>${vorzeichen}${n}</td>` : `<td class="leise">-</td>`);
  let html =
    `<tr><th>Art</th><th title="lebend">Anz.</th><th title="Bestand über den gespeicherten Verlauf">Verlauf</th>` +
    `<th title="geboren">Geb.</th><th title="verhungert">Hung.</th><th title="an Altersschwäche gestorben">Alter</th>` +
    `<th title="von NPCs getötet">Ger.</th><th title="von Spielern getötet">Sp.</th></tr>`;
  for (let art = 0; art < arten; art++) {
    html +=
      `<tr>` +
      `<td>${punktHtml(art)}${NPC_ART_NAMES[art]}</td>` +
      `<td class="${anzahl[art] === 0 ? "null" : ""}">${anzahl[art]}</td>` +
      `<td><canvas width="44" height="14" data-spark="${art}"></canvas></td>` +
      zelle(summen.geboren[art], "+") +
      zelle(summen.verhungert[art], "−") +
      zelle(summen.altersschwach[art], "−") +
      zelle(summen.gerissen[art], "−") +
      zelle(summen.durchSpieler[art], "−") +
      `</tr>`;
  }
  tabelle.innerHTML = html;

  // Sparklines: Bestand über die gesamte gespeicherte Historie (bis 12 h), je Art auf ihr Maximum skaliert.
  for (const c of Array.from(tabelle.querySelectorAll<HTMLCanvasElement>("canvas[data-spark]"))) {
    const art = Number(c.dataset.spark);
    const werte = verlauf.map((v) => v.bestand[art] ?? 0);
    werte.push(anzahl[art]);
    const g = c.getContext("2d")!;
    const punkte = sparklinePunkte(werte, c.width - 2, c.height - 3);
    g.beginPath();
    punkte.forEach(([x, y], i) => (i === 0 ? g.moveTo(x + 1, y + 1.5) : g.lineTo(x + 1, y + 1.5)));
    g.strokeStyle = anzahl[art] === 0 ? "#e67878" : "#9ad09a";
    g.lineWidth = 1;
    g.stroke();
  }

  const stand = document.getElementById("verlauf-stand")!;
  if (verlauf.length === 0) {
    stand.textContent = "Noch kein Verlauf - der Server schreibt etwa jede Minute eine Zeile.";
  } else {
    const dauerMin = Math.round(Number(verlauf[verlauf.length - 1].zeitUs - verlauf[0].zeitUs) / 60e6);
    stand.textContent =
      `Zähler über ${summen.zeilen} Minute(n). Verlauf: ${verlauf.length} Einträge über ${formatDauer(dauerMin * 60)}. ` +
      `Zähler beginnen nach einem Publish neu.`;
  }
}

export function renderProfiles(): void {
  const liste = document.getElementById("profile-liste");
  if (!liste || !ed.connection) return;
  const offen = new Set(
    Array.from(liste.querySelectorAll<HTMLDetailsElement>("details[open]")).map((d) => d.dataset.art)
  );
  const profile = Array.from(ed.connection.db.npcProfil.iter()).sort((a, b) => a.art - b.art);
  if (profile.length === 0) {
    liste.innerHTML = `<p class="editor-hint">Profile werden geladen...</p>`;
    return;
  }
  liste.innerHTML = profile
    .map((p) => {
      return (
        `<details data-art="${p.art}"${offen.has(String(p.art)) ? " open" : ""}>` +
        `<summary>${punktHtml(p.art)}${NPC_ART_NAMES[p.art] ?? p.art}</summary>` +
        `<div class="info-block">${profilHtml(p)}</div></details>`
      );
    })
    .join("");
}

export function refreshInfoPanel(): void {
  if (!ed.connection || ed.currentMapId === null) return;
  refreshAuswahl();
  if (ed.currentTool !== "info") return;
  refreshBestand();
}

export function bindInfoPanel(): void {
  document.getElementById("verlauf-fenster")!.addEventListener("change", refreshInfoPanel);
  bindKultivierungKnoepfe();
  // Tabellen sekündlich auffrischen (ein NpcTick pro Sekunde) statt bei jedem der
  // hunderten Zeilen-Callbacks.
  window.setInterval(refreshInfoPanel, 1000);
}
