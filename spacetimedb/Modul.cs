global using SpacetimeDB;
global using Xianxia.Welt;
global using Xianxia.Simulation;
global using static Xianxia.Welt.Karte;
global using static Xianxia.Welt.Gelaende;
global using static Xianxia.Welt.SimZeit;
// Die Tabelle Module.Kultivierung verdeckt im Modul die gleichnamige Klasse der Simulation.
global using KultivierungsRegeln = Xianxia.Simulation.Kultivierung;

// SpacetimeDB-Modul: nur die Anbindung an die Datenbank. Spiel- und Simulationsregeln liegen in den
// Bibliotheken unter kern/ (ohne SpacetimeDB-Abhängigkeit, mit Tests in kern/Tests):
//   Xianxia.Welt        Kartenmaße, Biom/Boden, Spielzeit, Kartengenerator, Wegfindung
//   Xianxia.Simulation  NPC-Verhalten, Ökologie, Kultivierung, Charakterzüge, Herrschaft (auf eigenen Structs)
// Hier:
//   Tabellen/   alle Tabellen (Schema - Spalten nur hinten anhängen, mit Default)
//   Reducer/    Spieler, Editor, Karten, NPCs, Zeit, Beobachtung
//   Tick/       NpcTick: Zeilen laden -> Xianxia.Simulation.Tick -> zurückschreiben; Terrain-Cache, Nachwachsen,
//               StdbWelt (ISimWelt über ReducerContext.Db), Zuordnung (Zeilen <-> Simulations-Structs)
// Alles bleibt eine partielle Klasse Module, wie es der SpacetimeDB-Codegenerator erwartet.
public static partial class Module
{
    // Gedächtnis der Simulation zwischen den Ticks (Modulspeicher: nach einem Publish leer).
    private static readonly SimSpeicher SIM = new(new StdbLog());

    private sealed class StdbLog : ISimLog
    {
        public void Info(string text) => Log.Info(text);
        public void Warn(string text) => Log.Warn(text);
    }

    // Resolves the PlayerId this connection is currently allowed to act as. A successful
    // Register or Login writes a PlayerSession row binding ctx.Sender to that PlayerId
    // (see those reducers) - checked first so a relogin from a fresh Identity (new tab,
    // cleared session, different device) actually works, not just a hash match on the
    // connecting Identity itself. Falls back to the raw hash for rows created before this
    // fix / Identities that only ever registered and never needed a PlayerSession lookup;
    // still safe, since that hash is still only ever *their own* PlayerId.
    private static ulong SenderPlayerId(ReducerContext ctx)
    {
        var session = ctx.Db.PlayerSession.Identity.Find(ctx.Sender);
        if (session != null) return session.Value.PlayerId;
        return (ulong)Math.Abs(ctx.Sender.GetHashCode());
    }

    // Ob ctx.Sender aktuell für Editor-Reducer (EditTile, KarteSpeichern/KarteLoeschen, Npc-/Spieler-CRUD)
    // freigeschaltet ist - separater Autorisierungskanal von SenderPlayerId, siehe EditorLogin.
    private static bool EditorAuthorized(ReducerContext ctx)
    {
        var session = ctx.Db.EditorSession.Owner.Find(ctx.Sender);
        return session != null && session.Value.Authorized;
    }

    // Einzige Quelle der Wahrheit für "kann hier etwas stehen": Boden weder Wasser noch Fels
    // (Gelaende.BodenBegehbar). Genutzt von UpdatePosition und SpawnPunkt; die NPC-Ticks prüfen dieselbe Regel
    // über den Terrain-Cache (Xianxia.Welt.Wege.Schritte.Begehbar). Eine nicht existente Kachel gilt als begehbar.
    private static bool IstBegehbar(ReducerContext ctx, uint mapId, int x, int y)
    {
        var tile = ctx.Db.WorldTile.TileId.Find(KachelId(mapId, x, y));
        return tile == null || BodenBegehbar(tile.Value.Boden);
    }

    // Spawnpunkt für neue Spieler: das nächste begehbare Feld zur Kartenmitte, gesucht in
    // wachsenden Chebyshev-Ringen (Radius 0, 1, 2, ...) - deterministisch, damit alle Spieler
    // einer Karte am selben Punkt starten. Die Kartenmitte kann Wasser/Berg sein (beim alten
    // Generator mit Seed 42 war sie es), ein fester Spawn dort ließ neue Spieler festsitzen.
    // Findet sich gar nichts Begehbares (nur Wasser/Fels), bleibt es bei der Mitte.
    private static (int X, int Y) SpawnPunkt(ReducerContext ctx, uint mapId)
    {
        int mx = WELT_BREITE / 2, my = WELT_HOEHE / 2;
        int maxRadius = Math.Max(WELT_BREITE, WELT_HOEHE);
        for (int r = 0; r < maxRadius; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue; // nur der Ringrand
                int x = mx + dx, y = my + dy;
                if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) continue;
                if (IstBegehbar(ctx, mapId, x, y)) return (x, y);
            }
        }
        return (mx, my);
    }

    // Diagnose (12.12.2026): ein Insert mit schon vorhandenem Schlüssel ließ jeden NpcTick scheitern - und mit
    // ihm die ganze Transaktion. Hier wird der Fall mit Tabelle und Schlüssel geloggt und übersprungen.
    private static void EinfuegenGeprueft(string tabelle, ulong schluessel, Action einfuegen)
    {
        try { einfuegen(); }
        catch (Exception e) { Log.Warn($"Insert übersprungen: {tabelle} #{schluessel} ({e.GetType().Name}: {e.Message})"); }
    }
}
