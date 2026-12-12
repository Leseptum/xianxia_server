import { describe, expect, it } from "vitest";
import { zwangsabmeldungsGrund } from "./zwangsabmeldung";

describe("zwangsabmeldungsGrund", () => {
  it("bleibt eingeloggt, solange der Spieler auf der Karte der Session steht", () => {
    expect(zwangsabmeldungsGrund(3, { mapId: 3 })).toBeNull();
  });

  it("meldet ab, wenn der Server den Spieler auf eine andere Karte zieht", () => {
    expect(zwangsabmeldungsGrund(3, { mapId: 1 })).toMatch(/andere Karte/);
  });

  it("meldet ab, wenn der Spieler gelöscht wurde", () => {
    expect(zwangsabmeldungsGrund(3, null)).toMatch(/gelöscht/);
  });
});
