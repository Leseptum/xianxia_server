import { tables, type DbConnection } from "./module_bindings";
import type {
  Bau as BauRow,
  Npc as NpcRow,
  NpcEinblick as EinblickRow,
  NpcProfil as ProfilRow,
  OekoVerlauf as VerlaufRow,
  Player as PlayerRow,
} from "./module_bindings/types";
import { connect } from "./connection";
import { sha256Hex } from "./sha256";
import { loadWorld, biomRgb, bodenColorCss, BIOM, BODEN, type WorldGrid, type Tile } from "./world";
import {
  karteGenerieren,
  STANDARD_PARAMETER,
  KARTE_BREITE,
  KARTE_HOEHE,
  type KartenErgebnis,
  type KartenParameter,
} from "./kartengenerator";
import {
  biomAnteile,
  gerundet,
  gleicheParameter,
  parameterBereinigen,
  vorschauPixel,
  type VorschauModus,
} from "./kartenVorschau";
import { CHARAKTERZUG_NAMEN, NPC_ART_MENSCH, NPC_ART_NAMES, kannSammeln, lebensdauerMitStufe } from "./npc";
import {
  NPC_ART_FARBEN,
  NPC_FORM,
  SPIELER_FARBE,
  SPIELER_FORM,
  kontrast,
  npcFarbe,
  type Form,
  AKTION_NAMEN,
  AUSDAUER_NAMEN,
  ERNAEHRUNG_NAMEN,
  artenAusMaske,
  escapeHtml,
  formatDauer,
  naechsterPunkt,
  name,
  sparklinePunkte,
  verlaufSummieren,
  zugWirkungen,
} from "./editorInfo";

const BIOM_NAMES: Record<number, string> = {
  [BIOM.WASSER]: "Wasser",
  [BIOM.STRAND]: "Strand",
  [BIOM.EBENE]: "Ebene",
  [BIOM.WALD]: "Wald",
  [BIOM.BERG]: "Berg",
  [BIOM.SCHNEE]: "Schnee",
  [BIOM.WUESTE]: "Wüste",
  [BIOM.SUMPF]: "Sumpf",
};

const BODEN_NAMES: Record<number, string> = {
  [BODEN.WASSER]: "Wasser",
  [BODEN.SAND]: "Sand",
  [BODEN.GRAS]: "Gras",
  [BODEN.WALDBODEN]: "Waldboden",
  [BODEN.FELS]: "Fels",
  [BODEN.SCHNEE]: "Schnee",
  [BODEN.SCHLAMM]: "Schlamm",
  [BODEN.ERDE]: "Erde",
  [BODEN.HASENBAU]: "Hasenbau",
  [BODEN.WOLFSBAU]: "Wolfsbau",
  [BODEN.LANGHAUS]: "Langhaus",
};

/** Boden des Baus je NpcArt (NPC_VERHALTEN[art].BauBoden) und seine Breite in Kacheln ab Bau.x. */
const BAU_BODEN = [BODEN.HASENBAU, BODEN.WOLFSBAU, BODEN.LANGHAUS];
const BAU_BREITE = [1, 1, 2];
const istBauBoden = (boden: number) => (BAU_BODEN as readonly number[]).includes(boden);

/** Terrain-Pinsel: Boden + Ressourcen. Das Biom malt der Editor nicht (Generatorwert). */
type Pinsel = Omit<Tile, "biom">;

type Tool = "info" | "terrain" | "npc" | "player";
const TOOLS: Tool[] = ["info", "terrain", "npc", "player"];

let connection: DbConnection | null = null;

let scale = 4; // pixel/Kachel, per Zoom verstellbar (siehe setScale)
const brush: Pinsel = { boden: BODEN.GRAS, kraeuter: 0, spiritStones: 0, holz: 0, erz: 0 };
let npcBrush = { art: 0 };

let currentMapId: number | null = null;
let currentTool: Tool = "info";
let selectedNpcId: bigint | null = null;
let selectedPlayerId: bigint | null = null;
let draggingNpcId: bigint | null = null;
let draggingPlayerId: bigint | null = null;
let hoverNpcId: bigint | null = null;
let hoverPlayerId: bigint | null = null;
let followSelection = false;
/** Linien von jedem Tier zum Bau seiner Gruppe: nur Wölfe (Standard), nur Menschen, alle oder aus. */
type BauLinien = "woelfe" | "menschen" | "alle" | "aus";
let bauLinien: BauLinien = (localStorage.getItem("editor.bauLinien") as BauLinien | null) ?? "woelfe";

let worldGrid: WorldGrid | null = null;
let canvas: HTMLCanvasElement | null = null;
let canvasWrap: HTMLElement | null = null;
let ctx: CanvasRenderingContext2D | null = null;
let painting = false;
let lastPaintedTile: { x: number; y: number } | null = null;
let lastMouse: { clientX: number; clientY: number } | null = null;
let panning: { startX: number; startY: number; scrollLeft: number; scrollTop: number } | null = null;
let renderPending = false;
let mapSubscription: { unsubscribe(): void } | null = null;

function setStatus(message: string): void {
  document.getElementById("editor-status")!.textContent = message;
}

function setLoginStatus(message: string, isError: boolean): void {
  const el = document.getElementById("login-status")!;
  el.textContent = message;
  el.style.color = isError ? "#e67878" : "#96e696";
}

/** Reads this tab's own editor_session row via the SDK's unique-index lookup on Owner. */
function ownSessionAuthorized(): boolean {
  const session = connection!.db.editorSession.Owner.find(connection!.identity!);
  return !!session && session.authorized;
}

function showError(message: string): void {
  const banner = document.getElementById("error-banner")!;
  banner.textContent = message;
  banner.classList.remove("hidden");
}

function clearError(): void {
  document.getElementById("error-banner")!.classList.add("hidden");
}

function reportError(exc: unknown): void {
  showError(exc instanceof Error ? exc.message : String(exc));
}

// ---- Terrain-Pinsel ----

function buildPalette(): void {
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
    if (boden === brush.boden) button.classList.add("selected");
    button.addEventListener("click", () => {
      brush.boden = boden;
      for (const el of Array.from(palette.children)) el.classList.remove("selected");
      button.classList.add("selected");
    });
    palette.appendChild(button);
  }
}

function bindResourceInputs(): void {
  const bindings: Array<[string, keyof Pinsel]> = [
    ["brush-kraeuter", "kraeuter"],
    ["brush-spirit-stones", "spiritStones"],
    ["brush-holz", "holz"],
    ["brush-erz", "erz"],
  ];
  for (const [id, key] of bindings) {
    document.getElementById(id)!.addEventListener("input", (e) => {
      brush[key] = clamp255(Number((e.target as HTMLInputElement).value) || 0);
    });
  }
}

function clamp255(v: number): number {
  return Math.min(Math.max(Math.round(v), 0), 255);
}

// ---- NPC-Palette ----

function buildNpcPalette(): void {
  const palette = document.getElementById("npc-palette")!;
  for (let art = 0; art < NPC_ART_NAMES.length; art++) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "npc-swatch";
    button.textContent = NPC_ART_NAMES[art];
    button.style.background = NPC_ART_FARBEN[art];
    button.style.color = kontrast(NPC_ART_FARBEN[art]);
    if (art === npcBrush.art) button.classList.add("selected");
    button.addEventListener("click", () => {
      npcBrush = { art };
      for (const el of Array.from(palette.children)) el.classList.remove("selected");
      button.classList.add("selected");
    });
    palette.appendChild(button);
  }
}

// ---- Werkzeug-Tabs ----

function bindToolTabs(): void {
  const tabs = Array.from(document.querySelectorAll<HTMLButtonElement>(".tool-tab"));
  for (const tab of tabs) {
    tab.addEventListener("click", () => {
      currentTool = tab.dataset.tool as Tool;
      for (const t of tabs) t.classList.toggle("selected", t === tab);
      for (const panelTool of TOOLS) {
        document.getElementById(`${panelTool}-panel`)!.classList.toggle("hidden", panelTool !== currentTool);
      }
      // Die Auswahl bleibt über Tabs hinweg erhalten (im NPC-Tab auswählen, im Info-Tab ansehen).
      draggingNpcId = null;
      draggingPlayerId = null;
      refreshInfoPanel();
      scheduleRender();
    });
  }
}

// ---- Karten-Auswahl/-Erstellung ----

function standardMapId(): number | null {
  return connection!.db.standardMap.Id.find(0)?.mapId ?? null;
}

