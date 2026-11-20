import { describe, expect, it } from "vitest";
import { colorCss, GEBAEUDE_TYP, isBlockingBuilding, nearestSettlement, rufBeschreibung, tileIndex } from "./buildings";

describe("isBlockingBuilding (mirrors GebaeudeBlockiert in Sippen.cs)", () => {
  const at = { x: 3, y: 4 };
  it("blocks finished huts and storehouses", () => {
    expect(isBlockingBuilding({ ...at, typ: GEBAEUDE_TYP.huette, fortschritt: 100 })).toBe(true);
    expect(isBlockingBuilding({ ...at, typ: GEBAEUDE_TYP.lager, fortschritt: 100 })).toBe(true);
  });
  it("never blocks fields", () => {
    expect(isBlockingBuilding({ ...at, typ: GEBAEUDE_TYP.feld, fortschritt: 100 })).toBe(false);
  });
  it("does not block construction sites", () => {
    expect(isBlockingBuilding({ ...at, typ: GEBAEUDE_TYP.huette, fortschritt: 90 })).toBe(false);
    expect(isBlockingBuilding({ ...at, typ: GEBAEUDE_TYP.lager, fortschritt: 0 })).toBe(false);
  });
});

describe("tileIndex", () => {
  it("is row-major like the server's x + y*width", () => {
    expect(tileIndex(0, 0, 256)).toBe(0);
    expect(tileIndex(5, 2, 256)).toBe(517);
  });
});

describe("colorCss", () => {
  it("formats 0xRRGGBB with leading zeros", () => {
    expect(colorCss(0x00ff08)).toBe("#00ff08");
    expect(colorCss(0xe63c1e)).toBe("#e63c1e");
  });
});

describe("nearestSettlement", () => {
  const a = { name: "a", zentrumX: 10, zentrumY: 10 };
  const b = { name: "b", zentrumX: 14, zentrumY: 10 };
  it("picks the closest settlement within range", () => {
    expect(nearestSettlement(13, 10, [a, b])?.name).toBe("b");
    expect(nearestSettlement(10, 17, [a, b])?.name).toBe("a"); // Tschebyschew 7
  });
  it("returns null when nothing is in range", () => {
    expect(nearestSettlement(30, 30, [a, b])).toBeNull();
  });
});

describe("rufBeschreibung (thresholds as in Sippen.cs)", () => {
  it("classifies hostile / neutral / friendly", () => {
    expect(rufBeschreibung(-30)).toBe("feindlich");
    expect(rufBeschreibung(0)).toBe("neutral");
    expect(rufBeschreibung(20)).toBe("freundlich");
  });
});
