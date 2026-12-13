// Simulation: Pause und Zeitraffer (SimUhr, alle Karten) und Pause einer Karte (WorldMeta).
import { ZEITRAFFER_MAX } from "./konstanten";
import { clearError, reportError } from "./meldungen";
import { ed } from "./zustand";

export function refreshSimulation(): void {
  const uhr = ed.connection?.db.simUhr.Id.find(0);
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
export function refreshKartenPause(): void {
  const status = document.getElementById("karte-pause-status")!;
  const knopf = document.getElementById("karte-pause-button") as HTMLButtonElement;
  const meta = ed.currentMapId !== null ? ed.connection?.db.worldMeta.MapId.find(ed.currentMapId) : undefined;
  const uhr = ed.connection?.db.simUhr.Id.find(0);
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

export function bindSimulationControls(): void {
  const faktor = document.getElementById("sim-faktor") as HTMLSelectElement;
  for (let f = 1; f <= ZEITRAFFER_MAX; f++) {
    const opt = document.createElement("option");
    opt.value = String(f);
    opt.textContent = f === 1 ? "1× (Echtzeit)" : `${f}×`;
    faktor.appendChild(opt);
  }
  faktor.addEventListener("change", async () => {
    try {
      await ed.connection!.reducers.zeitrafferSetzen({ faktor: Number(faktor.value) });
      clearError();
    } catch (exc) {
      reportError(exc);
    }
    faktor.blur();
    refreshSimulation();
  });

  const kartenKnopf = document.getElementById("karte-pause-button") as HTMLButtonElement;
  kartenKnopf.addEventListener("click", async () => {
    const meta = ed.currentMapId !== null ? ed.connection!.db.worldMeta.MapId.find(ed.currentMapId) : undefined;
    if (!meta) return;
    kartenKnopf.disabled = true;
    try {
      await ed.connection!.reducers.kartePausieren({ mapId: meta.mapId, pausieren: !meta.pausiert });
      clearError();
    } catch (exc) {
      reportError(exc);
    }
    refreshKartenPause();
  });

  const knopf = document.getElementById("sim-pause-button") as HTMLButtonElement;
  knopf.addEventListener("click", async () => {
    const uhr = ed.connection!.db.simUhr.Id.find(0);
    if (!uhr) return;
    knopf.disabled = true;
    try {
      await ed.connection!.reducers.simulationPausieren({ pausiert: !uhr.pausiert });
      clearError();
    } catch (exc) {
      reportError(exc);
    }
    refreshSimulation();
  });
}
