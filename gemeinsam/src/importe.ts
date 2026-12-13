/// <reference types="node" />
// Liest die Importe von TypeScript-Quellen - für die Architekturtests der drei Pakete
// (gemeinsam/src/architektur.test.ts, client/src/architektur.test.ts, web_client/src/architektur.test.ts).
// Nur Node (fs), nie im Browser-Bundle verwenden.
import { readdirSync, readFileSync } from "node:fs";
import { join, relative } from "node:path";

export interface Quelle {
  /** Pfad relativ zum Wurzelverzeichnis, mit "/" (z. B. "net/GameClient.ts"). */
  datei: string;
  /** Importierte Modulangaben, wie sie im Quelltext stehen ("phaser", "../logic/movement", ...). */
  importe: string[];
  /** Davon die, die zur Laufzeit geladen werden (ohne reine `import type`/`export type`). */
  wertImporte: string[];
}

/** Alle .ts-Dateien unter `wurzel` (rekursiv), ohne die erzeugten module_bindings. */
export function quellenLesen(wurzel: string): Quelle[] {
  const erg: Quelle[] = [];
  const gehen = (verz: string) => {
    for (const e of readdirSync(verz, { withFileTypes: true })) {
      const pfad = join(verz, e.name);
      if (e.isDirectory()) {
        if (e.name !== "module_bindings" && e.name !== "node_modules") gehen(pfad);
      } else if (e.name.endsWith(".ts")) {
        const text = readFileSync(pfad, "utf8");
        const treffer = [...text.matchAll(/^\s*(import|export)(\s+type)?\b[^;]*?\bfrom\s+"([^"]+)"|^\s*import\s+"([^"]+)"/gm)];
        const importe = treffer.map((m) => m[3] ?? m[4]);
        const wertImporte = treffer.filter((m) => !m[2]).map((m) => m[3] ?? m[4]);
        erg.push({ datei: relative(wurzel, pfad).split("\\").join("/"), importe, wertImporte });
      }
    }
  };
  gehen(wurzel);
  return erg;
}

/** Löst einen relativen Import zur Datei (ohne Endung) relativ zur Wurzel auf; Pakete bleiben wie sie sind. */
export function aufloesen(von: string, ziel: string): string {
  if (!ziel.startsWith(".")) return ziel;
  const teile = von.split("/").slice(0, -1);
  for (const t of ziel.split("/")) {
    if (t === "..") teile.pop();
    else if (t !== ".") teile.push(t);
  }
  return teile.join("/").replace(/\.ts$/, "");
}

/** Erster gefundener Zyklus im Importgraph (nur relative Importe), sonst null. */
export function zyklus(quellen: Quelle[]): string[] | null {
  const kanten = new Map<string, string[]>();
  for (const q of quellen) {
    const knoten = q.datei.replace(/\.ts$/, "");
    kanten.set(knoten, q.importe.filter((i) => i.startsWith(".")).map((i) => aufloesen(q.datei, i)));
  }
  const zustand = new Map<string, 1 | 2>(); // 1 = auf dem Stapel, 2 = fertig
  const stapel: string[] = [];
  const besuchen = (k: string): string[] | null => {
    if (zustand.get(k) === 2) return null;
    if (zustand.get(k) === 1) return [...stapel.slice(stapel.indexOf(k)), k];
    zustand.set(k, 1);
    stapel.push(k);
    for (const n of kanten.get(k) ?? []) {
      const z = besuchen(n);
      if (z) return z;
    }
    stapel.pop();
    zustand.set(k, 2);
    return null;
  };
  for (const k of kanten.keys()) {
    const z = besuchen(k);
    if (z) return z;
  }
  return null;
}