function refreshMapList(): void {
  const select = document.getElementById("map-select") as HTMLSelectElement;
  select.innerHTML = "";
  const standard = standardMapId();
  const maps = Array.from(connection!.db.worldMeta.iter()).sort((a, b) => a.mapId - b.mapId);
  for (const m of maps) {
    const opt = document.createElement("option");
    opt.value = String(m.mapId);
    opt.textContent = `${m.name} (#${m.mapId})${m.mapId === standard ? " – Standard" : ""}${m.pausiert ? " – pausiert" : ""}`;
    select.appendChild(opt);
  }
  if (currentMapId !== null) select.value = String(currentMapId);
  const loeschen = document.getElementById("delete-map-button") as HTMLButtonElement;
  loeschen.disabled = currentMapId === null || currentMapId === standard;
  loeschen.title = currentMapId === standard ? "Die Standardkarte kann nicht gelöscht werden." : "";
}

function subscribeMapList(): Promise<void> {
  return new Promise((resolve, reject) => {
    connection!
      .subscriptionBuilder()
      .onApplied(() => {
        refreshMapList();
        refreshSimulation();
        resolve();
      })
      .onError((ctx) => reject(ctx.event ?? new Error("Subscription auf world_meta fehlgeschlagen")))
      .subscribe([tables.worldMeta, tables.standardMap, tables.npcProfil, tables.npcEinblick, tables.simUhr]);
  });
}

function subscribeEntities(mapId: number): Promise<void> {
  if (mapSubscription) {
    try {
      mapSubscription.unsubscribe();
    } catch {
      // schon beendet (z. B. nach einem Fehler) - nichts zu tun
    }
    mapSubscription = null;
  }
  return new Promise((resolve, reject) => {
    mapSubscription = connection!
      .subscriptionBuilder()
      .onApplied(() => resolve())
      .onError((ctx) => reject(ctx.event ?? new Error("Subscription auf die Karte fehlgeschlagen")))
      .subscribe([
        tables.npc.where((row) => row.mapId.eq(mapId)),
        tables.player.where((row) => row.mapId.eq(mapId)),
        tables.oekoVerlauf.where((row) => row.mapId.eq(mapId)),
        tables.bau.where((row) => row.mapId.eq(mapId)),
        tables.kultivierung.where((row) => row.mapId.eq(mapId)),
        tables.lehen.where((row) => row.mapId.eq(mapId)),
      ]);
  });
}

async function selectMap(mapId: number): Promise<void> {
  currentMapId = mapId;
  refreshKartenPause();
  selectNpc(null);
  selectPlayer(null);
  draggingNpcId = null;
  draggingPlayerId = null;

  setStatus("Lade Karte...");
  try {
    worldGrid = await loadWorld(connection!, mapId);
    await subscribeEntities(mapId);
  } catch (exc) {
    setStatus(`Fehler: ${exc instanceof Error ? exc.message : String(exc)}`);
    return;
  }

  canvas!.width = worldGrid.breite * scale;
  canvas!.height = worldGrid.hoehe * scale;
  updateCanvasRand();
  centerOn(worldGrid.breite / 2, worldGrid.hoehe / 2);
  setStatus(`Karte geladen (${worldGrid.breite}x${worldGrid.hoehe}).`);
  refreshMapList();
  renderProfiles();
  refreshInfoPanel();
  render();
}

/** Die aktuelle Karte wurde (von diesem oder einem anderen Editor) gelöscht -> Standardkarte zeigen. */
function karteVerschwunden(mapId: number): void {
  refreshMapList();
  if (mapId !== currentMapId) return;
  const ziel = standardMapId() ?? Array.from(connection!.db.worldMeta.iter())[0]?.mapId ?? null;
  if (ziel !== null) selectMap(ziel);
  else {
    currentMapId = null;
    worldGrid = null;
    setStatus("Keine Karte vorhanden.");
    render();
  }
}

function bindMapControls(): void {
  document.getElementById("map-select")!.addEventListener("change", (e) => {
    const mapId = Number((e.target as HTMLSelectElement).value);
    if (!Number.isNaN(mapId)) selectMap(mapId);
  });

  document.getElementById("set-standard-button")!.addEventListener("click", async () => {
    if (currentMapId === null) return;
    try {
      await connection!.reducers.karteAlsStandardSetzen({ mapId: currentMapId });
      setStatus(`Karte #${currentMapId} ist jetzt Standard für neue Registrierungen.`);
      refreshMapList();
      clearError();
    } catch (exc) {
      reportError(exc);
    }
  });

  document.getElementById("delete-map-button")!.addEventListener("click", async () => {
    if (currentMapId === null) return;
    const mapId = currentMapId;
    const meta = connection!.db.worldMeta.MapId.find(mapId);
    const name = meta ? `"${meta.name}" (#${mapId})` : `#${mapId}`;
    const ok = window.confirm(
      `Karte ${name} endgültig löschen?\n\nGelände und alle NPCs dieser Karte werden ` +
        `entfernt. Spieler auf der Karte werden auf die Standardkarte versetzt.`
    );
    if (!ok) return;
    const button = document.getElementById("delete-map-button") as HTMLButtonElement;
    button.disabled = true;
    setStatus(`Lösche Karte ${name}...`);
    try {
      await connection!.reducers.karteLoeschen({ mapId });
      setStatus(`Karte ${name} gelöscht.`);
      clearError();
      karteVerschwunden(mapId);
    } catch (exc) {
      reportError(exc);
      refreshMapList();
    }
  });

  bindKartenVorschau();
}

// ---- Simulation: Pause und Zeitraffer (SimUhr, global für alle Karten) und Pause einer Karte (WorldMeta) ----

const ZEITRAFFER_MAX = 20; // wie ZEITRAFFER_MAX in kern/Welt/SimZeit.cs

function refreshSimulation(): void {
  const uhr = connection?.db.simUhr.Id.find(0);
  const status = document.getElementById("sim-status")!;
  const knopf = document.getElementById("sim-pause-button") as HTMLButtonElement;
  const faktor = document.getElementById("sim-faktor") as HTMLSelectElement;
  if (!uhr) {
    status.textContent = "Spieluhr noch nicht angelegt.";
    knopf.disabled = true;
    faktor.disabled = true;
    return;
  }
  const tick = Number(uhr.tick).toLocaleString("de-DE");
  status.textContent = uhr.pausiert
    ? `Pausiert bei Tick ${tick} – NPCs stehen, Spielzeit ruht (alle Karten).`
    : `Läuft – Tick ${tick}, ${uhr.faktor} Ticks pro Sekunde.`;
  knopf.disabled = false;
  knopf.textContent = uhr.pausiert ? "Alle fortsetzen" : "Alle pausieren";
  knopf.classList.toggle("pausiert", uhr.pausiert);
  faktor.disabled = false;
  // Nicht während der Auswahl überschreiben (Liste ist offen = Fokus).
  if (document.activeElement !== faktor) faktor.value = String(uhr.faktor);
  refreshKartenPause();
}

/** Pause nur der gewählten Karte (KartePausieren): Knopf und Statuszeile. */
function refreshKartenPause(): void {
  const status = document.getElementById("karte-pause-status")!;
  const knopf = document.getElementById("karte-pause-button") as HTMLButtonElement;
  const meta = currentMapId !== null ? connection?.db.worldMeta.MapId.find(currentMapId) : undefined;
  const uhr = connection?.db.simUhr.Id.find(0);
  if (!meta || !uhr) {
    status.textContent = "-";
    knopf.disabled = true;
    return;
  }
  if (meta.pausiert) {
    const minuten = Math.max(0, Math.round(Number(uhr.zeitUs - meta.pausiertSeitUs) / 60_000_000));
    status.textContent = `Diese Karte ist pausiert (seit ${minuten} Spielminuten) – ihre NPCs stehen, nichts wächst nach. Beim Fortsetzen ist für sie keine Zeit vergangen.`;
  } else {
    status.textContent = uhr.pausiert ? "Diese Karte läuft mit, sobald die Simulation fortgesetzt wird." : "Diese Karte läuft.";
  }
  knopf.disabled = false;
  knopf.textContent = meta.pausiert ? "Diese Karte fortsetzen" : "Diese Karte pausieren";
  knopf.classList.toggle("pausiert", meta.pausiert);
}

function bindSimulationControls(): void {
  const faktor = document.getElementById("sim-faktor") as HTMLSelectElement;
  for (let f = 1; f <= ZEITRAFFER_MAX; f++) {
    const opt = document.createElement("option");
    opt.value = String(f);
    opt.textContent = f === 1 ? "1× (Echtzeit)" : `${f}×`;
    faktor.appendChild(opt);
  }
  faktor.addEventListener("change", async () => {
    try {
      await connection!.reducers.zeitrafferSetzen({ faktor: Number(faktor.value) });
      clearError();
    } catch (exc) {
      reportError(exc);
    }
    faktor.blur();
    refreshSimulation();
  });

  const kartenKnopf = document.getElementById("karte-pause-button") as HTMLButtonElement;
  kartenKnopf.addEventListener("click", async () => {
    const meta = currentMapId !== null ? connection!.db.worldMeta.MapId.find(currentMapId) : undefined;
    if (!meta) return;
    kartenKnopf.disabled = true;
    try {
      await connection!.reducers.kartePausieren({ mapId: meta.mapId, pausieren: !meta.pausiert });
      clearError();
    } catch (exc) {
      reportError(exc);
    }
    refreshKartenPause();
  });

  const knopf = document.getElementById("sim-pause-button") as HTMLButtonElement;
  knopf.addEventListener("click", async () => {
    const uhr = connection!.db.simUhr.Id.find(0);
    if (!uhr) return;
    knopf.disabled = true;
    try {
      await connection!.reducers.simulationPausieren({ pausiert: !uhr.pausiert });
      clearError();
    } catch (exc) {
      reportError(exc);
    }
    refreshSimulation();
  });
}

