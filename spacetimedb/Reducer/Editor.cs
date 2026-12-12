// Editor: Passwort/Anmeldung, Gelände malen, Spieler verschieben/löschen. Alle Editor-Reducer prüfen
// EditorAuthorized und nehmen explizite mapId/playerId - die bewusste Ausnahme, weil die Autorisierung über
// EditorSession läuft.
public static partial class Module
{
    // Meant to be called exactly once from the CLI right after `spacetime publish`
    // (`spacetime call <db> set_editor_password <sha256-hex-of-your-chosen-password>`),
    // never from the web client - that's what keeps the actual secret out of git and off
    // the wire except for that one deployer-initiated call. No-ops if already set, so a
    // stray/malicious call can't overwrite an existing password.
    [SpacetimeDB.Reducer]
    public static void SetEditorPassword(ReducerContext ctx, string passwordHash)
    {
        if (ctx.Db.EditorSecret.Id.Find(0) != null)
        {
            Log.Warn("Editor-Passwort ist bereits gesetzt, Aufruf ignoriert.");
            return;
        }
        ctx.Db.EditorSecret.Insert(new EditorSecret { Id = 0, PasswordHash = passwordHash });
        Log.Info("Editor-Passwort gesetzt.");
    }

    [SpacetimeDB.Reducer]
    public static void EditorLogin(ReducerContext ctx, string passwordHash)
    {
        var secret = ctx.Db.EditorSecret.Id.Find(0);
        bool authorized = secret != null && secret.Value.PasswordHash == passwordHash;

        if (ctx.Db.EditorSession.Owner.Find(ctx.Sender) != null)
            ctx.Db.EditorSession.Owner.Update(new EditorSession { Owner = ctx.Sender, Authorized = authorized });
        else
            ctx.Db.EditorSession.Insert(new EditorSession { Owner = ctx.Sender, Authorized = authorized });
    }

    // Editor: Boden und Ressourcen einer Kachel setzen. Das Biom bleibt (Generatorwert).
    [SpacetimeDB.Reducer]
    public static void EditTile(ReducerContext ctx, uint mapId, short x, short y, byte boden,
        byte kraeuterMenge, byte spiritStones, byte holz, byte erz)
    {
        if (!EditorAuthorized(ctx)) return;

        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;
        if (boden > BODEN_MAX) return;

        var tile = ctx.Db.WorldTile.TileId.Find(KachelId(mapId, x, y));
        if (tile == null) return;
        var t = tile.Value;
        bool bodenGeaendert = t.Boden != boden;
        bool kraeuterGeaendert = t.KraeuterMenge != kraeuterMenge;
        bool steineGeaendert = t.SpiritStones != spiritStones;
        t.Boden         = boden;
        t.KraeuterMenge = kraeuterMenge;
        t.SpiritStones  = spiritStones;
        t.Holz          = holz;
        t.Erz           = erz;
        ctx.Db.WorldTile.TileId.Update(t);
        ctx.Db.Erholung.TileId.Delete(t.TileId); // Editor-Gelände ist gewollt, keine Rückverwandlung
        ctx.Db.Schonung.TileId.Delete(t.TileId);
        if (bodenGeaendert) SIM.LandstueckeVergessen(mapId); // Begehbarkeit kann sich geändert haben
        int idx = x + y * WELT_BREITE; // Terrain-Cache der NPC-Ticks nachziehen
        TerrainCachePatchen(ctx, mapId,
            bodenGeaendert ? new List<(int, byte)> { (idx, boden) } : null,
            kraeuterGeaendert ? new List<(int, byte)> { (idx, kraeuterMenge) } : null);
        if (steineGeaendert) TerrainVersionErhoehen(ctx, mapId); // Spirit-Stone-Cache neu laden (Meditation, Entdecker)
    }

