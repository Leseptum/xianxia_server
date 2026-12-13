// NPC_ART_NAMES/NPC_FARBEN must stay in sync with NpcArt in kern/Simulation/Arten.cs - same manual-sync caveat
// as world.ts's BIOM_FARBEN vs. the server's Biom enum. Shared between app.ts/client (play
// clients) and editor.ts (map editor; it has its own editor colours in editorInfo.ts).
export const NPC_ART_NAMES = ["Hase", "Wolf", "Mensch"];

/** Figurenfarbe je NpcArt in den Spielclients. */
export const NPC_FARBEN = ["#c98a3c", "#8a8f9c", "#e9b98f"]; // Hase: hellbraun, Wolf: grau, Mensch: Haut

/** NpcArt.Mensch - nur Menschen haben eine Kultivierung (Tabelle kultivierung). */
export const NPC_ART_MENSCH = 2;

/**
 * Charakterzüge (enum Charakterzug in kern/Simulation/Charakterzuege.cs, die 12 Archetypen aus notiz.txt), indiziert
 * nach dem Byte-Wert: 0 = noch nicht erwacht. Bei Änderungen am Server-Enum von Hand nachziehen.
 */
export const CHARAKTERZUG_NAMEN = [
  "",
  "Der Unschuldige",
  "Der Jedermann",
  "Der Held",
  "Der Fürsorger",
  "Der Entdecker",
  "Der Rebell",
  "Der Liebende",
  "Der Schöpfer",
  "Der Narr",
  "Der Weise",
  "Der Magier",
  "Der Herrscher",
];

/** Die Felder einer kultivierung-Zeile, die für die Anzeige gebraucht werden. */
export interface KultivierungAnzeige {
  stufe: number;
  qiBegabt: boolean;
  charakterzug: number;
}

/** Kultivierung verlängert das Leben: +100 % pro Stufe (LEBEN_PRO_STUFE in kern/Simulation/Kultivierung.cs). */
export const LEBEN_PRO_STUFE = 1.0;

/** Lebensdauer eines Menschen auf dieser Stufe, aus der Grund-Lebensdauer seiner Art (npc_profil). */
export function lebensdauerMitStufe(basisS: number, stufe: number): number {
  return Math.round(basisS * (1 + LEBEN_PRO_STUFE * stufe));
}

/** Sammelt selbst Qi: von Geburt an Qi-begabt oder schon auf Stufe 1 erwacht (KannSammeln im Server). */
export function kannSammeln(k: KultivierungAnzeige): boolean {
  return k.qiBegabt || k.stufe >= 1;
}

/**
 * Titel eines Menschen für Labels und Tooltips: "Mensch", "Mensch · Qi-begabt" oder nach dem Erwachen
 * "Mensch · Stufe 1 · Der Weise".
 */
export function menschTitel(k: KultivierungAnzeige | undefined): string {
  if (!k) return NPC_ART_NAMES[NPC_ART_MENSCH];
  const teile = [NPC_ART_NAMES[NPC_ART_MENSCH]];
  if (k.stufe >= 1) {
    teile.push(`Stufe ${k.stufe}`);
    const zug = CHARAKTERZUG_NAMEN[k.charakterzug];
    if (zug) teile.push(zug);
  } else if (k.qiBegabt) {
    teile.push("Qi-begabt");
  }
  return teile.join(" · ");
}
