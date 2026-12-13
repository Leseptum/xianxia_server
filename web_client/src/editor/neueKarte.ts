// Neue Karte: Vorschau im Browser (kartengenerator.ts), Speichern schickt die Kacheln.
import { KARTE_BREITE, KARTE_HOEHE, karteGenerieren, type KartenErgebnis, type KartenParameter, STANDARD_PARAMETER } from "@xianxia/gemeinsam/kartengenerator";
import { biomRgb } from "@xianxia/gemeinsam/world";
import { selectMap } from "./karten";
import { biomAnteile, gerundet, gleicheParameter, parameterBereinigen, type VorschauModus, vorschauPixel } from "./kartenVorschau";
import { BIOM_NAMES } from "./konstanten";
import { clearError, reportError, setStatus, showError } from "./meldungen";
import { ed } from "./zustand";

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

export function bindKartenVorschau(): void {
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
    const meta = ed.currentMapId === null ? undefined : ed.connection!.db.worldMeta.MapId.find(ed.currentMapId);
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
      await ed.connection!.reducers.karteSpeichern({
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
      const created = Array.from(ed.connection!.db.worldMeta.iter())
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
