import { describe, expect, it } from "vitest";
import { pinchZoom, richtungAusVersatz, startZoom, TouchSteuerung } from "./touch";

describe("richtungAusVersatz", () => {
  it("nimmt die stärkere Achse", () => {
    expect(richtungAusVersatz(30, 5, 10)).toBe("right");
    expect(richtungAusVersatz(-30, 20, 10)).toBe("left");
    expect(richtungAusVersatz(5, -30, 10)).toBe("up");
    expect(richtungAusVersatz(-5, 30, 10)).toBe("down");
  });

  it("gibt in der Totzone keine Richtung", () => {
    expect(richtungAusVersatz(3, 4, 10)).toBeNull();
    expect(richtungAusVersatz(0, 0, 10)).toBeNull();
  });
});

describe("pinchZoom", () => {
  it("skaliert mit dem Fingerabstand und begrenzt", () => {
    expect(pinchZoom(100, 200, 1, 0.3, 3)).toBe(2);
    expect(pinchZoom(100, 50, 1, 0.3, 3)).toBe(0.5);
    expect(pinchZoom(100, 1000, 1, 0.3, 3)).toBe(3);
    expect(pinchZoom(100, 1, 1, 0.3, 3)).toBe(0.3);
    expect(pinchZoom(0, 50, 1.2, 0.3, 3)).toBe(1.2);
  });
});

describe("startZoom", () => {
  it("bleibt auf großen Bildschirmen beim Standard", () => {
    expect(startZoom(1920, 1080, 64, 9, 0.3, 1)).toBe(1);
  });

  it("zoomt auf dem Handy heraus, so dass ~9 Kacheln auf die kurze Seite passen", () => {
    expect(startZoom(390, 844, 64, 9, 0.3, 1)).toBeCloseTo(390 / 576);
    expect(startZoom(844, 390, 64, 9, 0.3, 1)).toBeCloseTo(390 / 576);
  });
});

describe("TouchSteuerung", () => {
  it("liefert die Richtung des Steuerkreuzes als Tasten", () => {
    const t = new TouchSteuerung();
    expect(t.richtung).toBeNull();
    t.steuern(1, "left");
    expect(t.tasten).toEqual({ up: false, down: false, left: true, right: false });
    t.steuern(1, "up");
    expect(t.richtung).toBe("up");
    t.loslassen(1);
    expect(t.richtung).toBeNull();
  });

  it("merkt sich HUD-Finger, damit sie nicht als Pinch zählen", () => {
    const t = new TouchSteuerung();
    t.hudBeruehrt(2);
    t.steuern(3, null);
    expect(t.imHud(2)).toBe(true);
    expect(t.imHud(3)).toBe(true);
    expect(t.richtung).toBeNull();
    t.loslassen(2);
    expect(t.imHud(2)).toBe(false);
  });

  it("lässt bei Fokusverlust alles los", () => {
    const t = new TouchSteuerung();
    t.steuern(1, "right");
    t.alleLoslassen();
    expect(t.richtung).toBeNull();
    expect(t.imHud(1)).toBe(false);
  });
});
