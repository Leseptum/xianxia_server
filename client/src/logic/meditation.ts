/**
 * Was ein Klick auf "Meditieren" tut: Qi sammeln, solange das Qi nicht voll ist, sonst einen
 * Durchbruch versuchen (der Server lässt ihn nur bei vollem Qi zu, siehe Durchbruch in spacetimedb/Reducer/Spieler.cs).
 */
export type MeditationsSchritt = "sammeln" | "durchbruch";

export function meditationsSchritt(qi: bigint, qiMaximum: bigint): MeditationsSchritt {
  return qi >= qiMaximum ? "durchbruch" : "sammeln";
}
