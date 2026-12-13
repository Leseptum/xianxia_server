// Serveradresse, Datenbank und Schrittintervall kommen aus @xianxia/gemeinsam/server (gleich für
// beide Clients, dort auch die Regeln für ?server=/?db=); hier nur die Render-Konstanten des Testclients.
import { DATABASE_NAME, SERVER_URI, STEP_INTERVAL_MS } from "@xianxia/gemeinsam/server";

export const CONFIG = {
  SERVER_URI,
  DATABASE_NAME,
  TILE_SIZE: 24,
  STEP_INTERVAL_MS, // time between grid steps while a movement key is held
  HUD_HEIGHT: 90,
  MAP_MARGIN: 20,
};
