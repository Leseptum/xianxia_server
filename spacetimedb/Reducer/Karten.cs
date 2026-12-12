// Karten: Init (Standardkarte aus dem Kartengenerator), Editor-Karten aus der Vorschau speichern, löschen,
// als Standard setzen, leeren. Neue Karten starten ohne NPCs (Nutzerentscheidung 10.12.2026).
public static partial class Module
{
    [SpacetimeDB.Reducer(ReducerKind.Init)]
    public static void Init(ReducerContext ctx)
    {
        if (ctx.Db.WorldMeta.Iter().Any())
        {
            Log.Info("Welt(en) bereits vorhanden – überspringe.");
            return;
        }

        var p = Kartengenerator.StandardParameter();
        Log.Info($"Starte Weltgenerierung {WELT_BREITE}x{WELT_HOEHE} mit Seed {p.Seed}...");
        var (kacheln, hoehen) = Kartengenerator.KarteGenerieren(p, WELT_BREITE, WELT_HOEHE);
        Log.Info($"Standardkarte generiert, Prüfsumme {Kartengenerator.KachelPruefsumme(kacheln):x8}");
        var meta = KarteAnlegen(ctx, "Standardwelt", p, kacheln, hoehen);
        ctx.Db.StandardMap.Insert(new StandardMap { Id = 0, MapId = meta.MapId });
        NpcTimerAnlegen(ctx);
        Log.Info("Weltgenerierung abgeschlossen!");
    }

    // Editor: legt eine Karte aus der Editor-Vorschau an. Der Editor generiert mit
    // web_client/src/kartengenerator.ts und schickt die fertigen Kacheln (Kartengenerator.BYTES_PRO_KACHEL pro
    // Kachel, Index x + y*Breite: Biom, Kräuter, Spirit Stones, Holz, Erz) - gespeichert wird
    // also genau, was die Vorschau gezeigt hat. Die Parameter landen nur zur Dokumentation (und
    // zum erneuten Laden in die Vorschau) in WorldMeta. Dauert Sekunden (65.536 Inserts + NPCs).
    [SpacetimeDB.Reducer]
    public static void KarteSpeichern(ReducerContext ctx, string name, KartenParameter parameter, byte[] kacheln)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        name = name.Trim();
        if (name.Length == 0 || name.Length > 64) throw new Exception("Kartenname muss 1-64 Zeichen haben.");
        if (kacheln.Length != WELT_BREITE * WELT_HOEHE * Kartengenerator.BYTES_PRO_KACHEL)
            throw new Exception($"Kacheldaten müssen {WELT_BREITE * WELT_HOEHE * Kartengenerator.BYTES_PRO_KACHEL} Bytes haben, nicht {kacheln.Length}.");
        for (int o = 0; o < kacheln.Length; o += Kartengenerator.BYTES_PRO_KACHEL)
            if (kacheln[o] > BIOM_MAX) throw new Exception($"Ungültiges Biom {kacheln[o]} an Kachel {o / Kartengenerator.BYTES_PRO_KACHEL}.");