// ---- Neue Karte: Vorschau im Browser, Speichern schickt die Kacheln ----

const KG_REGLER: Array<{ key: Exclude<keyof KartenParameter, "seed">; stellen: number }> = [
  { key: "wasserAnteil", stellen: 2 },
  { key: "skala", stellen: 3 },
  { key: "oktaven", stellen: 0 },
  { key: "persistenz", stellen: 2 },
  { key: "inselFalloff", stellen: 2 },
  { key: "feuchtigkeit", stellen: 2 },
  { key: "fluesse", stellen: 0 },
];

let vorschau: { parameter: KartenParameter; ergebnis: KartenErgebnis; ms: number } | null = null;
let vorschauModus: VorschauModus = "biome";
let vorschauTimer: number | null = null;

function kgInput(key: keyof KartenParameter): HTMLInputElement {
  return document.getElementById(`kg-${key}`) as HTMLInputElement;
}

function formularParameter(): KartenParameter {
  const roh: Partial<Record<keyof KartenParameter, number>> = { seed: Number(kgInput("seed").value) };
  for (const { key } of KG_REGLER) roh[key] = Number(kgInput(key).value);
  return parameterBereinigen(roh);
}

function formularSetzen(p: KartenParameter): void {
  kgInput("seed").value = String(p.seed);
  for (const { key, stellen } of KG_REGLER) kgInput(key).value = String(gerundet(p[key], stellen));
  reglerAnzeigen();
}

function reglerAnzeigen(): void {
  for (const { key, stellen } of KG_REGLER) {
    const out = document.querySelector<HTMLOutputElement>(`output[for="kg-${key}"]`);
    if (out) out.textContent = Number(kgInput(key).value).toFixed(stellen);
  }
}

/** Generiert (falls nötig) die Vorschau zu den aktuellen Reglerwerten. */
function vorschauAktuell(): NonNullable<typeof vorschau> {
  const parameter = formularParameter();
  if (!vorschau || !gleicheParameter(vorschau.parameter, parameter)) {
    const t0 = performance.now();
    const ergebnis = karteGenerieren(parameter, KARTE_BREITE, KARTE_HOEHE);
    vorschau = { parameter, ergebnis, ms: performance.now() - t0 };
  }
  return vorschau;
}

function vorschauZeichnen(): void {
  const v = vorschauAktuell();
  const { breite, hoehe, kacheln } = v.ergebnis;
  const leinwand = document.getElementById("vorschau-canvas") as HTMLCanvasElement;
  leinwand.width = breite;
  leinwand.height = hoehe;
  const bild = new ImageData(breite, hoehe);
  bild.data.set(vorschauPixel(kacheln, breite, hoehe, vorschauModus, biomRgb));
  leinwand.getContext("2d")!.putImageData(bild, 0, 0);

  const anteile = biomAnteile(kacheln);
  const teile = anteile
    .map((a, biom) => ({ a, biom }))
    .filter(({ a }) => a > 0)
    .map(({ a, biom }) => `${BIOM_NAMES[biom] ?? biom} ${(a * 100).toFixed(1)} %`);
  document.getElementById("vorschau-info")!.textContent = `${teile.join(", ")} – generiert in ${v.ms.toFixed(0)} ms`;
}

/** Regler ziehen erzeugt viele input-Events: höchstens eine Generierung pro 120 ms. */
function vorschauPlanen(): void {
  reglerAnzeigen();
  if (vorschauTimer !== null) return;
  vorschauTimer = window.setTimeout(() => {
    vorschauTimer = null;
    vorschauZeichnen();
  }, 120);
}

function bindKartenVorschau(): void {
  formularSetzen(STANDARD_PARAMETER);
  const form = document.getElementById("new-map-form") as HTMLDetailsElement;
  form.addEventListener("toggle", () => {
    if (form.open) vorschauZeichnen();
  });
  kgInput("seed").addEventListener("input", vorschauPlanen);
  for (const { key } of KG_REGLER) kgInput(key).addEventListener("input", vorschauPlanen);
  for (const radio of Array.from(document.querySelectorAll<HTMLInputElement>('input[name="vorschau-modus"]'))) {
    radio.addEventListener("change", () => {
      if (!radio.checked) return;
      vorschauModus = radio.value as VorschauModus;
      vorschauZeichnen();
    });
  }
  document.getElementById("kg-wuerfeln")!.addEventListener("click", () => {
    kgInput("seed").value = String(Math.floor(Math.random() * 2_000_000_000));
    vorschauZeichnen();
  });
  document.getElementById("kg-standard")!.addEventListener("click", () => {
    formularSetzen({ ...STANDARD_PARAMETER, seed: formularParameter().seed });
    vorschauZeichnen();
  });
  document.getElementById("kg-von-karte")!.addEventListener("click", () => {
    const meta = currentMapId === null ? undefined : connection!.db.worldMeta.MapId.find(currentMapId);
    if (!meta) return;
    if (meta.generatorVersion < 2) {
      showError(`Karte #${meta.mapId} stammt vom alten Generator - ihre Werte ergeben hier eine andere Karte.`);
    } else clearError();
    formularSetzen(
      parameterBereinigen({
        seed: meta.seed,
        wasserAnteil: meta.wasserAnteil,
        skala: meta.skala,
        oktaven: meta.oktaven,
        persistenz: meta.persistenz,
        inselFalloff: meta.inselFalloff,
        feuchtigkeit: meta.feuchtigkeit,
        fluesse: meta.fluesse,
      })
    );
    vorschauZeichnen();
  });

  document.getElementById("create-map-button")!.addEventListener("click", async () => {
    const name = (document.getElementById("new-map-name") as HTMLInputElement).value.trim();
    if (!name) {
      showError("Name der neuen Karte darf nicht leer sein.");
      return;
    }
    const { parameter, ergebnis } = vorschauAktuell();
    vorschauZeichnen();

    const button = document.getElementById("create-map-button") as HTMLButtonElement;
    button.disabled = true;
    setStatus(`Speichere Karte "${name}"... (kann einige Sekunden dauern)`);
    try {
      await connection!.reducers.karteSpeichern({
        name,
        parameter: {
          seed: parameter.seed,
          wasserAnteil: parameter.wasserAnteil,
          skala: parameter.skala,
          oktaven: parameter.oktaven,
          persistenz: parameter.persistenz,
          inselFalloff: parameter.inselFalloff,
          feuchtigkeit: parameter.feuchtigkeit,
          fluesse: parameter.fluesse,
        },
        kacheln: ergebnis.kacheln,
      });
      // Der Reducer-Call löst erst nach dem Anlegen auf - die neue world_meta-Zeile ist dann
      // schon im Cache. Bei gleichem Namen die neueste.
      const created = Array.from(connection!.db.worldMeta.iter())
        .filter((m) => m.name === name)
        .sort((a, b) => b.mapId - a.mapId)[0];
      if (created) await selectMap(created.mapId);
      clearError();
    } catch (exc) {
      reportError(exc);
      setStatus("Speichern fehlgeschlagen.");
    } finally {
      button.disabled = false;
    }
  });
}

// ---- Kamera (Zoom, Verschieben, Folgen) ----

function clampScale(s: number): number {
  return Math.min(Math.max(s, 1), 16);
}

// Mausrad -> Zoomstufen: eine Raste (Zeilenmodus oder >= 50 px) ist eine Stufe; die vielen kleinen Ereignisse
// eines Trackpads werden aufsummiert (100 px = eine Stufe), sonst sprang der Zoom bei jedem Wisch mehrere Stufen.
let radRest = 0;

function zoomStufen(deltaY: number, deltaMode: number): number {
  if (deltaMode !== 0 || Math.abs(deltaY) >= 50) {
    radRest = 0;
    return deltaY < 0 ? 1 : -1;
  }
  radRest += deltaY;
  if (Math.abs(radRest) < 100) return 0;
  const stufe = radRest < 0 ? 1 : -1;
  radRest = 0;
  return stufe;
}

