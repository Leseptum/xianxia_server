// @vitest-environment node
// Schichtregeln von @xianxia/gemeinsam: gemeinsamer Code kennt keinen der beiden Clients und kein Phaser.
import { describe, expect, it } from "vitest";
import { dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { quellenLesen, zyklus } from "./importe";

const quellen = quellenLesen(dirname(fileURLToPath(import.meta.url)));

describe("Architektur von gemeinsam/", () => {
  it("finds its sources", () => {
    expect(quellen.map((q) => q.datei)).toContain("world.ts");
  });

  it("imports neither a client nor Phaser", () => {
    const verstoesse = quellen.flatMap((q) =>
      q.importe.filter((i) => i === "phaser" || /(^|\/)(client|web_client)\//.test(i)).map((i) => `${q.datei}: ${i}`)
    );
    expect(verstoesse).toEqual([]);
  });

  it("keeps the map generator free of imports (Node scripts load it directly)", () => {
    expect(quellen.find((q) => q.datei === "kartengenerator.ts")!.importe).toEqual([]);
  });

  it("has no import cycles", () => {
    expect(zyklus(quellen)).toBeNull();
  });
});
