import { describe, expect, it } from "vitest";
import { anzahlBegrenzen, clamp255, clampScale, zoomStufen, ZOOM_MAX, ZOOM_MIN } from "./bedienung";

describe("zoomStufen", () => {
  it("one mouse wheel notch is one step, up = zoom in", () => {
    const rad = { rest: 0 };
    expect(zoomStufen(rad, -100, 0)).toBe(1);
    expect(zoomStufen(rad, 100, 0)).toBe(-1);
    expect(zoomStufen(rad, 3, 1)).toBe(-1); // Zeilenmodus (Firefox)
  });

  it("sums small trackpad deltas up to 100 px per step", () => {
    const rad = { rest: 0 };
    expect(zoomStufen(rad, -30, 0)).toBe(0);
    expect(zoomStufen(rad, -30, 0)).toBe(0);
    expect(zoomStufen(rad, -30, 0)).toBe(0);
    expect(zoomStufen(rad, -30, 0)).toBe(1);
    expect(rad.rest).toBe(0);
  });

  it("a real notch discards the trackpad remainder", () => {
    const rad = { rest: 0 };
    zoomStufen(rad, 40, 0);
    expect(zoomStufen(rad, -60, 0)).toBe(1);
    expect(rad.rest).toBe(0);
  });
});

describe("clamps", () => {
  it("keeps the zoom between min and max", () => {
    expect(clampScale(0)).toBe(ZOOM_MIN);
    expect(clampScale(99)).toBe(ZOOM_MAX);
    expect(clampScale(4)).toBe(4);
  });

  it("rounds and clamps resource values to a byte", () => {
    expect(clamp255(-3)).toBe(0);
    expect(clamp255(2.6)).toBe(3);
    expect(clamp255(999)).toBe(255);
  });

  it("limits the NPC group count to 1..12", () => {
    expect(anzahlBegrenzen(0)).toBe(1);
    expect(anzahlBegrenzen(5.4)).toBe(5);
    expect(anzahlBegrenzen(40)).toBe(12);
    expect(anzahlBegrenzen(Number.NaN)).toBe(1);
  });
});