/** Zoomt so, dass der Kartenpunkt unter `anker` (Bildschirmkoordinaten) stehen bleibt. */
function setScale(newScale: number, anker?: { clientX: number; clientY: number }): void {
  const neu = clampScale(newScale);
  if (neu === scale || !worldGrid || !canvas || !canvasWrap) {
    scale = neu;
    return;
  }
  const rect = canvasWrap.getBoundingClientRect();
  const ax = anker ? anker.clientX - rect.left : canvasWrap.clientWidth / 2;
  const ay = anker ? anker.clientY - rect.top : canvasWrap.clientHeight / 2;
  const weltX = (canvasWrap.scrollLeft + ax - canvas.offsetLeft) / scale;
  const weltY = (canvasWrap.scrollTop + ay - canvas.offsetTop) / scale;

  scale = neu;
  canvas.width = worldGrid.breite * scale;
  canvas.height = worldGrid.hoehe * scale;
  canvasWrap.scrollLeft = weltX * scale - ax + canvas.offsetLeft;
  canvasWrap.scrollTop = weltY * scale - ay + canvas.offsetTop;
  scheduleRender(); // höchstens einmal pro Frame zeichnen, auch wenn viele Rad-Ereignisse kommen
}

function centerOn(x: number, y: number): void {
  if (!canvasWrap || !canvas) return;
  canvasWrap.scrollLeft = (x + 0.5) * scale + canvas.offsetLeft - canvasWrap.clientWidth / 2;
  canvasWrap.scrollTop = (y + 0.5) * scale + canvas.offsetTop - canvasWrap.clientHeight / 2;
}

/**
 * Freier Rand um die Karte: je eine halbe Fensterbreite/-höhe, damit sich jeder Kartenpunkt -
 * auch Ecken und Ränder - in die Mitte schieben lässt, statt am Fensterrand zu kleben.
 * Hält den sichtbaren Ausschnitt fest, wenn sich der Rand (Fenstergröße) ändert.
 */
function updateCanvasRand(): void {
  if (!canvas || !canvasWrap) return;
  const randX = Math.round(canvasWrap.clientWidth / 2);
  const randY = Math.round(canvasWrap.clientHeight / 2);
  const dx = randX - canvas.offsetLeft;
  const dy = randY - canvas.offsetTop;
  if (dx === 0 && dy === 0) return;
  canvas.style.margin = `${randY}px ${randX}px`;
  canvasWrap.scrollLeft += dx;
  canvasWrap.scrollTop += dy;
}

// ---- Seitenleiste einklappen ----

const PANEL_ZU_KEY = "editor.panelZu";

/** Klappt die Seitenleiste ein/aus; der Kartenpunkt in der Mitte des Ausschnitts bleibt in der Mitte. */
function setPanelZu(zu: boolean): void {
  let mitte: { x: number; y: number } | null = null;
  if (canvas && canvasWrap && worldGrid) {
    mitte = {
      x: (canvasWrap.scrollLeft + canvasWrap.clientWidth / 2 - canvas.offsetLeft) / scale - 0.5,
      y: (canvasWrap.scrollTop + canvasWrap.clientHeight / 2 - canvas.offsetTop) / scale - 0.5,
    };
  }
  document.getElementById("editor-screen")!.classList.toggle("panel-zu", zu);
  const knopf = document.getElementById("panel-toggle")!;
  knopf.textContent = zu ? "‹" : "›";
  knopf.title = zu ? "Seitenleiste ausklappen (Taste S)" : "Seitenleiste einklappen (Taste S)";
  knopf.setAttribute("aria-expanded", String(!zu));
  try {
    localStorage.setItem(PANEL_ZU_KEY, zu ? "1" : "0");
  } catch {
    // Speicher gesperrt (privater Modus) - dann eben nur für diese Sitzung
  }
  updateCanvasRand();
  if (mitte) centerOn(mitte.x, mitte.y);
}

function bindPanelToggle(): void {
  let zu = false;
  try {
    zu = localStorage.getItem(PANEL_ZU_KEY) === "1";
  } catch {
    // s. o.
  }
  setPanelZu(zu);
  const screen = document.getElementById("editor-screen")!;
  document.getElementById("panel-toggle")!.addEventListener("click", () =>
    setPanelZu(!screen.classList.contains("panel-zu"))
  );
  // Taste S klappt um - nicht beim Tippen in Eingabefeldern.
  window.addEventListener("keydown", (e) => {
    if (e.key.toLowerCase() !== "s" || e.repeat || e.ctrlKey || e.metaKey || e.altKey) return;
    const ziel = e.target as HTMLElement | null;
    if (ziel && (ziel.isContentEditable || ["INPUT", "TEXTAREA", "SELECT"].includes(ziel.tagName))) return;
    e.preventDefault();
    setPanelZu(!screen.classList.contains("panel-zu"));
  });
}

function setFollow(on: boolean): void {
  followSelection = on && (selectedNpcId !== null || selectedPlayerId !== null);
  const checkbox = document.getElementById("follow-checkbox") as HTMLInputElement;
  checkbox.checked = followSelection;
  checkbox.disabled = selectedNpcId === null && selectedPlayerId === null;
  if (followSelection) scheduleRender();
}

function bindZoomControls(): void {
  document.getElementById("zoom-in-button")!.addEventListener("click", () => setScale(scale + 1));
  document.getElementById("zoom-out-button")!.addEventListener("click", () => setScale(scale - 1));
  document.getElementById("follow-checkbox")!.addEventListener("change", (e) => {
    setFollow((e.target as HTMLInputElement).checked);
  });
  const linienSelect = document.getElementById("bau-linien") as HTMLSelectElement;
  linienSelect.value = bauLinien;
  linienSelect.addEventListener("change", () => {
    bauLinien = linienSelect.value as BauLinien;
    localStorage.setItem("editor.bauLinien", bauLinien);
    scheduleRender();
  });
}

// ---- Rendering ----

/** Fasst viele Zeilen-Callbacks (hunderte NPC-Updates pro Tick) zu einem Frame zusammen. */
function scheduleRender(): void {
  if (renderPending) return;
  renderPending = true;
  requestAnimationFrame(() => {
    renderPending = false;
    render();
  });
}

function render(): void {
  if (!worldGrid || !ctx || !canvas || currentMapId === null) return;

  if (followSelection) {
    const pos = selectionPosition();
    if (pos) centerOn(pos.x, pos.y);
  }

  ctx.imageSmoothingEnabled = false;
  ctx.drawImage(worldGrid.minimapCanvas, 0, 0, worldGrid.breite, worldGrid.hoehe, 0, 0, canvas.width, canvas.height);
  drawBauLinien();
  drawSelectionOverlay();
  drawNpcs();
  drawPlayers();
  updateHover();
}

/** Baue der aktuellen Karte nach GruppeId (Tabelle Bau, eine Zeile pro Gruppe mit Bau). */
function baueDerKarte(): Map<bigint, BauRow> {
  const baue = new Map<bigint, BauRow>();
  for (const b of connection!.db.bau.iter()) if (b.mapId === currentMapId) baue.set(b.gruppeId, b);
  return baue;
}

/** Je Tier eine dünne Linie zum Bau seiner Gruppe (Npc.GruppeId), Baue mit Rahmen in Artfarbe. */
function drawBauLinien(): void {
  if (bauLinien === "aus") return;
  const baue = baueDerKarte();
  if (baue.size === 0) return;
  const zeigt = (art: number) =>
    bauLinien === "alle" || (bauLinien === "woelfe" && art === 1) || (bauLinien === "menschen" && art === 2);
  const c = ctx!;
  const mitte = (v: number) => v * scale + scale / 2;
  // Ein Pfad pro Art: tausende einzelne stroke()-Aufrufe wären zu langsam.
  for (let art = 0; art < NPC_ART_NAMES.length; art++) {
    if (!zeigt(art)) continue;
    c.beginPath();
    for (const npc of connection!.db.npc.iter()) {
      if (npc.mapId !== currentMapId || npc.art !== art) continue;
      const bau = baue.get(npc.gruppeId);
      if (!bau) continue;
      c.moveTo(mitte(npc.posX), mitte(npc.posY));
      c.lineTo(mitte(bau.x) + ((BAU_BREITE[bau.art] ?? 1) - 1) * scale * 0.5, mitte(bau.y));
    }
    c.strokeStyle = npcFarbe(art);
    c.globalAlpha = art === 0 ? 0.35 : 0.7;
    c.lineWidth = 1;
    c.stroke();
    c.globalAlpha = 1;
  }
  const r = Math.max(scale, 4);
  for (const bau of baue.values()) {
    if (!zeigt(bau.art)) continue;
    c.strokeStyle = npcFarbe(bau.art);
    c.lineWidth = 2;
    const breite = ((BAU_BREITE[bau.art] ?? 1) - 1) * scale; // Langhaus: Rahmen über beide Kacheln
    c.strokeRect(mitte(bau.x) - r / 2 - 1, mitte(bau.y) - r / 2 - 1, r + 2 + breite, r + 2);
  }
}

