import { describe, expect, it } from "vitest";
import {
  NPC_ART_FARBEN,
  artenAusMaske,
  helligkeit,
  kontrast,
  escapeHtml,
  formatDauer,
  naechsterPunkt,
  sparklinePunkte,
  verlaufSummieren,
  zugWirkungen,
  ZUG_WIRKUNGEN,
  type VerlaufZeile,
} from "./editorInfo";
import { CHARAKTERZUG_NAMEN, NPC_ART_NAMES } from "@xianxia/gemeinsam/npc";

describe("ZUG_WIRKUNGEN", () => {
  it("has one entry per character trait plus 'none'", () => {
    expect(ZUG_WIRKUNGEN).toHaveLength(CHARAKTERZUG_NAMEN.length);
    expect(ZUG_WIRKUNGEN[0]).toEqual([]);
  });

  it("splits effects by the human's stage", () => {
    const unschuldiger = zugWirkungen(1, 1);
    expect(unschuldiger.aktiv).toHaveLength(1);
    expect(unschuldiger.gesperrt.map((w) => w.stufe)).toEqual([3]);
    expect(zugWirkungen(1, 3).gesperrt).toHaveLength(0);
    expect(zugWirkungen(99, 5)).toEqual({ aktiv: [], gesperrt: [] });
  });
});

function zeile(minute: number, geboren: number[]): VerlaufZeile {
  const leer = [0, 0];
  return {
    zeitUs: BigInt(minute * 60) * 1_000_000n,
    bestand: leer,
    geboren,
    verhungert: leer,
    altersschwach: leer,
    gerissen: leer,
    durchSpieler: leer,
  };
}

describe("artenAusMaske", () => {
  it("liest die NpcArt-Bits", () => {
    expect(artenAusMaske((1 << 0) | (1 << 1))).toEqual(["Hase", "Wolf"]);
    expect(artenAusMaske(1 << 1)).toEqual(["Wolf"]);
    expect(artenAusMaske(0)).toEqual([]);
  });
});

describe("formatDauer", () => {
  it("formatiert Sekunden, Minuten, Stunden", () => {
    expect(formatDauer(45)).toBe("45 s");
    expect(formatDauer(185)).toBe("3 min 5 s");
    expect(formatDauer(120)).toBe("2 min");
    expect(formatDauer(7800)).toBe("2 h 10 min");
    expect(formatDauer(-3)).toBe("0 s");
  });
});

describe("verlaufSummieren", () => {
  it("summiert nur die Zeilen im Fenster vor der neuesten", () => {
    const zeilen = [zeile(1, [1, 0]), zeile(2, [2, 1]), zeile(3, [4, 0]), zeile(4, [8, 2])];
    const zwei = verlaufSummieren(zeilen, 2, 2);
    expect(zwei.zeilen).toBe(2);
    expect(zwei.geboren).toEqual([12, 2]);
    expect(verlaufSummieren(zeilen, 60, 2).geboren).toEqual([15, 3]);
  });

  it("verträgt leere Verläufe und unsortierte Zeilen", () => {
    expect(verlaufSummieren([], 10, 2).zeilen).toBe(0);
    const zeilen = [zeile(4, [8, 0]), zeile(1, [1, 0])];
    expect(verlaufSummieren(zeilen, 1, 2).geboren).toEqual([8, 0]);
  });
});

describe("naechsterPunkt", () => {
  const punkte = [
    { x: 1.5, y: 1.5 },
    { x: 3.5, y: 1.5 },
  ];
  it("wählt den nächsten Punkt im Radius", () => {
    expect(naechsterPunkt(punkte, 3.2, 1.4, 1)).toBe(1);
    expect(naechsterPunkt(punkte, 1.9, 1.5, 1)).toBe(0);
  });
  it("liefert -1 außerhalb des Radius", () => {
    expect(naechsterPunkt(punkte, 10, 10, 1)).toBe(-1);
  });
});

describe("sparklinePunkte", () => {
  it("skaliert auf das Maximum", () => {
    expect(sparklinePunkte([0, 5, 10], 20, 10)).toEqual([
      [0, 10],
      [10, 5],
      [20, 0],
    ]);
    expect(sparklinePunkte([], 20, 10)).toEqual([]);
  });
});

describe("escapeHtml", () => {
  it("maskiert HTML-Sonderzeichen", () => {
    expect(escapeHtml(`<b a="1">&'`)).toBe("&lt;b a=&quot;1&quot;&gt;&amp;&#39;");
  });
});

describe("NPC-Farben", () => {
  it("hat für jede Art eine eigene Farbe", () => {
    expect(NPC_ART_FARBEN).toHaveLength(NPC_ART_NAMES.length);
    expect(new Set(NPC_ART_FARBEN).size).toBe(NPC_ART_NAMES.length);
  });
  it("wählt lesbare Kontrastfarben", () => {
    expect(helligkeit("#ffffff")).toBeCloseTo(1);
    expect(helligkeit("#000000")).toBe(0);
    expect(kontrast("#ffd23f")).toBe("#000000");
    expect(kontrast("#1e1e1e")).toBe("#ffffff");
  });
});
