/**
 * Wann der Client sich selbst abmelden muss (erzwungener Logout): die WorldSession gilt nur für die Karte,
 * auf der eingeloggt wurde (Kacheln/NPCs sind auf deren mapId abonniert). Zieht der Server den eigenen
 * Spieler auf eine andere Karte (Editor löscht die Karte, KarteLoeschen) oder löscht ihn (SpielerLoeschen),
 * bleibt sonst eine Welt ohne eigene Figur stehen, in der nichts mehr geht.
 *
 * Rückgabe: der Grund für die Login-Maske, oder null = alles in Ordnung.
 */
export function zwangsabmeldungsGrund(sessionMapId: number, eigeneZeile: { mapId: number } | null): string | null {
  if (!eigeneZeile) return "Dein Spieler wurde gelöscht. Du kannst dich neu registrieren.";
  if (eigeneZeile.mapId !== sessionMapId) {
    return "Du wurdest auf eine andere Karte versetzt (deine Karte wurde gelöscht). Bitte neu einloggen.";
  }
  return null;
}
