// @vitest-environment node
// Schichtregeln von web_client/: Testclient (app.ts) und Karteneditor (editor.ts + editor/) sind getrennt,
// die Editor-Module bilden einen Graphen ohne Zyklen (Reihenfolge im Kopf von editor.ts), und die reinen
// Module (ohne DOM-Zustand und SDK) bleiben rein, damit sie testbar sind.
import { describe, expect, it } from "vitest";
import { dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { aufloesen, quellenLesen, zyklus } from "@xianxia/gemeinsam/importe";

const quellen = quellenLesen(dirname(fileURLToPath(import.meta.url)));
const REIN = ["editor/editorInfo.ts", "editor/kartenVorschau.ts", "editor/bedienung.ts", "editor/konstanten.ts", "editor/herrschaftsKarte.ts"];

function ziele(datei: string): string[] {
  return quellen.find((q) => q.datei === datei)!.importe.map((i) => aufloesen(datei, i));
}

describe("Architektur von web_client/", () => {
  it("finds its sources", () => {
    expect(quellen.map((q) => q.datei)).toEqual(expect.arrayContaining(["app.ts", "editor.ts", ...REIN]));
  });

  it("keeps the test client and the editor apart", () => {
    const verstoesse = quellen.flatMap((q) => {
      const imp = q.importe.map((i) => aufloesen(q.datei, i));
      if (q.datei.startsWith("editor")) return imp.filter((z) => z === "app").map((z) => `${q.datei}: ${z}`);
      if (q.datei.startsWith("app")) return imp.filter((z) => z.startsWith("editor")).map((z) => `${q.datei}: ${z}`);
      return [];
    });
    expect(verstoesse).toEqual([]);
  });

  it("pure editor modules import neither the SDK nor the editor state", () => {
    const verstoesse = REIN.flatMap((d) =>
      ziele(d)
        .filter((z) => z.includes("module_bindings") || z.endsWith("/connection") || z === "editor/zustand" || z === "spacetimedb")
        .map((z) => `${d}: ${z}`)
    );
    expect(verstoesse).toEqual([]);
  });

  it("editor/zustand.ts depends on no other editor module", () => {
    expect(ziele("editor/zustand.ts").filter((z) => z.startsWith("editor/"))).toEqual([]);
  });

  it("editor modules never import the entry point", () => {
    const verstoesse = quellen
      .filter((q) => q.datei.startsWith("editor/"))
      .flatMap((q) => q.importe.filter((i) => aufloesen(q.datei, i) === "editor").map((i) => `${q.datei}: ${i}`));
    expect(verstoesse).toEqual([]);
  });

  it("never reaches into client/ or Phaser", () => {
    const verstoesse = quellen.flatMap((q) =>
      q.importe.filter((i) => i === "phaser" || /(^|\/)client\//.test(i)).map((i) => `${q.datei}: ${i}`)
    );
    expect(verstoesse).toEqual([]);
  });

  it("has no import cycles", () => {
    expect(zyklus(quellen)).toBeNull();
  });
});