/** Wer wohnt im Bau auf (x, y)? Für die Hover-Zeile. */
function bauBewohner(x: number, y: number): string {
  for (const bau of connection!.db.bau.iter()) {
    if (bau.mapId !== currentMapId || bau.y !== y || x < bau.x || x >= bau.x + (BAU_BREITE[bau.art] ?? 1)) continue;
    let anzahl = 0;
    for (const npc of connection!.db.npc.iter()) if (npc.mapId === currentMapId && npc.gruppeId === bau.gruppeId) anzahl++;
    if (bau.art === 2) return `Langhaus der Familie #${bau.gruppeId}, ${anzahl} ${anzahl === 1 ? "Mensch" : "Menschen"}`;
    return `Bau der Gruppe #${bau.gruppeId}, ${anzahl} ${anzahl === 1 ? "Tier" : "Tiere"}`;
  }
  return "ohne Gruppe (im Editor gemalt)";
}

/** Text zum Bau einer Gruppe für Auswahl und Tooltip. */
function bauBeschreibung(gruppeId: bigint): string {
  if (gruppeId === 0n) return "keiner (Einzelgänger pflanzen sich nicht fort)";
  const bau = connection!.db.bau.GruppeId.find(gruppeId);
  if (!bau) return "noch keiner - die Gruppe sucht einen Bauplatz";
  return `${BODEN_NAMES[BAU_BODEN[bau.art] ?? BODEN.HASENBAU]} bei (${bau.x}, ${bau.y})`;
}

function drawNpcs(): void {
  const radius = Math.max(scale / 2 - 1, 2);
  for (const npc of connection!.db.npc.iter()) {
    if (npc.mapId !== currentMapId) continue;
    const px = npc.posX * scale + scale / 2;
    const py = npc.posY * scale + scale / 2;
    const selected = npc.npcId === selectedNpcId;
    const farbe = npcFarbe(npc.art);
    formPfad(NPC_FORM, px, py, selected ? radius + 1 : radius);
    ctx!.fillStyle = farbe;
    ctx!.fill();
    ctx!.lineWidth = selected ? 2 : 1;
    ctx!.strokeStyle = selected ? "#fff" : npc.npcId === hoverNpcId ? "#ffe680" : kontrast(farbe) === "#000000" ? "#000" : "#bbb";
    ctx!.stroke();
    if (npc.art === NPC_ART_MENSCH) {
      const k = connection!.db.kultivierung.NpcId.find(npc.npcId);
      if (k && kannSammeln(k)) {
        // Gold = erwacht (Stufe 1+), hellblau = Qi-begabt geboren, noch nicht aufgestiegen.
        formPfad(NPC_FORM, px, py, (selected ? radius + 1 : radius) + 2);
        ctx!.lineWidth = 2;
        ctx!.strokeStyle = k.stufe >= 1 ? RING_ERWACHT : RING_QI_BEGABT;
        ctx!.stroke();
      }
    }
  }
}

const RING_ERWACHT = "#ffd23c";
const RING_QI_BEGABT = "#7fd8ff";

