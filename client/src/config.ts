// Serveradresse, Datenbank und Schrittintervall kommen aus @xianxia/gemeinsam/server (gleich für
// beide Clients, dort auch die Regeln für ?server=/?db=); hier nur die Konstanten des Phaser-Clients.
import { DATABASE_NAME, SERVER_URI, STEP_INTERVAL_MS } from "@xianxia/gemeinsam/server";

export const CONFIG = {
  SERVER_URI,
  DATABASE_NAME,
  STEP_INTERVAL_MS, // Zeit zwischen zwei Feld-Schritten bei gehaltener Taste (wie web_client)

  // Top-Down, nicht gedreht, quadratische Kacheln - siehe src/logic/projection.ts.
  TILE_WIDTH: 64,
  TILE_HEIGHT: 64,

  // Interpolation zwischen Positionsupdates (src/logic/interpolation.ts).
  // Spieler laufen im STEP_INTERVAL_MS-Takt -> gleiche Dauer ergibt eine durchgehende
  // Laufbewegung. NPCs ziehen pro NpcTick ein Feld weiter, beim Sprint bis zu drei (SprintSchritte in
  // kern/Simulation/Arten.cs, bleibt <= SNAP_DISTANCE). NPC_MOVE_MS gilt bei Echtzeit; mit Zeitraffer gleiten
  // Schritte höchstens ein Tick-Intervall lang (npcBewegungMs in src/logic/interpolation.ts).
  PLAYER_MOVE_MS: 150,
  NPC_MOVE_MS: 600,
  // Ab dieser Sprungweite (Tschebyschew, in Kacheln) wird nicht mehr gelaufen, sondern
  // direkt versetzt (z. B. Editor-"Spieler verschieben", Korrektur nach Verbindungsproblemen).
  SNAP_DISTANCE: 3,

  ZOOM_MIN: 0.3,
  ZOOM_MAX: 3,
  ZOOM_DEFAULT: 1,
  ZOOM_STEP: 1.15, // Faktor pro Mausrad-Raste
  LABEL_MIN_ZOOM: 0.6, // darunter werden Namensschilder/HP-Balken ausgeblendet (unlesbar klein)

  CAMERA_LERP: 0.15,
};
