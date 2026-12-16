// Werkzeug-Tabs, Terrain-/NPC-Paletten, Zoom-/Folgen-/Bau-Linien-/Erwachte-/Herrschafts-Bedienelemente.
import { NPC_ART_NAMES } from "@xianxia/gemeinsam/npc";
import { bodenColorCss } from "@xianxia/gemeinsam/world";
import { setFollow } from "./auswahl";
import { clamp255 } from "./bedienung";
import { kontrast, NPC_ART_FARBEN } from "./editorInfo";
import { refreshInfoPanel } from "./infoPanel";
import { setScale } from "./kamera";
import { BODEN_NAMES, istBauBoden } from "./konstanten";
import { type BauLinien, ed, ERWACHTEN_ANSICHTEN, type ErwachtenAnsicht, type HerrschaftsAnsicht, type Pinsel, scheduleRender, type Tool, TOOLS } from "./zustand";

export function buildPalette(): void {
  const palette = document.getElementById("boden-palette")!;
  for (const bodenKey of Object.keys(BODEN_NAMES)) {
    const boden = Number(bodenKey);
    // Baue/Langhäuser bauen die NPCs selbst (Tabelle Bau); ein gemalter Bau hätte keine Gruppe und zerfiele nie.
    if (istBauBoden(boden)) continue;
    const button = document.createElement("button");
    button.type = "button";
    button.className = "boden-swatch";
    button.textContent = BODEN_NAMES[boden];
    button.style.background = bodenColorCss(boden);
    button.dataset.boden = String(boden);
    if (boden === ed.brush.boden) button.classList.add("selected");
    button.addEventListener("click", () => {
      ed.brush.boden = boden;
      for (const el of Array.from(palette.children)) el.classList.remove("selected");
      button.classList.add("selected");
    });
    palette.appendChild(button);
  }
}

export function bindResourceInputs(): void {
  const bindings: Array<[string, keyof Pinsel]> = [
    ["brush-kraeuter", "kraeuter"],
    ["brush-spirit-stones", "spiritStones"],
    ["brush-holz", "holz"],
    ["brush-erz", "erz"],
  ];
  for (const [id, key] of bindings) {
    document.getElementById(id)!.addEventListener("input", (e) => {
      ed.brush[key] = clamp255(Number((e.target as HTMLInputElement).value) || 0);
    });
  }
}

export function buildNpcPalette(): void {
  const palette = document.getElementById("npc-palette")!;
  for (let art = 0; art < NPC_ART_NAMES.length; art++) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "npc-swatch";
    button.textContent = NPC_ART_NAMES[art];
    button.style.background = NPC_ART_FARBEN[art];
    button.style.color = kontrast(NPC_ART_FARBEN[art]);
    if (art === ed.npcBrush.art) button.classList.add("selected");
    button.addEventListener("click", () => {
      ed.npcBrush = { art };
      for (const el of Array.from(palette.children)) el.classList.remove("selected");
      button.classList.add("selected");
    });
    palette.appendChild(button);
  }
}

export function bindToolTabs(): void {
  const tabs = Array.from(document.querySelectorAll<HTMLButtonElement>(".tool-tab"));
  for (const tab of tabs) {
    tab.addEventListener("click", () => {
      ed.currentTool = tab.dataset.tool as Tool;
      for (const t of tabs) t.classList.toggle("selected", t === tab);
      for (const panelTool of TOOLS) {
        document.getElementById(`${panelTool}-panel`)!.classList.toggle("hidden", panelTool !== ed.currentTool);
      }
      // Die Auswahl bleibt über Tabs hinweg erhalten (im NPC-Tab auswählen, im Info-Tab ansehen).
      ed.draggingNpcId = null;
      ed.draggingPlayerId = null;
      refreshInfoPanel();
      scheduleRender();
    });
  }
}

export function bindZoomControls(): void {
  document.getElementById("zoom-in-button")!.addEventListener("click", () => setScale(ed.scale + 1));
  document.getElementById("zoom-out-button")!.addEventListener("click", () => setScale(ed.scale - 1));
  document.getElementById("follow-checkbox")!.addEventListener("change", (e) => {
    setFollow((e.target as HTMLInputElement).checked);
  });
  const linienSelect = document.getElementById("bau-linien") as HTMLSelectElement;
  linienSelect.value = ed.bauLinien;
  linienSelect.addEventListener("change", () => {
    ed.bauLinien = linienSelect.value as BauLinien;
    localStorage.setItem("editor.bauLinien", ed.bauLinien);
    scheduleRender();
  });
}

const ERWACHTE_TEXT: Record<ErwachtenAnsicht, string> = {
  ringe: "Erwachte: Ringe",
  hervorheben: "Erwachte: hervorgehoben",
  aus: "Erwachte: aus",
};

/** Knopf "Erwachte" (schaltet Ringe -> hervorheben -> aus durch) und Auswahl "Herrschaften". */
export function bindAnsichtControls(): void {
  const knopf = document.getElementById("erwachte-knopf") as HTMLButtonElement;
  const zeigen = () => {
    knopf.textContent = ERWACHTE_TEXT[ed.erwachte];
    knopf.classList.toggle("selected", ed.erwachte === "hervorheben");
  };
  zeigen();
  knopf.addEventListener("click", () => {
    ed.erwachte = ERWACHTEN_ANSICHTEN[(ERWACHTEN_ANSICHTEN.indexOf(ed.erwachte) + 1) % ERWACHTEN_ANSICHTEN.length];
    localStorage.setItem("editor.erwachte", ed.erwachte);
    zeigen();
    scheduleRender();
  });

  const herrschaften = document.getElementById("herrschaften-ansicht") as HTMLSelectElement;
  herrschaften.value = ed.herrschaften;
  herrschaften.addEventListener("change", () => {
    ed.herrschaften = herrschaften.value as HerrschaftsAnsicht;
    localStorage.setItem("editor.herrschaften", ed.herrschaften);
    scheduleRender();
  });
}
