/** Ränder, die auf Handys von Notch, Kamera oder Home-Leiste verdeckt sind (CSS env(safe-area-inset-*)). */
export interface SafeArea {
  top: number;
  right: number;
  bottom: number;
  left: number;
}

let probe: HTMLDivElement | null = null;

/**
 * Liest die Safe-Area-Ränder in CSS-Pixeln. Phaser kennt sie nicht, CSS schon: ein unsichtbares
 * Element bekommt sie als Padding, das wird ausgelesen. Ohne Notch (Desktop) alles 0. Braucht
 * viewport-fit=cover im Viewport-Meta-Tag (index.html).
 */
export function safeArea(): SafeArea {
  if (!probe) {
    probe = document.createElement("div");
    probe.style.cssText =
      "position:fixed;left:0;top:0;width:0;height:0;visibility:hidden;pointer-events:none;" +
      "padding:env(safe-area-inset-top) env(safe-area-inset-right) env(safe-area-inset-bottom) env(safe-area-inset-left);";
    document.body.appendChild(probe);
  }
  const s = getComputedStyle(probe);
  const px = (v: string) => parseFloat(v) || 0;
  return { top: px(s.paddingTop), right: px(s.paddingRight), bottom: px(s.paddingBottom), left: px(s.paddingLeft) };
}

/** Grobe Touch-Erkennung: irgendein grobes Zeigegerät (Finger) vorhanden. */
export function istTouchGeraet(): boolean {
  return typeof window !== "undefined" && (window.matchMedia?.("(any-pointer: coarse)").matches || navigator.maxTouchPoints > 0);
}
