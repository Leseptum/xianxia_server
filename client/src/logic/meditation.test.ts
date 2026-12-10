import { describe, expect, it } from "vitest";
import { meditationsSchritt } from "./meditation";

describe("meditationsSchritt", () => {
  it("sammelt Qi, solange es nicht voll ist", () => {
    expect(meditationsSchritt(0n, 100n)).toBe("sammeln");
    expect(meditationsSchritt(99n, 100n)).toBe("sammeln");
  });

  it("versucht bei vollem Qi den Durchbruch", () => {
    expect(meditationsSchritt(100n, 100n)).toBe("durchbruch");
    expect(meditationsSchritt(150n, 100n)).toBe("durchbruch");
  });
});
