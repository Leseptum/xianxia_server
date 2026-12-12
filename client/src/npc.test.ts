import { describe, expect, it } from "vitest";
import { CHARAKTERZUG_NAMEN, kannSammeln, lebensdauerMitStufe, menschTitel } from "./npc";

describe("menschTitel", () => {
  it("names an ordinary human without row or cultivation", () => {
    expect(menschTitel(undefined)).toBe("Mensch");
    expect(menschTitel({ stufe: 0, qiBegabt: false, charakterzug: 0 })).toBe("Mensch");
  });

  it("marks humans born with Qi talent", () => {
    expect(menschTitel({ stufe: 0, qiBegabt: true, charakterzug: 0 })).toBe("Mensch · Qi-begabt");
  });

  it("shows stage and character trait once awakened", () => {
    expect(menschTitel({ stufe: 1, qiBegabt: false, charakterzug: 10 })).toBe("Mensch · Stufe 1 · Der Weise");
    expect(menschTitel({ stufe: 2, qiBegabt: true, charakterzug: 12 })).toBe("Mensch · Stufe 2 · Der Herrscher");
  });
});

describe("kannSammeln", () => {
  it("is true for talented humans and from stage 1 on", () => {
    expect(kannSammeln({ stufe: 0, qiBegabt: false, charakterzug: 0 })).toBe(false);
    expect(kannSammeln({ stufe: 0, qiBegabt: true, charakterzug: 0 })).toBe(true);
    expect(kannSammeln({ stufe: 1, qiBegabt: false, charakterzug: 3 })).toBe(true);
  });
});

describe("CHARAKTERZUG_NAMEN", () => {
  it("has the 12 archetypes after the empty slot 0", () => {
    expect(CHARAKTERZUG_NAMEN).toHaveLength(13);
    expect(CHARAKTERZUG_NAMEN[0]).toBe("");
    expect(CHARAKTERZUG_NAMEN.slice(1).every((n) => n.startsWith("Der "))).toBe(true);
  });
});

describe("lebensdauerMitStufe", () => {
  it("adds the full base lifespan per stage", () => {
    expect(lebensdauerMitStufe(3600, 0)).toBe(3600);
    expect(lebensdauerMitStufe(3600, 1)).toBe(7200);
    expect(lebensdauerMitStufe(3600, 9)).toBe(36000);
  });
});
