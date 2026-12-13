// @vitest-environment node
// Schichtregeln des Phaser-Clients (CLAUDE.md "Game client architecture"):
//   scenes/ + view/ (Phaser)  ->  net/ (SDK, kein Phaser)  ->  logic/ (weder Phaser noch SDK)
// Szenen fassen das SDK nie an (Zeilentypen per `import type` sind erlaubt, sie verschwinden beim Bauen),
// net/ importiert nie Phaser, Tests nie Phaser.
import { describe, expect, it } from "vitest";
import { dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { aufloesen, quellenLesen, zyklus } from "@xianxia/gemeinsam/importe";

const quellen = quellenLesen(dirname(fileURLToPath(import.meta.url)));
const SDK = ["spacetimedb", "@xianxia/gemeinsam/module_bindings", "@xianxia/gemeinsam/module_bindings/types", "@xianxia/gemeinsam/connection"];

function verstoesse(dateien: (d: string) => boolean, verboten: (ziel: string) => boolean, nurWerte = false): string[] {
  return quellen
    .filter((q) => dateien(q.datei))
    .flatMap((q) =>
      (nurWerte ? q.wertImporte : q.importe).filter((i) => verboten(aufloesen(q.datei, i))).map((i) => `${q.datei}: ${i}`)
    );
}

describe("Architektur von client/", () => {
  it("finds its sources", () => {
    expect(quellen.map((q) => q.datei)).toContain("net/GameClient.ts");
  });

  it("net/ never imports Phaser, scenes or views", () => {
    expect(verstoesse((d) => d.startsWith("net/"), (z) => z === "phaser" || /^(scenes|view)\//.test(z))).toEqual([]);
  });

  it("scenes/ and view/ never touch the SDK (row types only via import type)", () => {
    expect(verstoesse((d) => /^(scenes|view)\//.test(d), (z) => SDK.includes(z), true)).toEqual([]);
  });

  it("logic/ imports neither Phaser nor the SDK nor net/scenes/view", () => {
    expect(
      verstoesse((d) => d.startsWith("logic/"), (z) => z === "phaser" || SDK.includes(z) || /^(net|scenes|view)\//.test(z))
    ).toEqual([]);
  });

  it("tests never import Phaser", () => {
    expect(verstoesse((d) => d.endsWith(".test.ts"), (z) => z === "phaser")).toEqual([]);
  });

  it("never reaches into web_client/", () => {
    expect(verstoesse(() => true, (z) => z.includes("web_client"))).toEqual([]);
  });

  it("has no import cycles", () => {
    expect(zyklus(quellen)).toBeNull();
  });
});
