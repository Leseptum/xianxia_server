import type { GameClient } from "../net/GameClient";
import type { WorldSession } from "../net/WorldSession";
import type { TouchSteuerung } from "../logic/touch";

export const SCENES = {
  boot: "Boot",
  login: "Login",
  world: "World",
  hud: "Hud",
} as const;

/** Szenen-Daten: Netzwerk-Objekte werden explizit von Szene zu Szene weitergereicht. */
export interface LoginSceneData {
  client: GameClient;
}

export interface WorldSceneData {
  client: GameClient;
  session: WorldSession;
}

/** HudScene bekommt zusätzlich den Touch-Zustand, den sie mit der WorldScene teilt. */
export interface HudSceneData extends WorldSceneData {
  touch: TouchSteuerung;
}
