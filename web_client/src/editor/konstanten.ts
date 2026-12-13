// Beschriftungen und Spiegel von Server-Konstanten für den Editor - von Hand synchron zu halten mit
// kern/Welt/Gelaende.cs (Biom, Boden), kern/Simulation/Arten.cs (NPC_VERHALTEN[art].BauBoden, BauBreite)
// und kern/Welt/SimZeit.cs (ZEITRAFFER_MAX).
import { BIOM, BODEN } from "@xianxia/gemeinsam/world";

export const BIOM_NAMES: Record<number, string> = {
  [BIOM.WASSER]: "Wasser",
  [BIOM.STRAND]: "Strand",
  [BIOM.EBENE]: "Ebene",
  [BIOM.WALD]: "Wald",
  [BIOM.BERG]: "Berg",
  [BIOM.SCHNEE]: "Schnee",
  [BIOM.WUESTE]: "Wüste",
  [BIOM.SUMPF]: "Sumpf",
};

export const BODEN_NAMES: Record<number, string> = {
  [BODEN.WASSER]: "Wasser",
  [BODEN.SAND]: "Sand",
  [BODEN.GRAS]: "Gras",
  [BODEN.WALDBODEN]: "Waldboden",
  [BODEN.FELS]: "Fels",
  [BODEN.SCHNEE]: "Schnee",
  [BODEN.SCHLAMM]: "Schlamm",
  [BODEN.ERDE]: "Erde",
  [BODEN.HASENBAU]: "Hasenbau",
  [BODEN.WOLFSBAU]: "Wolfsbau",
  [BODEN.LANGHAUS]: "Langhaus",
};

/** Boden des Baus je NpcArt (NPC_VERHALTEN[art].BauBoden) und seine Breite in Kacheln ab Bau.x. */
export const BAU_BODEN = [BODEN.HASENBAU, BODEN.WOLFSBAU, BODEN.LANGHAUS];
export const BAU_BREITE = [1, 1, 2];
export const istBauBoden = (boden: number) => (BAU_BODEN as readonly number[]).includes(boden);

export const ZEITRAFFER_MAX = 20; // wie ZEITRAFFER_MAX in kern/Welt/SimZeit.cs

/** Ring um Menschen: Gold = erwacht (Stufe 1+), hellblau = Qi-begabt geboren, noch nicht aufgestiegen. */
export const RING_ERWACHT = "#ffd23c";
export const RING_QI_BEGABT = "#7fd8ff";