    // Editor: Rechteck (x0..x1, y0..y1, inklusive, beliebige Ecken) auf einen Boden mit festen
    // Ressourcen setzen (das Biom bleibt) - wie EditTile, aber für große Flächen in einer Transaktion (eine ganze
    // Karte dauert wenige Sekunden). Offene Nachwuchs-Einträge der Kacheln werden gelöscht, damit
    // die gesetzten Mengen nicht gleich wieder anwachsen.
    [SpacetimeDB.Reducer]
    public static void KachelRechteckSetzen(ReducerContext ctx, uint mapId, short x0, short y0, short x1, short y1,
        byte boden, byte kraeuterMenge, byte spiritStones, byte holz, byte erz)
    {
        if (!EditorAuthorized(ctx)) return;
        if (boden > BODEN_MAX) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;

        int xa = Math.Clamp((int)Math.Min(x0, x1), 0, WELT_BREITE - 1), xb = Math.Clamp((int)Math.Max(x0, x1), 0, WELT_BREITE - 1);
        int ya = Math.Clamp((int)Math.Min(y0, y1), 0, WELT_HOEHE - 1), yb = Math.Clamp((int)Math.Max(y0, y1), 0, WELT_HOEHE - 1);
        int gesetzt = 0;
        for (int y = ya; y <= yb; y++)
        for (int x = xa; x <= xb; x++)
        {
            ulong id = KachelId(mapId, x, y);
            var tile = ctx.Db.WorldTile.TileId.Find(id);
            if (tile == null) continue;
            var t = tile.Value;
            if (t.Boden == boden && t.KraeuterMenge == kraeuterMenge && t.SpiritStones == spiritStones
                && t.Holz == holz && t.Erz == erz) continue;
            t.Boden         = boden;
            t.KraeuterMenge = kraeuterMenge;
            t.SpiritStones  = spiritStones;
            t.Holz          = holz;
            t.Erz           = erz;
            ctx.Db.WorldTile.TileId.Update(t);
            ctx.Db.Nachwuchs.TileId.Delete(id);
            ctx.Db.Erholung.TileId.Delete(id);
            ctx.Db.Schonung.TileId.Delete(id);
            gesetzt++;
        }
        if (gesetzt > 0) { TerrainVersionErhoehen(ctx, mapId); SIM.LandstueckeVergessen(mapId); } // Terrain-Cache (Boden + Kräuter) neu laden
        Log.Info($"Karte {mapId}: Editor setzt {gesetzt} Kacheln ({xa},{ya})-({xb},{yb}) auf {(Boden)boden}.");
    }

    // Bewusste, dokumentierte Ausnahme von "nie client-gelieferte playerId annehmen": die
    // Autorisierung läuft hier über den separaten EditorSession-Kanal (nicht über die
    // Spieler-Identität selbst) - analog dazu, wie EditTile bereits beliebige WorldTile-Zeilen
    // ändern darf. Keine Wiederholung der ursprünglichen, längst gefixten
    // Impersonations-Lücke (die betraf normale Gameplay-Reducer ganz ohne separate Autorisierung).
    [SpacetimeDB.Reducer]
    public static void SpielerVerschieben(ReducerContext ctx, ulong playerId, float x, float y)
    {
        if (!EditorAuthorized(ctx)) return;
        var player = ctx.Db.Player.PlayerId.Find(playerId);
        if (player == null) return;

        var p = player.Value;
        p.PosX = Math.Clamp(x, 0, WELT_BREITE - 1);
        p.PosY = Math.Clamp(y, 0, WELT_HOEHE - 1);
        ctx.Db.Player.PlayerId.Update(p);
    }

    [SpacetimeDB.Reducer]
    public static void SpielerLoeschen(ReducerContext ctx, ulong playerId)
    {
        if (!EditorAuthorized(ctx)) return;
        ctx.Db.Player.PlayerId.Delete(playerId);
        ctx.Db.Credential.PlayerId.Delete(playerId);
        ctx.Db.LoginAttempt.PlayerId.Delete(playerId);
        // Alle Bindungen lösen: nach Relogins aus mehreren Tabs hängen mehrere Identities an demselben Konto.
        // Eine übrig gebliebene ließ Register aus diesem Tab später scheitern (PlayerSession-Insert mit
        // schon vorhandener Identity).
        var sessions = new List<Identity>();
        foreach (var session in ctx.Db.PlayerSession.Iter())
            if (session.PlayerId == playerId) sessions.Add(session.Identity);
        foreach (var identity in sessions) ctx.Db.PlayerSession.Identity.Delete(identity);
    }
}
