// Terrain-Cache (Boden, Kräuter, Spirit Stones je Kachel) für die NPC-Ticks.
public static partial class Module
{
    // Begehbarkeit ist der teuerste Teil der NPC-Ticks: ein WorldTile-Find pro Nachbarfeld
    // kostet im WASM-Interpreter viel (Lasttest: ~15.000 Finds/Tick bei 3.700 NPCs). Der Cache
    // hält Boden und Kräuter einer Karte als byte[] im Modulspeicher. Er wird nie direkt verändert,
    // sondern bei abweichender TerrainStand-Version komplett aus der DB neu geladen - dadurch
    // bleibt er auch bei zurückgerollten Transaktionen oder mehreren Modulinstanzen korrekt.

    // Boden und Kräutermenge je Kachel (x + y*WELT_BREITE). Die Arrays eines Eintrags werden nie
    // verändert: Änderungen erzeugen Kopien unter einer neuen Version (TerrainCachePatchen).
    private sealed class TerrainCacheEintrag
    {
        public ulong  Version;
        public byte[] Boeden = Array.Empty<byte>();
        public byte[] Kraeuter = Array.Empty<byte>();
        public byte[] Steine = Array.Empty<byte>(); // Spirit Stones - Editor (Version erhöhen) und Magier (TerrainCachePatchen)
    }
    private static readonly Dictionary<uint, TerrainCacheEintrag> TERRAIN_CACHE = new();

    // KarteLoeschen: Modulspeicher einer gelöschten Karte freigeben (MapIds werden nie wiederverwendet).
    private static void KartenSpeicherVergessen(uint mapId)
    {
        TERRAIN_CACHE.Remove(mapId);
        SIM.KarteVergessen(mapId);
    }

    private static TerrainCacheEintrag TerrainCache(ReducerContext ctx, uint mapId)
    {
        ulong version = ctx.Db.TerrainStand.MapId.Find(mapId)?.Version ?? 0;
        if (TERRAIN_CACHE.TryGetValue(mapId, out var e) && e.Version == version) return e;

        var boeden = new byte[WELT_BREITE * WELT_HOEHE];
        var kraeuter = new byte[WELT_BREITE * WELT_HOEHE];
        var steine = new byte[WELT_BREITE * WELT_HOEHE];
        Array.Fill(boeden, BODEN_UNBEKANNT);
        foreach (var t in ctx.Db.WorldTile.MapId.Filter(mapId))
            if (t.X >= 0 && t.X < WELT_BREITE && t.Y >= 0 && t.Y < WELT_HOEHE)
            {
                boeden[t.X + t.Y * WELT_BREITE] = t.Boden;
                kraeuter[t.X + t.Y * WELT_BREITE] = t.KraeuterMenge;
                steine[t.X + t.Y * WELT_BREITE] = t.SpiritStones;
            }
        e = new TerrainCacheEintrag { Version = version, Boeden = boeden, Kraeuter = kraeuter, Steine = steine };
        TERRAIN_CACHE[mapId] = e;
        return e;
    }

    private static byte[] BodenKarte(ReducerContext ctx, uint mapId) => TerrainCache(ctx, mapId).Boeden;

    private static ulong TerrainVersionErhoehen(ReducerContext ctx, uint mapId)
    {
        var stand = ctx.Db.TerrainStand.MapId.Find(mapId);
        ulong neu = (stand?.Version ?? 0) + 1;
        if (stand == null) ctx.Db.TerrainStand.Insert(new TerrainStand { MapId = mapId, Version = neu });
        else ctx.Db.TerrainStand.MapId.Update(new TerrainStand { MapId = mapId, Version = neu });
        return neu;
    }

    // Einmal pro Tick: Terrain-Version erhöhen und den Cache als geänderte Kopie unter der neuen
    // Version ablegen, statt 65.536 Kacheln neu zu laden. Rollt die Transaktion zurück, passt
    // die Version nicht mehr und der nächste Tick lädt komplett neu.
    private static void TerrainAenderungenSpeichern(ReducerContext ctx, KartenZustand k) =>
        TerrainCachePatchen(ctx, k.MapId, k.BodenAenderungen, k.KraeuterAenderungen, k.SteineAenderungen);

    private static void BodenCachePatchen(ReducerContext ctx, uint mapId, List<(int Idx, byte Boden)> aenderungen) =>
        TerrainCachePatchen(ctx, mapId, aenderungen, null);

    // Die WorldTile-Zeilen sind schon geschrieben: Version erhöhen, Cache-Kopie patchen (nur das
    // geänderte Array wird kopiert). Jede Biom- oder Kräuteränderung muss hier oder über
    // TerrainVersionErhoehen laufen, sonst sehen die NPC-Ticks veraltetes Gelände.
    private static void TerrainCachePatchen(ReducerContext ctx, uint mapId,
        List<(int Idx, byte Boden)>? bodenAenderungen, List<(int Idx, byte Menge)>? kraeuterAenderungen,
        List<(int Idx, byte Menge)>? steineAenderungen = null)
    {
        bool bodenNeu = bodenAenderungen != null && bodenAenderungen.Count > 0;
        bool kraeuterNeu = kraeuterAenderungen != null && kraeuterAenderungen.Count > 0;
        bool steineNeu = steineAenderungen != null && steineAenderungen.Count > 0;
        if (!bodenNeu && !kraeuterNeu && !steineNeu) return;
        ulong version = TerrainVersionErhoehen(ctx, mapId);
        if (!TERRAIN_CACHE.TryGetValue(mapId, out var e) || e.Version != version - 1) return; // sonst lädt TerrainCache neu
        var boeden = e.Boeden;
        if (bodenNeu)
        {
            boeden = (byte[])boeden.Clone();
            foreach (var (idx, boden) in bodenAenderungen!) boeden[idx] = boden;
        }
        var kraeuter = e.Kraeuter;
        if (kraeuterNeu)
        {
            kraeuter = (byte[])kraeuter.Clone();
            foreach (var (idx, menge) in kraeuterAenderungen!) kraeuter[idx] = menge;
        }
        var steine = e.Steine;
        if (steineNeu)
        {
            steine = (byte[])steine.Clone();
            foreach (var (idx, menge) in steineAenderungen!) steine[idx] = menge;
        }
        TERRAIN_CACHE[mapId] = new TerrainCacheEintrag { Version = version, Boeden = boeden, Kraeuter = kraeuter, Steine = steine };
    }
}
