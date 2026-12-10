// NPC_ART_NAMES/NPC_FARBEN must stay in sync with NpcArt in Npcs.cs - same manual-sync caveat
// as world.ts's BIOM_FARBEN vs. the server's Biom enum. Shared between app.ts/client (play
// clients) and editor.ts (map editor; it has its own editor colours in editorInfo.ts).
export const NPC_ART_NAMES = ["Hase", "Wolf", "Mensch"];

/** Figurenfarbe je NpcArt in den Spielclients. */
export const NPC_FARBEN = ["#c98a3c", "#8a8f9c", "#e9b98f"]; // Hase: hellbraun, Wolf: grau, Mensch: Haut
