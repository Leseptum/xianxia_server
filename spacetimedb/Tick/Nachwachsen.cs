// Jeden Tick vor den Karten: fällige Nachwachs- und Erholungszeilen. Gelesen werden nur die fälligen Zeilen
// über den BTree-Index auf FaelligAbUs - früher alle 15 Ticks die ganze Tabelle (~25.000 Zeilen, 2.000-6.000
// fällig), das war mit 0,2-0,5 s die größte Spitze im NpcTick. Die Regeln selbst stehen in
// Xianxia.Simulation.Regeln (Nachwachsen, NachwachsFaellig).
public static partial class Module
{
    // Fällige Kacheln wachsen um je eine Einheit Holz nach, Kräuter nur mit KRAEUTER_NACHWACHS_CHANCE
    // (bis zum Maximum des Bodens). Rückgabe: Zahl der fälligen Zeilen (für die Messpunkte).
    private static int RessourcenNachwachsen(ReducerContext ctx, long jetzt, Dictionary<uint, long> pausiert)
    {
        var faellig = new List<Nachwuchs>(ctx.Db.Nachwuchs.FaelligAbUs.Filter(new Bound<long>(long.MinValue, jetzt)));

        var proKarte = new Dictionary<uint, List<(int Idx, byte Menge)>>();
        foreach (var nw in faellig)
        {
            if (pausiert.TryGetValue(KarteVonKachel(nw.TileId), out long seit))
            {
                // Während der Pause angelegt (z. B. Bau im Editor aufgelöst): parken wie beim Pausieren der Karte.
                ctx.Db.Nachwuchs.TileId.Update(new Nachwuchs { TileId = nw.TileId, FaelligAbUs = Parken(nw.FaelligAbUs, seit) });
                continue;
            }
            var tile = ctx.Db.WorldTile.TileId.Find(nw.TileId);
            if (tile == null) { ctx.Db.Nachwuchs.TileId.Delete(nw.TileId); continue; }

            var t = tile.Value;
            byte kraeuter = t.KraeuterMenge, holz = t.Holz;
            bool geaendert = Regeln.Nachwachsen(ctx.Rng, t.Boden, ref kraeuter, ref holz,
                out bool kraeuterGewachsen, out bool kraeuterVoll, out bool fertig);
            t.KraeuterMenge = kraeuter;
            t.Holz = holz;
            if (kraeuterGewachsen)
            {
                if (!proKarte.TryGetValue(t.MapId, out var liste)) proKarte[t.MapId] = liste = new();
                liste.Add((t.X + t.Y * WELT_BREITE, t.KraeuterMenge));
                if (kraeuterVoll) ctx.Db.Schonung.TileId.Delete(nw.TileId); // einmal voll: Schonung vorbei
            }
            if (geaendert) ctx.Db.WorldTile.TileId.Update(t);

            if (!fertig)
                ctx.Db.Nachwuchs.TileId.Update(new Nachwuchs { TileId = nw.TileId, FaelligAbUs = Regeln.NachwachsFaellig(ctx.Rng, jetzt) });
            else
                ctx.Db.Nachwuchs.TileId.Delete(nw.TileId);
        }
        foreach (var (mapId, liste) in proKarte) TerrainCachePatchen(ctx, mapId, null, liste);
        return faellig.Count;
    }

    // Kahlgefressene Erde, deren Erholungszeit um ist, wird wieder Gras (ohne Kräuter, die wachsen danach normal
    // nach) und bleibt geschont (Schonung), bis es einmal voll ist. Hat der Editor die Kachel inzwischen
    // umgestaltet, verfällt der Eintrag nur. Rückgabe: Zahl der fälligen Zeilen (für die Messpunkte).
    private static int BodenErholen(ReducerContext ctx, long jetzt, Dictionary<uint, long> pausiert)
    {
        var faellig = new List<Erholung>(ctx.Db.Erholung.FaelligAbUs.Filter(new Bound<long>(long.MinValue, jetzt)));
        if (faellig.Count == 0) return 0;

        var welt = new StdbWelt(ctx);
        var proKarte = new Dictionary<uint, List<(int Idx, byte Boden)>>();
        foreach (var e in faellig)
        {
            if (pausiert.TryGetValue(KarteVonKachel(e.TileId), out long seit))
            {
                // Während der Pause angelegt (z. B. Editor): parken wie beim Pausieren der Karte.
                ctx.Db.Erholung.TileId.Update(new Erholung { TileId = e.TileId, FaelligAbUs = Parken(e.FaelligAbUs, seit) });
                continue;
            }
            ctx.Db.Erholung.TileId.Delete(e.TileId);
            var tile = ctx.Db.WorldTile.TileId.Find(e.TileId);
            if (tile == null || tile.Value.Boden != (byte)Boden.Erde) continue;
            var t = tile.Value;
            t.Boden = (byte)Boden.Gras;
            ctx.Db.WorldTile.TileId.Update(t);
            Futter.NachwachsenPlanen(welt, ctx.Rng, e.TileId, jetzt);
            if (ctx.Db.Schonung.TileId.Find(e.TileId) == null) ctx.Db.Schonung.Insert(new Schonung { TileId = e.TileId });
            if (!proKarte.TryGetValue(t.MapId, out var liste)) proKarte[t.MapId] = liste = new();
            liste.Add((t.X + t.Y * WELT_BREITE, t.Boden));
        }
        foreach (var (mapId, liste) in proKarte) BodenCachePatchen(ctx, mapId, liste);
        return faellig.Count;
    }
}