/** Kultivierung eines Menschen (Tabelle kultivierung) für die Auswahl-Info, mit Editor-Knöpfen. */
function kultivierungHtml(npc: NpcRow): string {
  const k = connection!.db.kultivierung.NpcId.find(npc.npcId);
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

/** "N Herrschaften (größte M Familien)" für die Bestandszeile der aktuellen Karte. */
function herrschaftenText(): string {
  const groesse = new Map<bigint, number>();
  for (const l of connection!.db.lehen.iter()) if (l.mapId === currentMapId) groesse.set(l.herrscherId, (groesse.get(l.herrscherId) ?? 0) + 1);
  if (groesse.size === 0) return "keine Herrschaft";
  return `${groesse.size} Herrschaften (größte ${Math.max(...groesse.values())} Familien)`;
}

/** Herrschaft eines Menschen (Tabelle lehen, kern/Simulation/Herrschaft.cs): frei, Herrscher oder beherrscht. */
function herrschaftHtml(npc: NpcRow): string {
  const lehen = npc.gruppeId !== 0n ? connection!.db.lehen.GruppeId.find(npc.gruppeId) : undefined;
  if (!lehen) return zeile("Herrschaft", npc.gruppeId === 0n ? "keine (ohne Familie)" : "frei");
  let familien = 0;
  for (const l of connection!.db.lehen.iter()) if (l.mapId === currentMapId && l.herrscherId === lehen.herrscherId) familien++;
  const umfang = `${familien} ${familien === 1 ? "Familie" : "Familien"}`;
  if (lehen.herrscherId === npc.npcId) return zeile("Herrschaft", `<b>regiert</b> ${umfang}`);
  const k = connection!.db.kultivierung.NpcId.find(lehen.herrscherId);
  const titel = k ? `${CHARAKTERZUG_NAMEN[k.charakterzug] || "ohne Zug"}, Stufe ${k.stufe}` : "?";
  return zeile("Herrschaft", `Herrscher #${lehen.herrscherId} (${escapeHtml(titel)}), ${umfang}`);
}

/** Klicks auf die Knöpfe in der Auswahl-Info (per Delegation: die Info wird sekündlich neu geschrieben). */
function bindKultivierungKnoepfe(): void {
  document.getElementById("auswahl-info")!.addEventListener("click", (e) => {
    const knopf = (e.target as HTMLElement).closest<HTMLButtonElement>("button[data-qi-aktion]");
    if (!knopf || selectedNpcId === null) return;
    const k = connection!.db.kultivierung.NpcId.find(selectedNpcId);
    if (!k) return;
    if (knopf.dataset.qiAktion === "zug") {
      const zug = Number((document.getElementById("zug-select") as HTMLSelectElement).value);
      let stufe = Number((document.getElementById("zug-stufe") as HTMLInputElement).value) || 0;
      if (zug !== 0 && stufe === 0) stufe = 1; // ein Zug gibt es erst ab Stufe 1
      if (zug === 0) stufe = 0;
      connection!.reducers
        .menschZugSetzen({ npcId: selectedNpcId, charakterzug: zug, stufe })
        .then(clearError)
        .catch(reportError);
      return;
    }
    const begabt = knopf.dataset.qiAktion === "begabt" ? !k.qiBegabt : k.qiBegabt;
    const qi = knopf.dataset.qiAktion === "fuellen" ? k.qiMaximum : k.qi;
    connection!.reducers.menschQiSetzen({ npcId: selectedNpcId, qiBegabt: begabt, qi }).catch(reportError);
  });
}

/** Kleines Legendensymbol in Artfarbe (CSS-Klassen in editor.css). */
function punktHtml(art: number): string {
  return `<span class="punkt ${NPC_FORM}" style="background:${npcFarbe(art)}"></span>`;
}

/** Legt den Pfad einer Figur um (px, py) mit "Radius" r an (Kreis, Dreieck). */
function formPfad(form: Form, px: number, py: number, r: number): void {
  const c = ctx!;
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
  const radius = Math.max(scale / 2 - 1, 2);
  for (const player of connection!.db.player.iter()) {
    if (player.mapId !== currentMapId) continue;
    const px = player.posX * scale + scale / 2;
    const py = player.posY * scale + scale / 2;
    const selected = player.playerId === selectedPlayerId;
    formPfad(SPIELER_FORM, px, py, (selected ? radius + 1 : radius) + 1);
    ctx!.fillStyle = SPIELER_FARBE;
    ctx!.fill();
    ctx!.lineWidth = selected ? 2 : 1;
    ctx!.strokeStyle = selected ? "#fff" : player.playerId === hoverPlayerId ? "#ffe680" : "#000";
    ctx!.stroke();
  }
}

/** Wahrnehmungsradius, Laufziel und Streifzugziel des ausgewählten NPCs. */
function drawSelectionOverlay(): void {
  if (selectedNpcId === null) return;
  const npc = connection!.db.npc.NpcId.find(selectedNpcId);
  if (!npc || npc.mapId !== currentMapId) return;
  const cx = npc.posX * scale + scale / 2;
  const cy = npc.posY * scale + scale / 2;

  const profil = connection!.db.npcProfil.Art.find(npc.art);
  if (profil) {
    const r = profil.wahrnehmungsradius;
    ctx!.fillStyle = "rgba(255,255,255,0.08)";
    ctx!.fillRect((npc.posX - r) * scale, (npc.posY - r) * scale, (2 * r + 1) * scale, (2 * r + 1) * scale);
    ctx!.strokeStyle = "rgba(255,255,255,0.5)";
    ctx!.lineWidth = 1;
    ctx!.strokeRect((npc.posX - r) * scale + 0.5, (npc.posY - r) * scale + 0.5, (2 * r + 1) * scale - 1, (2 * r + 1) * scale - 1);
  }

  const eigenerBau = npc.gruppeId !== 0n ? connection!.db.bau.GruppeId.find(npc.gruppeId) : undefined;
  if (eigenerBau) {
    ctx!.beginPath();
    ctx!.moveTo(cx, cy);
    ctx!.lineTo(eigenerBau.x * scale + scale / 2, eigenerBau.y * scale + scale / 2);
    ctx!.strokeStyle = "#fff";
    ctx!.lineWidth = 2;
    ctx!.setLineDash([2, 3]);
    ctx!.stroke();
    ctx!.setLineDash([]);
    ctx!.strokeRect(eigenerBau.x * scale - 1, eigenerBau.y * scale - 1, scale + 2, scale + 2);
  }

  const einblick = ownEinblick();
  if (!einblick || einblick.npcId !== npc.npcId) return;
  const linie = (x: number, y: number, farbe: string) => {
    ctx!.beginPath();
    ctx!.moveTo(cx, cy);
    ctx!.lineTo(x * scale + scale / 2, y * scale + scale / 2);
    ctx!.strokeStyle = farbe;
    ctx!.lineWidth = 2;
    ctx!.stroke();
    ctx!.strokeRect(x * scale, y * scale, scale, scale);
  };
  if (einblick.streifzielX !== 0 || einblick.streifzielY !== 0) {
    ctx!.setLineDash([4, 3]);
    linie(einblick.streifzielX, einblick.streifzielY, "#80c0ff");
    ctx!.setLineDash([]);
  }
  if (einblick.hatZiel) {
    const flucht = einblick.aktion === 4 || einblick.aktion === 5;
    linie(einblick.zielX, einblick.zielY, flucht ? "#ff8080" : "#ffe680");
  }
}

// ---- Auswahl ----

function ownEinblick(): EinblickRow | undefined {
  if (!connection?.identity) return undefined;
  return connection.db.npcEinblick.Beobachter.find(connection.identity) ?? undefined;
}

function selectionPosition(): { x: number; y: number } | null {
  if (selectedNpcId !== null) {
    const npc = connection!.db.npc.NpcId.find(selectedNpcId);
    return npc ? { x: npc.posX, y: npc.posY } : null;
  }
  if (selectedPlayerId !== null) {
    const p = connection!.db.player.PlayerId.find(selectedPlayerId);
    return p ? { x: Math.floor(p.posX), y: Math.floor(p.posY) } : null;
  }
  return null;
}

/** Wählt einen NPC aus (null = Auswahl aufheben) und meldet ihn beim Server zur Beobachtung an. */
function selectNpc(npcId: bigint | null): void {
  if (npcId !== null) selectedPlayerId = null;
  if (npcId !== selectedNpcId) {
    selectedNpcId = npcId;
    if (connection && ownSessionAuthorized()) {
      connection.reducers.npcBeobachten({ npcId: npcId ?? 0n }).catch(reportError);
    }
  }
  if (npcId === null && selectedPlayerId === null) setFollow(false);
  else setFollow(followSelection);
  updateNpcPanel();
  updatePlayerPanel();
  refreshAuswahl();
  scheduleRender();
}

function selectPlayer(playerId: bigint | null): void {
  if (playerId !== null && selectedNpcId !== null) selectNpc(null);
  selectedPlayerId = playerId;
  if (playerId === null && selectedNpcId === null) setFollow(false);
  else setFollow(followSelection);
  updatePlayerPanel();
  refreshAuswahl();
  scheduleRender();
}

function updateNpcPanel(): void {
  const info = document.getElementById("npc-selected-info")!;
  const deleteButton = document.getElementById("npc-delete-button") as HTMLButtonElement;
  const npc = selectedNpcId !== null ? connection?.db.npc.NpcId.find(selectedNpcId) : undefined;
  if (!npc) {
    info.textContent = "Kein NPC ausgewählt.";
    deleteButton.disabled = true;
    return;
  }
  info.textContent = `${NPC_ART_NAMES[npc.art]} (#${npc.npcId}) - HP ${npc.hp}/${npc.hpMaximum} bei (${npc.posX}, ${npc.posY})`;
  deleteButton.disabled = false;
}

function updatePlayerPanel(): void {
  const info = document.getElementById("player-selected-info")!;
  const deleteButton = document.getElementById("player-delete-button") as HTMLButtonElement;
  const player = selectedPlayerId !== null ? connection?.db.player.PlayerId.find(selectedPlayerId) : undefined;
  if (!player) {
    info.textContent = "Kein Spieler ausgewählt.";
    deleteButton.disabled = true;
    return;
  }
  info.textContent = `${player.name} (#${player.playerId}) - Stufe ${player.stufe} bei (${Math.floor(player.posX)}, ${Math.floor(player.posY)})`;
  deleteButton.disabled = false;
}

function bindSelectionButtons(): void {
  document.getElementById("npc-delete-button")!.addEventListener("click", () => {
    if (selectedNpcId === null) return;
    connection!.reducers
      .npcLoeschen({ npcId: selectedNpcId })
      .then(clearError)
      .catch(reportError);
    draggingNpcId = null;
    selectNpc(null);
  });
  document.getElementById("player-delete-button")!.addEventListener("click", () => {
    if (selectedPlayerId === null) return;
    connection!.reducers
      .spielerLoeschen({ playerId: selectedPlayerId })
      .then(clearError)
      .catch(reportError);
    draggingPlayerId = null;
    selectPlayer(null);
  });
}

// ---- Kachel-/Entitäts-Lookup ----

function eventToWorld(e: { clientX: number; clientY: number }): { wx: number; wy: number } {
  const rect = canvas!.getBoundingClientRect();
  return { wx: (e.clientX - rect.left) / scale, wy: (e.clientY - rect.top) / scale };
}

function tileFromEvent(e: { clientX: number; clientY: number }): { x: number; y: number } | null {
  const { wx, wy } = eventToWorld(e);
  const x = Math.floor(wx);
  const y = Math.floor(wy);
  if (x < 0 || y < 0 || x >= worldGrid!.breite || y >= worldGrid!.hoehe) return null;
  return { x, y };
}

// Fangradius: mindestens die eigene Kachel, bei kleinem Zoom einige Pixel mehr, damit man
// die 4-px-Punkte überhaupt trifft.
function pickRadius(): number {
  return Math.max(0.75, 7 / scale);
}

function pickNpc(e: { clientX: number; clientY: number }): NpcRow | undefined {
  if (currentMapId === null) return undefined;
  const { wx, wy } = eventToWorld(e);
  const npcs = Array.from(connection!.db.npc.iter()).filter((n) => n.mapId === currentMapId);
  const i = naechsterPunkt(npcs.map((n) => ({ x: n.posX + 0.5, y: n.posY + 0.5 })), wx, wy, pickRadius());
  return i >= 0 ? npcs[i] : undefined;
}

function pickPlayer(e: { clientX: number; clientY: number }): PlayerRow | undefined {
  if (currentMapId === null) return undefined;
  const { wx, wy } = eventToWorld(e);
  const players = Array.from(connection!.db.player.iter()).filter((p) => p.mapId === currentMapId);
  const i = naechsterPunkt(
    players.map((p) => ({ x: Math.floor(p.posX) + 0.5, y: Math.floor(p.posY) + 0.5 })),
    wx,
    wy,
    pickRadius()
  );
  return i >= 0 ? players[i] : undefined;
}

function findNpcAt(x: number, y: number): NpcRow | undefined {
  if (currentMapId === null) return undefined;
  for (const row of connection!.db.npc.iter()) {
    if (row.mapId === currentMapId && row.posX === x && row.posY === y) return row;
  }
  return undefined;
}

// ---- Pointer-Handling (pro Werkzeug) ----

async function paintTerrain(tile: { x: number; y: number }): Promise<void> {
  if (currentMapId === null) return;
  try {
    await connection!.reducers.editTile({
      mapId: currentMapId,
      x: tile.x,
      y: tile.y,
      boden: brush.boden,
      kraeuterMenge: brush.kraeuter,
      spiritStones: brush.spiritStones,
      holz: brush.holz,
      erz: brush.erz,
    });
    const biom = worldGrid!.getBiom(tile.x, tile.y) ?? BIOM.EBENE; // bleibt beim Malen unverändert
    worldGrid!.setTile(tile.x, tile.y, { biom, ...brush });
    scheduleRender();
    clearError();
  } catch (exc) {
    reportError(exc);
  }
}

function handleInfoPointer(e: MouseEvent): void {
  const npc = pickNpc(e);
  const player = pickPlayer(e);
  // Wie beim Hover: liegt ein Spieler im Fangradius, gewinnt er.
  if (player) {
    selectPlayer(player.playerId);
  } else if (npc) {
    selectNpc(npc.npcId);
  } else {
    selectNpc(null);
    selectPlayer(null);
  }
}

function handleNpcPointer(tile: { x: number; y: number }, e: MouseEvent, firstPress: boolean): void {
  if (currentMapId === null) return;
  if (draggingNpcId !== null) {
    if (findNpcAt(tile.x, tile.y)?.npcId === draggingNpcId) return;
    connection!.reducers
      .npcVerschieben({ npcId: draggingNpcId, x: tile.x, y: tile.y })
      .then(clearError)
      .catch(reportError);
    return;
  }
  if (!firstPress) return; // Ziehen ohne gegriffenen NPC platziert keine NPC-Spur

  const existing = pickNpc(e);
  if (existing) {
    selectNpc(existing.npcId);
    draggingNpcId = existing.npcId;
    return;
  }

  const anzahl = npcAnzahl();
  const erstellt =
    anzahl > 1
      ? connection!.reducers.npcGruppeErstellen({ mapId: currentMapId, art: npcBrush.art, x: tile.x, y: tile.y, anzahl })
      : connection!.reducers.npcErstellen({
          mapId: currentMapId,
          art: npcBrush.art,
          x: tile.x,
          y: tile.y,
        });
  erstellt.then(clearError).catch(reportError);
}

/** Wert aus dem Anzahl-Feld im NPC-Tab, begrenzt auf 1..12 (wie NpcGruppeErstellen). */
function npcAnzahl(): number {
  const wert = Number((document.getElementById("npc-anzahl-input") as HTMLInputElement | null)?.value ?? 1);
  return Number.isFinite(wert) ? Math.min(12, Math.max(1, Math.round(wert))) : 1;
}

function handlePlayerPointer(tile: { x: number; y: number }, e: MouseEvent, firstPress: boolean): void {
  if (draggingPlayerId !== null) {
    connection!.reducers
      .spielerVerschieben({ playerId: draggingPlayerId, x: tile.x, y: tile.y })
      .then(clearError)
      .catch(reportError);
    return;
  }
  if (!firstPress) return;

  const existing = pickPlayer(e);
  if (existing) {
    selectPlayer(existing.playerId);
    draggingPlayerId = existing.playerId;
  }
  // Klick auf leere Kachel im Spieler-Werkzeug tut nichts - Spieler entstehen nur über Register.
}

function handlePointerAt(e: MouseEvent, firstPress: boolean): void {
  const tile = tileFromEvent(e);
  if (!tile) return;
  if (lastPaintedTile && lastPaintedTile.x === tile.x && lastPaintedTile.y === tile.y) return;
  lastPaintedTile = tile;

  if (currentTool === "info") {
    if (firstPress) handleInfoPointer(e);
  } else if (currentTool === "terrain") paintTerrain(tile);
  else if (currentTool === "npc") handleNpcPointer(tile, e, firstPress);
  else handlePlayerPointer(tile, e, firstPress);
}

// ---- Hover ----

function updateHover(): void {
  const tip = document.getElementById("hover-tip")!;
  const line = document.getElementById("editor-hover")!;
  if (!lastMouse || !worldGrid || panning) {
    tip.classList.add("hidden");
    setHover(null, null);
    return;
  }
  const tile = tileFromEvent(lastMouse);
  if (!tile) {
    tip.classList.add("hidden");
    setHover(null, null);
    return;
  }

  let text = `Kachel: (${tile.x}, ${tile.y})`;
  const t = worldGrid.getTile(tile.x, tile.y);
  if (t) {
    text += ` - ${BODEN_NAMES[t.boden] ?? `Boden ${t.boden}`} (Biom ${BIOM_NAMES[t.biom] ?? t.biom}) | Kräuter ${t.kraeuter}, Spirit Stones ${t.spiritStones}, Holz ${t.holz}, Erz ${t.erz}`;
    if (istBauBoden(t.boden)) text += ` | ${bauBewohner(tile.x, tile.y)}`;
  }
  line.textContent = text;

  const npc = pickNpc(lastMouse);
  const player = pickPlayer(lastMouse);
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
  let left = lastMouse.clientX + 16;
  let top = lastMouse.clientY + 16;
  if (left + breite > window.innerWidth - 4) left = lastMouse.clientX - breite - 12;
  if (top + hoehe > window.innerHeight - 4) top = lastMouse.clientY - hoehe - 12;
  tip.style.left = `${Math.max(4, left)}px`;
  tip.style.top = `${Math.max(4, top)}px`;
}

function setHover(npcId: bigint | null, playerId: bigint | null): void {
  if (npcId === hoverNpcId && playerId === hoverPlayerId) return;
  hoverNpcId = npcId;
  hoverPlayerId = playerId;
  scheduleRender();
}

function npcTipHtml(npc: NpcRow): string {
  let html = `<b>${NPC_ART_NAMES[npc.art] ?? `Art ${npc.art}`}</b> #${npc.npcId}<br>HP ${npc.hp}/${npc.hpMaximum} · (${npc.posX}, ${npc.posY})`;
  const einblick = ownEinblick();
  if (einblick && einblick.npcId === npc.npcId) html += `<br>${name(AKTION_NAMEN, einblick.aktion)}`;
  return html;
}

function playerTipHtml(p: PlayerRow): string {
  return (
    `<b>${escapeHtml(p.name)}</b> (Spieler #${p.playerId})<br>` +
    `Stufe ${p.stufe} · HP ${p.hp}/${p.hpMaximum} · Qi ${p.qi}/${p.qiMaximum}<br>` +
    `${p.online ? "online" : "offline"} · ${p.tode} Tode`
  );
}

// ---- Canvas-Events ----

function bindCanvasEvents(): void {
  canvas!.addEventListener("contextmenu", (e) => e.preventDefault());

  canvas!.addEventListener("mousedown", (e) => {
    if (e.button === 2) {
      // Rechte Maustaste gedrückt halten: Kamera greifen und ziehen.
      e.preventDefault();
      panning = {
        startX: e.clientX,
        startY: e.clientY,
        scrollLeft: canvasWrap!.scrollLeft,
        scrollTop: canvasWrap!.scrollTop,
      };
      setFollow(false);
      canvasWrap!.classList.add("panning");
      updateHover();
      return;
    }
    if (e.button !== 0) return;
    painting = true;
    lastPaintedTile = null;
    handlePointerAt(e, true);
  });

  window.addEventListener("mouseup", (e) => {
    if (e.button === 2) {
      if (panning) {
        panning = null;
        canvasWrap!.classList.remove("panning");
        updateHover();
      }
      return;
    }
    painting = false;
    lastPaintedTile = null;
    draggingNpcId = null;
    draggingPlayerId = null;
  });

  window.addEventListener("mousemove", (e) => {
    if (!panning) return;
    canvasWrap!.scrollLeft = panning.scrollLeft - (e.clientX - panning.startX);
    canvasWrap!.scrollTop = panning.scrollTop - (e.clientY - panning.startY);
  });

  canvas!.addEventListener("mousemove", (e) => {
    lastMouse = { clientX: e.clientX, clientY: e.clientY };
    if (panning) return;
    updateHover();
    if (painting) handlePointerAt(e, false);
  });

  canvas!.addEventListener("mouseleave", () => {
    lastMouse = null;
    updateHover();
  });

  // Auf dem ganzen Kartenbereich (auch dem freien Rand um die Karte, updateCanvasRand) - nur auf dem Canvas
  // scrollte das Rad über dem Rand die Ansicht, statt zu zoomen. Seitliches Scrollen bleibt Scrollen.
  canvasWrap!.addEventListener(
    "wheel",
    (e) => {
      if (e.deltaY === 0) return;
      e.preventDefault();
      const stufen = zoomStufen(e.deltaY, e.deltaMode);
      if (stufen !== 0) setScale(scale + stufen, e);
    },
    { passive: false }
  );
}

// ---- Info-Tab ----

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
  for (const p of connection!.db.player.iter()) {
    if (p.mapId === currentMapId && Math.floor(p.posX) === x && Math.floor(p.posY) === y) {
      text += ` - Spieler ${escapeHtml(p.name)}`;
      break;
    }
  }
  return text;
}