        var meta = KarteAnlegen(ctx, name, GeneratorParameterVon(parameter), kacheln, null);
        Log.Info($"Neue Karte gespeichert: {name} (#{meta.MapId}), Prüfsumme {Kartengenerator.KachelPruefsumme(kacheln):x8}");
    }

    // WorldMeta + alle WorldTiles, ohne NPCs. hoehen (normierte Höhe) nur, wenn der Server
    // selbst generiert hat - sonst bleibt NoiseWert 0 (wird nirgends gelesen).
    private static WorldMeta KarteAnlegen(ReducerContext ctx, string name, GeneratorParameter p, byte[] kacheln, double[]? hoehen)
    {
        var meta = ctx.Db.WorldMeta.Insert(new WorldMeta
        {
            MapId            = 0, // AutoInc
            Name             = name,
            Generiert        = false,
            Seed             = p.Seed,
            Breite           = WELT_BREITE,
            Hoehe            = WELT_HOEHE,
            WasserAnteil     = (float)p.WasserAnteil,
            Skala            = (float)p.Skala,
            Oktaven          = p.Oktaven,
            Persistenz       = p.Persistenz,
            InselFalloff     = p.InselFalloff,
            Feuchtigkeit     = p.Feuchtigkeit,
            Fluesse          = p.Fluesse,
            GeneratorVersion = GENERATOR_VERSION,
        });
        uint mapId = meta.MapId;
        for (int y = 0; y < WELT_HOEHE; y++)
        for (int x = 0; x < WELT_BREITE; x++)
        {
            int i = x + y * WELT_BREITE;
            int o = i * Kartengenerator.BYTES_PRO_KACHEL;
            ctx.Db.WorldTile.Insert(new WorldTile
            {
                TileId        = KachelId(mapId, x, y),
                MapId         = mapId,
                X             = (short)x,
                Y             = (short)y,
                BiomTyp       = kacheln[o],
                Boden         = BodenFuerBiom(kacheln[o]),
                NoiseWert     = hoehen == null ? 0f : (float)hoehen[i],
                KraeuterMenge = kacheln[o + 1],
                SpiritStones  = kacheln[o + 2],
                Holz          = kacheln[o + 3],
                Erz           = kacheln[o + 4],
            });
        }
        // Keine NPCs: eine neue Karte startet leer, Tiere setzt der Editor (Benutzerentscheidung 10.12.2026).
        meta.Generiert = true;
        ctx.Db.WorldMeta.MapId.Update(meta);
        return meta;
    }

    // Editor: löscht eine Karte vollständig - Gelände, NPCs (wie KarteLeeren), Nachwachs-/Erholungs-/Schonungs-Einträge, Ökoverlauf und WorldMeta.
    // Die Standardkarte ist geschützt. Spieler auf der Karte ziehen an den Spawnpunkt der
    // Standardkarte um (Zeilen bleiben, wie beim Logout).
    [SpacetimeDB.Reducer]
    public static void KarteLoeschen(ReducerContext ctx, uint mapId)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        var meta = ctx.Db.WorldMeta.MapId.Find(mapId);
        if (meta == null) throw new Exception($"Karte #{mapId} gibt es nicht.");
        uint standard = ctx.Db.StandardMap.Id.Find(0)?.MapId ?? 0;
        if (mapId == standard) throw new Exception("Die Standardkarte kann nicht gelöscht werden.");

        int npcs = KarteLeerenIntern(ctx, mapId);

        var (sx, sy) = SpawnPunkt(ctx, standard);
        var spieler = new List<Player>();
        foreach (var pl in ctx.Db.Player.MapId.Filter(mapId)) spieler.Add(pl);
        foreach (var pl in spieler)
        {
            var neu = pl;
            neu.MapId = standard;
            neu.PosX = sx;
            neu.PosY = sy;
            ctx.Db.Player.PlayerId.Update(neu);
        }

        var kacheln = new List<ulong>();
        foreach (var t in ctx.Db.WorldTile.MapId.Filter(mapId)) kacheln.Add(t.TileId);
        foreach (var id in kacheln) ctx.Db.WorldTile.TileId.Delete(id);

        // Diese Tabellen hängen nur über den gefalteten TileId-Schlüssel (MapId << 32) an der Karte.
        var weg = new List<ulong>();
        foreach (var r in ctx.Db.Nachwuchs.Iter()) if (KarteVonKachel(r.TileId) == mapId) weg.Add(r.TileId);
        foreach (var id in weg) ctx.Db.Nachwuchs.TileId.Delete(id);
        weg.Clear();
        foreach (var r in ctx.Db.Erholung.Iter()) if (KarteVonKachel(r.TileId) == mapId) weg.Add(r.TileId);
        foreach (var id in weg) ctx.Db.Erholung.TileId.Delete(id);
        weg.Clear();
        foreach (var r in ctx.Db.Schonung.Iter()) if (KarteVonKachel(r.TileId) == mapId) weg.Add(r.TileId);
        foreach (var id in weg) ctx.Db.Schonung.TileId.Delete(id);

        var verlauf = new List<ulong>();
        foreach (var v in ctx.Db.OekoVerlauf.MapId.Filter(mapId)) verlauf.Add(v.Id);
        foreach (var id in verlauf) ctx.Db.OekoVerlauf.Id.Delete(id);

        ctx.Db.TerrainStand.MapId.Delete(mapId);
        ctx.Db.WorldMeta.MapId.Delete(mapId);
        KartenSpeicherVergessen(mapId);
        Log.Info($"Karte {mapId} ({meta.Value.Name}) gelöscht: {kacheln.Count} Kacheln, {npcs} NPCs, " +
                 $"{spieler.Count} Spieler zur Standardkarte.");
    }

    [SpacetimeDB.Reducer]
    public static void KarteAlsStandardSetzen(ReducerContext ctx, uint mapId)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        ctx.Db.StandardMap.Id.Update(new StandardMap { Id = 0, MapId = mapId });
    }

    // Editor: entfernt alle NPCs einer Karte samt Beobachtungszeilen. Spieler und Gelände bleiben.
    [SpacetimeDB.Reducer]
    public static void KarteLeeren(ReducerContext ctx, uint mapId)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        int npcs = KarteLeerenIntern(ctx, mapId);
        Log.Info($"Karte {mapId}: Editor leert die Karte ({npcs} NPCs entfernt).");
    }

    private static int KarteLeerenIntern(ReducerContext ctx, uint mapId)
    {
        var npcs = new List<ulong>();
        foreach (var n in ctx.Db.Npc.MapId.Filter(mapId)) npcs.Add(n.NpcId);
        var welt = new StdbWelt(ctx);
        foreach (var id in npcs) NpcLeben.NpcEntfernen(welt, SIM, id);
        BaueAufloesen(ctx, mapId); // ohne Tiere zerfallen alle Baue sofort
        LehenAufloesen(ctx, mapId);

        var einblicke = new List<Identity>();
        foreach (var e in ctx.Db.NpcEinblick.Iter()) if (e.MapId == mapId) einblicke.Add(e.Beobachter);
        foreach (var id in einblicke) ctx.Db.NpcEinblick.Beobachter.Delete(id);
        return npcs.Count;
    }
}