function npcDetailHtml(npc: NpcRow): string {
  const profil = connection!.db.npcProfil.Art.find(npc.art);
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
    const stufe = npc.art === NPC_ART_MENSCH ? connection!.db.kultivierung.NpcId.find(npc.npcId)?.stufe ?? 0 : 0;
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
      const f = connection!.db.npc.NpcId.find(e.feindNpcId);
      feind = f ? `${NPC_ART_NAMES[f.art]} #${f.npcId}` : `NPC #${e.feindNpcId}`;
    } else if (e.feindSpielerId !== 0n) {
      const f = connection!.db.player.PlayerId.find(e.feindSpielerId);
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

function playerDetailHtml(p: PlayerRow): string {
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

function refreshAuswahl(): void {
  const el = document.getElementById("auswahl-info");
  if (!el || !connection) return;
  // Nicht neu zeichnen, während in der Auswahl-Info ein Feld bedient wird (Zug-Auswahl, Stufe) - sonst
  // setzt die sekündliche Auffrischung die Eingabe zurück.
  const fokus = document.activeElement;
  if (fokus && el.contains(fokus) && (fokus.tagName === "SELECT" || fokus.tagName === "INPUT")) return;
  if (selectedNpcId !== null) {
    const npc = connection.db.npc.NpcId.find(selectedNpcId);
    el.innerHTML = npc ? npcDetailHtml(npc) : "NPC nicht mehr vorhanden.";
  } else if (selectedPlayerId !== null) {
    const p = connection.db.player.PlayerId.find(selectedPlayerId);
    el.innerHTML = p ? playerDetailHtml(p) : "Spieler nicht mehr vorhanden.";
  } else {
    el.textContent = "Nichts ausgewählt - Linksklick auf einen NPC oder Spieler.";
  }
}

function verlaufZeilen(): VerlaufRow[] {
  return Array.from(connection!.db.oekoVerlauf.iter())
    .filter((v) => v.mapId === currentMapId)
    .sort((a, b) => (a.zeitUs < b.zeitUs ? -1 : a.zeitUs > b.zeitUs ? 1 : 0));
}

function refreshBestand(): void {
  const tabelle = document.getElementById("bestand-tabelle")!;
  const arten = NPC_ART_NAMES.length;
  const anzahl = new Array<number>(arten).fill(0);
  let gesamt = 0;
  for (const npc of connection!.db.npc.iter()) {
    if (npc.mapId !== currentMapId) continue;
    if (npc.art < arten) anzahl[npc.art]++;
    gesamt++;
  }
  let begabt = 0;
  let erwacht = 0;
  for (const k of connection!.db.kultivierung.iter()) {
    if (k.mapId !== currentMapId) continue;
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

function profilHtml(p: ProfilRow): string {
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

function renderProfiles(): void {
  const liste = document.getElementById("profile-liste");
  if (!liste || !connection) return;
  const offen = new Set(
    Array.from(liste.querySelectorAll<HTMLDetailsElement>("details[open]")).map((d) => d.dataset.art)
  );
  const profile = Array.from(connection.db.npcProfil.iter()).sort((a, b) => a.art - b.art);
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

function refreshInfoPanel(): void {
  if (!connection || currentMapId === null) return;
  refreshAuswahl();
  if (currentTool !== "info") return;
  refreshBestand();
}

function bindInfoPanel(): void {
  document.getElementById("verlauf-fenster")!.addEventListener("change", refreshInfoPanel);
  bindKultivierungKnoepfe();
  // Tabellen sekündlich auffrischen (ein NpcTick pro Sekunde) statt bei jedem der
  // hunderten Zeilen-Callbacks.
  window.setInterval(refreshInfoPanel, 1000);
}

// ---- Boot ----

async function startEditor(): Promise<void> {
  document.getElementById("login-screen")!.classList.add("hidden");
  document.getElementById("editor-screen")!.classList.remove("hidden");

  canvas = document.getElementById("editor-canvas") as HTMLCanvasElement;
  canvasWrap = document.getElementById("editor-canvas-wrap");
  ctx = canvas.getContext("2d")!;

  buildPalette();
  bindResourceInputs();
  buildNpcPalette();
  bindToolTabs();
  bindZoomControls();
  bindCanvasEvents();
  window.addEventListener("resize", updateCanvasRand);
  bindPanelToggle();
  bindMapControls();
  bindSimulationControls();
  bindSelectionButtons();
  bindInfoPanel();

  try {
    await subscribeMapList();
  } catch (exc) {
    setStatus(`Fehler: ${exc instanceof Error ? exc.message : String(exc)}`);
    return;
  }
  // Profile spiegeln die gerade publizierten NPC_VERHALTEN-Konstanten.
  connection!.reducers.npcProfileAbgleichen({}).catch(reportError);
  // Eine Beobachtung aus einer früheren Sitzung dieser Identity beenden.
  if (ownEinblick()) connection!.reducers.npcBeobachten({ npcId: 0n }).catch(reportError);

  const firstMap = Array.from(connection!.db.worldMeta.iter()).sort((a, b) => a.mapId - b.mapId)[0];
  if (!firstMap) {
    setStatus("Keine Karte vorhanden.");
    return;
  }
  await selectMap(firstMap.mapId);
}

async function attemptUnlock(): Promise<void> {
  const passwordInput = document.getElementById("editor-password-input") as HTMLInputElement;
  const unlockButton = document.getElementById("editor-unlock-button") as HTMLButtonElement;
  const password = passwordInput.value;
  if (!password) return;

  unlockButton.disabled = true;
  setLoginStatus("Prüfe Passwort...", false);
  try {
    const passwordHash = sha256Hex(password);
    await connection!.reducers.editorLogin({ passwordHash });
    if (ownSessionAuthorized()) {
      await startEditor();
    } else {
      setLoginStatus("Falsches Passwort.", true);
    }
  } catch (exc) {
    setLoginStatus(exc instanceof Error ? exc.message : String(exc), true);
  } finally {
    unlockButton.disabled = false;
  }
}

function boot(): void {
  connection = connect(
    (conn) => {
      connection = conn;

      conn.db.worldMeta.onInsert(() => refreshMapList());
      conn.db.worldMeta.onUpdate(() => {
        refreshMapList();
        refreshKartenPause();
      });
      conn.db.worldMeta.onDelete((_ctx, row) => karteVerschwunden(row.mapId));
      conn.db.standardMap.onInsert(() => refreshMapList());
      conn.db.standardMap.onUpdate(() => refreshMapList());
      // Jeder NpcTick schreibt die Uhr (Tick-Zähler) - nur eine Textzeile, billig.
      conn.db.simUhr.onInsert(() => refreshSimulation());
      conn.db.simUhr.onUpdate(() => refreshSimulation());

      // Gelände ändert sich auch ohne Editor (Kräuterfraß, Veröden, Erholung, Nachwachsen):
      // Kachel ins Raster übernehmen, Minimap-Pixel neu, einmal pro Frame neu zeichnen.
      conn.db.worldTile.onUpdate((_ctx, _old, row) => {
        if (!worldGrid || row.mapId !== currentMapId) return;
        worldGrid.setTile(row.x, row.y, {
          biom: row.biomTyp,
          boden: row.boden,
          kraeuter: row.kraeuterMenge,
          spiritStones: row.spiritStones,
          holz: row.holz,
          erz: row.erz,
        });
        scheduleRender();
      });

      conn.db.bau.onInsert(() => scheduleRender());
      conn.db.kultivierung.onInsert(() => scheduleRender());
      conn.db.kultivierung.onUpdate(() => scheduleRender());
      conn.db.bau.onDelete(() => scheduleRender());
      conn.db.npc.onInsert(() => scheduleRender());
      conn.db.npc.onUpdate((_ctx, _old, row) => {
        scheduleRender();
        if (row.npcId === selectedNpcId) updateNpcPanel();
      });
      conn.db.npc.onDelete((_ctx, row) => {
        scheduleRender();
        if (row.npcId === selectedNpcId) {
          draggingNpcId = null;
          selectNpc(null);
        }
      });

      conn.db.player.onInsert(() => scheduleRender());
      conn.db.player.onUpdate((_ctx, _old, row) => {
        scheduleRender();
        if (row.playerId === selectedPlayerId) updatePlayerPanel();
      });
      conn.db.player.onDelete((_ctx, row) => {
        scheduleRender();
        if (row.playerId === selectedPlayerId) {
          draggingPlayerId = null;
          selectPlayer(null);
        }
      });

      // Einblick: kommt einmal pro NpcTick für den beobachteten NPC.
      const einblickGeaendert = () => {
        refreshAuswahl();
        scheduleRender();
      };
      conn.db.npcEinblick.onInsert(einblickGeaendert);
      conn.db.npcEinblick.onUpdate(einblickGeaendert);
      conn.db.npcProfil.onInsert(() => renderProfiles());
      conn.db.npcProfil.onUpdate(() => renderProfiles());

      conn
        .subscriptionBuilder()
        .onApplied(() => {
          // Same tab/Identity already unlocked the editor earlier this session - skip the prompt.
          if (ownSessionAuthorized()) {
            startEditor();
            return;
          }
          document.getElementById("login-form")!.addEventListener("submit", (e) => {
            e.preventDefault();
            attemptUnlock();
          });
        })
        .onError((ctx) => {
          setLoginStatus(
            `Konnte nicht mit dem Server synchronisieren: ${ctx.event?.message ?? "unbekannter Fehler"}`,
            true
          );
        })
        .subscribe([tables.editorSession]);
    },
    (error) => setLoginStatus(error.message || String(error), true)
  );
}

boot();
