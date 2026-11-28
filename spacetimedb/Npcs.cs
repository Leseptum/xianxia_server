using SpacetimeDB;
using System;
using System.Collections.Generic;

// NPC-Ökosystem: Tabellen, Verhaltensprofile, Spawn, die beiden Ticks und die NPC-bezogenen
// Reducer. Gleiche partielle Klasse wie Lib.cs - nur zur Übersicht in eine eigene Datei gelegt.
//
// Zwei Takte, damit eine Transaktion kurz bleibt (ein laufender Tick blockiert auch
// Spieler-Reducer):
//   NpcTick  (1 s): Wahrnehmen -> Fliehen / Jagen+Angreifen / Fressen / Annähern / Wandern.
//   OekoTick (5 s): Tod (Hunger/Alter), Fortpflanzung, Nachwachsen von Ressourcen.
//
// Interner Zustand (Hunger, Alter, Sprint, Cooldowns) liegt in der privaten Tabelle
// NpcZustand - deren Änderungen gehen an keinen Client. Zeiten werden als Zeitstempel
// (Mikrosekunden) gespeichert statt als Zähler, damit nur bei Ereignissen geschrieben wird,
// nicht in jedem Tick. Npc-Zeilen werden nur geschrieben, wenn sich Position oder HP ändern.
public static partial class Module
{
    // ---------------------------------------------------------------- Takt & Konstanten

    // TimeSpan.FromSeconds ist keine Compile-Time-Konstante, daher static readonly statt const.
    private static readonly TimeSpan NPC_TICK_INTERVALL  = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan OEKO_TICK_INTERVALL = TimeSpan.FromSeconds(5);
    private const long US_PRO_S = 1_000_000;

    private const ushort NPC_ANGRIFF_SCHADEN    = 15;   // Spieler -> NPC (Reducer Angreifen)
    private const int    NPC_ANGRIFF_REICHWEITE = 1;    // Tschebyschew, = 8 Nachbarfelder
    private const int    NPC_MAX_PRO_KARTE      = 1500; // harte Obergrenze, unabhängig von MaxProKarte je Art
    private const int    PARTNER_RADIUS         = 3;
    private const int    FUTTER_SUCHRADIUS      = 3;
    private const long   NACHWACHS_S            = 120;  // pro Ressourceneinheit und Kachel
    private const float  REPRO_CHANCE           = 0.5f; // pro OekoTick, wenn alle Bedingungen erfüllt sind
    private const float  ALTERSTOD_CHANCE       = 0.2f; // pro OekoTick ab Erreichen der Lebensdauer
    private const float  ERWACHSEN_ANTEIL       = 0.1f; // Anteil der Lebensdauer bis zur Fortpflanzungsfähigkeit
    private const int    RASTER_ZELLE           = 8;    // Kantenlänge einer Rasterzelle in Kacheln
    private const int    GRUPPEN_RADIUS         = 4;    // weiter weg vom Gruppenmittelpunkt -> zurück zur Gruppe; auch Radius fürs Teilen der Beute
    private const int    ALARM_RADIUS           = 8;    // so weit reagieren Gruppenmitglieder auf einen Angreifer
    private const long   ALARM_S                = 15;   // so lange bleibt ein Angreifer "Feind" der Gruppe
    private const ushort SPIELER_HP_REGEN       = 2;    // pro OekoTick (5 s)
    // Stoffwechsel nach Körpermasse M (kg, fiktiv pro Art) - siehe MitStoffwechsel:
    //   Hungrig nach   HUNGER_BASIS_S * M^0.25  (Kleiber: Umsatz ~ M^0.75, pro kg ~ M^-0.25)
    //   Verhungert nach FASTEN_BASIS_S * M^0.44 (Fastenausdauer, Lindstedt & Boyce 1985)
    private const double HUNGER_BASIS_S         = 40;
    private const double FASTEN_BASIS_S         = 240;
    // Räuber-Beute-Gleichgewicht (Lotka-Volterra mit Tragfähigkeit): Jäger halten sich nur, wenn
    // genug Beute da ist - Fleischfresser pflanzen sich nur fort, solange pro Jäger mindestens
    // so viele Beutetiere auf der Karte leben (alle Fleischfresser mit gemeinsamer Beute zählen).
    private const int    BEUTE_PRO_JAEGER       = 4;  // 6 war bei 700 Hasen zu streng: Wölfe kamen nie zur Fortpflanzung
    private const int    STREIFZUG_MIN          = 12;   // hungrige NPCs ohne Futter in Sicht ziehen so weit los ...
    private const int    STREIFZUG_MAX          = 24;   // ... höchstens so weit

    private static readonly ushort[] TIERE_HP      = { 20, 40, 70 };   // Hase, Wolf, Tiger
    private static readonly ushort[] MENSCHEN_HP   = { 50, 60, 80 };   // Wanderer, Einsiedler, Raeuber
    private static readonly ushort[] FABELWESEN_HP = { 90, 70, 130 };  // Fuchsgeist, KranichFee, Berggeist

    // Indiziert nach Biom-Byte. Wasser/Berg immer 0 (unbegehbar). Schnee vorerst ebenfalls 0
    // (Tuning-Entscheidung, keine Begehbarkeitsregel).
    private static readonly float[] NPC_SPAWN_CHANCE = { 0f, 0.004f, 0.006f, 0.01f, 0f, 0f };

    // Pro Biom Gewichte [Tiere, Menschen, Fabelwesen] (werden in KategorieWuerfeln normalisiert).
    private static readonly float[][] NPC_KATEGORIE_GEWICHTE = {
        new float[] { 0f,   0f,   0f   }, // Wasser (ungenutzt)
        new float[] { 0.30f,0.50f,0.20f}, // Strand
        new float[] { 0.40f,0.50f,0.10f}, // Ebene
        new float[] { 0.60f,0.10f,0.30f}, // Wald
        new float[] { 0f,   0f,   0f   }, // Berg (ungenutzt)
        new float[] { 0.20f,0.10f,0.70f}, // Schnee
    };

    // Obergrenzen fürs Nachwachsen, nach Biom-Byte - entsprechen den Maxima aus RessourceMenge
    // (Wald = Zielbiom, sonstiges Land = max/3).
    private static readonly byte[] KRAEUTER_MAX = { 0, 2, 2, 8, 2, 0 };
    private static readonly byte[] HOLZ_MAX     = { 0, 2, 2, 6, 2, 0 };

    // ---------------------------------------------------------------- Enums & Profile

    public enum NpcKategorie : byte
    {
        Tiere      = 0,
        Menschen   = 1,
        Fabelwesen = 2
    }

    // Flaches Roster, gruppiert nach Kategorie (0-2 Tiere, 3-5 Menschen, 6-8 Fabelwesen) -
    // die Reihenfolge ist wichtig für ArtWuerfeln/HpFuerArt, nicht ohne Anpassung umsortieren.
    public enum NpcArt : byte
    {
        Hase        = 0,
        Wolf        = 1,
        Tiger       = 2,
        Wanderer    = 3,
        Einsiedler  = 4,
        Raeuber     = 5,
        Fuchsgeist  = 6,
        KranichFee  = 7,
        Berggeist   = 8
    }
    private const int NPC_ARTEN = 9;

    private enum Ernaehrung : byte
    {
        Keine    = 0, // wird nie hungrig (z. B. Berggeist)
        Pflanzen = 1, // frisst Kräuter von Kacheln
        Fleisch  = 2, // jagt Beute (BeuteMaske)
        Alles    = 3  // jagt, wenn Beute in Sicht, sonst Kräuter
    }

    // Statisches Verhaltensprofil pro NpcArt - reine Balancing-Daten, NpcTick/OekoTick lesen
    // sie generisch für jeden NPC aus. Beute-/BedrohungMaske sind Bitmasken über NpcArt.
    // Alle Zeiten in Sekunden; Raten (WanderChance) gelten pro NpcTick (1 s).
    private struct NpcVerhalten
    {
        public bool       WandertBeiLeerlauf;
        public float      WanderChance;
        public byte       Wahrnehmungsradius;  // Tschebyschew-Distanz in Kacheln
        public ushort     BeuteMaske;          // wird gejagt, solange hungrig
        public ushort     BedrohungMaske;      // davor wird immer geflohen
        public bool       FliehtVorSpielern;
        public bool       NaehertSichSpielern; // nur Annäherung, kein Kampf
        public Ernaehrung Ernaehrung;
        public byte       SprintSchritte;      // Felder pro Tick beim Jagen/Fliehen (1 = kein Sprint); Jäger 3 > Beute 2, sonst holen sie nur in der Erschöpfungsphase der Beute auf. Max 3 (SNAP_DISTANCE im Client)
        public int        SprintDauerS;        // so lange hält der Sprint ...
        public int        ErholungS;           // ... danach so lange erschöpft (nur 1 Feld/Tick)
        public ushort     Schaden;             // pro Angriff auf andere NPCs
        public float      Masse;               // kg (fiktiv) - daraus HungrigNachS/VerhungertNachS (MitStoffwechsel)
        public float      SpawnGewicht;        // relative Häufigkeit innerhalb der Kategorie beim Spawn
        public int        HungrigNachS;        // ab dann wird aktiv Futter gesucht (berechnet)
        public int        VerhungertNachS;     // ab dann stirbt der NPC (berechnet, 0 = nie)
        public int        LebensdauerS;        // ab dann droht Alterstod (0 = unsterblich)
        public int        ReproCooldownS;
        public byte       Wurfgroesse;         // 0 = pflanzt sich nicht fort
        public int        MaxProKarte;
        public byte       GruppeMin, GruppeMax; // Rudel/Herde beim Spawn; 0/1 = Einzelgänger
        public bool       GreiftSpielerAn;     // hungrig: Spieler zählen als Beute; NaehertSichSpielern: greift bei Kontakt an
    }

    private static ushort Maske(params NpcArt[] arten)
    {
        ushort m = 0;
        foreach (var a in arten) m |= (ushort)(1 << (byte)a);
        return m;
    }

    // Indiziert direkt per (byte)NpcArt (0-8).
    private static readonly NpcVerhalten[] NPC_VERHALTEN = MitStoffwechsel(new NpcVerhalten[]
    {
        // Hase (0): schreckhafte Beute, vermehrt sich schnell.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.07f, Wahrnehmungsradius = 5,
            BeuteMaske = 0, BedrohungMaske = Maske(NpcArt.Wolf, NpcArt.Tiger, NpcArt.Fuchsgeist),
            FliehtVorSpielern = true, Ernaehrung = Ernaehrung.Pflanzen,
            SprintSchritte = 2, SprintDauerS = 4, ErholungS = 8, Schaden = 0,
            Masse = 2f, SpawnGewicht = 6f, LebensdauerS = 900,
            ReproCooldownS = 60, Wurfgroesse = 2, MaxProKarte = 700,
            GruppeMin = 3, GruppeMax = 5 },
        // Wolf (1): jagt Hasen, flieht vor Tiger und Berggeist.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.05f, Wahrnehmungsradius = 6,
            BeuteMaske = Maske(NpcArt.Hase), BedrohungMaske = Maske(NpcArt.Tiger, NpcArt.Berggeist),
            Ernaehrung = Ernaehrung.Fleisch,
            SprintSchritte = 3, SprintDauerS = 8, ErholungS = 10, Schaden = 20,
            Masse = 40f, SpawnGewicht = 2f, LebensdauerS = 1500,
            ReproCooldownS = 120, Wurfgroesse = 1, MaxProKarte = 80,
            GruppeMin = 3, GruppeMax = 4 },
        // Tiger (2): Spitzenprädator, fürchtet nichts.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.04f, Wahrnehmungsradius = 7,
            BeuteMaske = Maske(NpcArt.Hase, NpcArt.Wolf), BedrohungMaske = 0,
            Ernaehrung = Ernaehrung.Fleisch,
            SprintSchritte = 3, SprintDauerS = 6, ErholungS = 12, Schaden = 30,
            Masse = 200f, SpawnGewicht = 1f, LebensdauerS = 2400,
            ReproCooldownS = 400, Wurfgroesse = 1, MaxProKarte = 25,
            GreiftSpielerAn = true },
        // Wanderer (3): Allesfresser, flieht vor Raubtieren und Räubern.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.05f, Wahrnehmungsradius = 4,
            BeuteMaske = Maske(NpcArt.Hase), BedrohungMaske = Maske(NpcArt.Wolf, NpcArt.Tiger, NpcArt.Raeuber),
            Ernaehrung = Ernaehrung.Alles,
            SprintSchritte = 2, SprintDauerS = 3, ErholungS = 10, Schaden = 8,
            Masse = 60f, SpawnGewicht = 5f, LebensdauerS = 3600,
            ReproCooldownS = 300, Wurfgroesse = 1, MaxProKarte = 200,
            GruppeMin = 3, GruppeMax = 6 },
        // Einsiedler (4): bleibt an Ort, sammelt Kräuter, meidet Räuber und Besucher.
        new NpcVerhalten { WandertBeiLeerlauf = false, WanderChance = 0f, Wahrnehmungsradius = 3,
            BeuteMaske = 0, BedrohungMaske = Maske(NpcArt.Raeuber),
            FliehtVorSpielern = true, Ernaehrung = Ernaehrung.Pflanzen,
            SprintSchritte = 1, Schaden = 0,
            Masse = 60f, SpawnGewicht = 1f, LebensdauerS = 4000,
            ReproCooldownS = 600, Wurfgroesse = 1, MaxProKarte = 30 },
        // Raeuber (5): überfällt Menschen und jagt Hasen, pirscht sich an Spieler heran.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.07f, Wahrnehmungsradius = 6,
            BeuteMaske = Maske(NpcArt.Wanderer, NpcArt.Einsiedler, NpcArt.Hase), BedrohungMaske = Maske(NpcArt.Tiger),
            NaehertSichSpielern = true, Ernaehrung = Ernaehrung.Alles,
            SprintSchritte = 2, SprintDauerS = 5, ErholungS = 10, Schaden = 15,
            Masse = 70f, SpawnGewicht = 2f, LebensdauerS = 3000,
            ReproCooldownS = 400, Wurfgroesse = 1, MaxProKarte = 40,
            GruppeMin = 2, GruppeMax = 3,
            GreiftSpielerAn = true },
        // Fuchsgeist (6): Trickster, jagt Hasen, flieht vor Berggeist.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.06f, Wahrnehmungsradius = 5,
            BeuteMaske = Maske(NpcArt.Hase), BedrohungMaske = Maske(NpcArt.Berggeist),
            Ernaehrung = Ernaehrung.Fleisch,
            SprintSchritte = 3, SprintDauerS = 8, ErholungS = 8, Schaden = 20,
            Masse = 30f, SpawnGewicht = 1.5f, LebensdauerS = 6000,
            ReproCooldownS = 500, Wurfgroesse = 1, MaxProKarte = 40 },
        // KranichFee (7): scheu, flieht vor fast allem und vor Spielern.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.03f, Wahrnehmungsradius = 6,
            BeuteMaske = 0, BedrohungMaske = Maske(NpcArt.Wolf, NpcArt.Tiger, NpcArt.Raeuber, NpcArt.Fuchsgeist),
            FliehtVorSpielern = true, Ernaehrung = Ernaehrung.Pflanzen,
            SprintSchritte = 2, SprintDauerS = 6, ErholungS = 10, Schaden = 0,
            Masse = 10f, SpawnGewicht = 2f, LebensdauerS = 6000,
            ReproCooldownS = 500, Wurfgroesse = 1, MaxProKarte = 40,
            GruppeMin = 2, GruppeMax = 3 },
        // Berggeist (8): stoischer Wächter, braucht keine Nahrung, unsterblich, sehr selten Nachwuchs.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.02f, Wahrnehmungsradius = 4,
            BeuteMaske = 0, BedrohungMaske = 0, Ernaehrung = Ernaehrung.Keine,
            SprintSchritte = 1, Schaden = 0,
            Masse = 500f, SpawnGewicht = 1f, LebensdauerS = 0,
            ReproCooldownS = 1800, Wurfgroesse = 1, MaxProKarte = 15 },
    });

    // Hunger- und Fastenzeiten aus der Körpermasse statt handgesetzter Sekunden - so bleiben die
    // Arten untereinander stimmig: große Tiere fressen seltener und halten länger durch.
    private static NpcVerhalten[] MitStoffwechsel(NpcVerhalten[] profile)
    {
        for (int i = 0; i < profile.Length; i++)
        {
            if (profile[i].Ernaehrung == Ernaehrung.Keine) continue;
            double m = Math.Max(profile[i].Masse, 0.1);
            profile[i].HungrigNachS    = (int)Math.Round(HUNGER_BASIS_S * Math.Pow(m, 0.25));
            profile[i].VerhungertNachS = (int)Math.Round(FASTEN_BASIS_S * Math.Pow(m, 0.44));
        }
        return profile;
    }

    // ---------------------------------------------------------------- Tabellen

    [SpacetimeDB.Table(Accessor = "Npc", Public = true)]
    public partial struct Npc
    {
        [PrimaryKey] [AutoInc] public ulong NpcId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public byte   Kategorie;   // NpcKategorie
        public byte   Art;         // NpcArt
        public short  PosX;
        public short  PosY;
        public ushort Hp;
        public ushort HpMaximum;
        public ulong  SippeId;     // 0 = keiner Sippe zugehörig (Sippen: Menschen in Siedlungen)
    }

    // Nicht Public: interner Simulationszustand, eine Zeile pro Npc (gleiche NpcId). Alle
    // Zeiten in Mikrosekunden seit Unix-Epoche (ctx.Timestamp).
    [SpacetimeDB.Table(Accessor = "NpcZustand")]
    public partial struct NpcZustand
    {
        [PrimaryKey] public ulong NpcId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public long  GeburtUs;
        public long  LetzteMahlzeitUs;
        public long  LetzteFortpflanzungUs;
        public long  SprintSeitUs;     // Beginn des aktuellen Ausdauerfensters, 0 = voll erholt
        public ulong GruppeId;         // 0 = Einzelgänger; sonst NpcId des Gründers
        public ulong FeindNpcId;       // wer diesen NPC zuletzt angegriffen hat (0 = niemand) ...
        public ulong FeindSpielerId;   // ... bzw. welcher Spieler
        public long  FeindBisUs;       // so lange gilt der Angreifer als Feind (Alarm für die Gruppe)
        public byte  Aufgabe;          // Arbeits-Zustandsmaschine der Sippen, 0 = keine
        public short ZielX;
        public short ZielY;
    }

    // Nicht Public: Kacheln, deren Kräuter/Holz abgeerntet wurden, mit Fälligkeit des nächsten
    // Nachwachsens. Hält das Nachwachsen auf die tatsächlich betroffenen Kacheln beschränkt.
    [SpacetimeDB.Table(Accessor = "Nachwuchs")]
    public partial struct Nachwuchs
    {
        [PrimaryKey] public ulong TileId;
        public long FaelligAbUs;
    }

    // Nicht Public: Terrain-Version pro Karte, von EditTile bei jeder Biom-Änderung erhöht.
    // Der Biom-Cache (BiomKarte) lädt neu, sobald die Version nicht mehr passt.
    [SpacetimeDB.Table(Accessor = "TerrainStand")]
    public partial struct TerrainStand
    {
        [PrimaryKey] public uint MapId;
        public ulong Version;
    }

    // Scheduled-Table-Muster aus AGENTS.md. Kein Client abonniert die Timer-Tabellen.
    [SpacetimeDB.Table(Accessor = "NpcTickTimer", Scheduled = nameof(NpcTick),
        ScheduledAt = nameof(ScheduledAt), Public = true)]
    public partial struct NpcTickTimer
    {
        [PrimaryKey] [AutoInc] public ulong ScheduledId;
        public ScheduleAt ScheduledAt;
    }

    [SpacetimeDB.Table(Accessor = "OekoTickTimer", Scheduled = nameof(OekoTick),
        ScheduledAt = nameof(ScheduledAt), Public = true)]
    public partial struct OekoTickTimer
    {
        [PrimaryKey] [AutoInc] public ulong ScheduledId;
        public ScheduleAt ScheduledAt;
    }

    // ---------------------------------------------------------------- Timer

    // Von Init aufgerufen; legt fehlende Timer an.
    private static void NpcTimerAnlegen(ReducerContext ctx)
    {
        if (!ctx.Db.NpcTickTimer.Iter().Any())
            ctx.Db.NpcTickTimer.Insert(new NpcTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(NPC_TICK_INTERVALL) });
        if (!ctx.Db.OekoTickTimer.Iter().Any())
            ctx.Db.OekoTickTimer.Insert(new OekoTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(OEKO_TICK_INTERVALL) });
    }

    // Init läuft auf einer bestehenden DB nicht erneut - daher gleicht der NpcTick selbst ab:
    // stimmt das Intervall seiner Timer-Zeile nicht mehr mit NPC_TICK_INTERVALL überein, wird
    // die Zeile ersetzt; fehlt der OekoTickTimer, wird er angelegt. So wirkt eine geänderte
    // Konstante auch ohne destruktiven Republish.
    private static void TimerAbgleichen(ReducerContext ctx, NpcTickTimer timer)
    {
        long sollUs = (long)(NPC_TICK_INTERVALL.TotalMilliseconds * 1000);
        if (timer.ScheduledAt is ScheduleAt.Interval iv && iv.Interval_.Microseconds != sollUs)
        {
            ctx.Db.NpcTickTimer.ScheduledId.Delete(timer.ScheduledId);
            ctx.Db.NpcTickTimer.Insert(new NpcTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(NPC_TICK_INTERVALL) });
            Log.Info($"NpcTickTimer auf {NPC_TICK_INTERVALL.TotalSeconds}s umgestellt.");
        }
        if (!ctx.Db.OekoTickTimer.Iter().Any())
        {
            ctx.Db.OekoTickTimer.Insert(new OekoTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(OEKO_TICK_INTERVALL) });
            Log.Info("OekoTickTimer angelegt.");
        }
    }

    // ---------------------------------------------------------------- Biom-Cache

    // Begehbarkeit ist der teuerste Teil der NPC-Ticks: ein WorldTile-Find pro Nachbarfeld
    // kostet im WASM-Interpreter viel (Lasttest: ~15.000 Finds/Tick bei 3.700 NPCs). Der Cache
    // hält die Biome einer Karte als byte[] im Modulspeicher. Er wird nie direkt verändert,
    // sondern bei abweichender TerrainStand-Version komplett aus der DB neu geladen - dadurch
    // bleibt er auch bei zurückgerollten Transaktionen oder mehreren Modulinstanzen korrekt.
    private const byte BIOM_UNBEKANNT = 255; // Kachel ohne Zeile: gilt wie in IstBegehbar als begehbar

    private sealed class BiomCacheEintrag
    {
        public ulong  Version;
        public byte[] Biome = Array.Empty<byte>();
    }
    private static readonly Dictionary<uint, BiomCacheEintrag> BIOM_CACHE = new();

    private static byte[] BiomKarte(ReducerContext ctx, uint mapId)
    {
        ulong version = ctx.Db.TerrainStand.MapId.Find(mapId)?.Version ?? 0;
        if (BIOM_CACHE.TryGetValue(mapId, out var e) && e.Version == version) return e.Biome;

        var biome = new byte[WELT_BREITE * WELT_HOEHE];
        Array.Fill(biome, BIOM_UNBEKANNT);
        foreach (var t in ctx.Db.WorldTile.MapId.Filter(mapId))
            if (t.X >= 0 && t.X < WELT_BREITE && t.Y >= 0 && t.Y < WELT_HOEHE)
                biome[t.X + t.Y * WELT_BREITE] = t.BiomTyp;
        BIOM_CACHE[mapId] = new BiomCacheEintrag { Version = version, Biome = biome };
        return biome;
    }

    private static void TerrainVersionErhoehen(ReducerContext ctx, uint mapId)
    {
        var stand = ctx.Db.TerrainStand.MapId.Find(mapId);
        if (stand == null) ctx.Db.TerrainStand.Insert(new TerrainStand { MapId = mapId, Version = 1 });
        else ctx.Db.TerrainStand.MapId.Update(new TerrainStand { MapId = mapId, Version = stand.Value.Version + 1 });
    }

    // Gleiche Regel wie IstBegehbar (BiomBegehbar + blockierende Gebäude), nur aus dem Cache
    // bzw. der Tick-lokalen Kopie, in der SippenLaden Gebäude als BIOM_GEBAEUDE markiert.
    private static bool Begehbar(byte[] biome, int x, int y)
    {
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return false;
        byte b = biome[x + y * WELT_BREITE];
        return b == BIOM_UNBEKANNT || (b != BIOM_GEBAEUDE && BiomBegehbar(b));
    }

    // ---------------------------------------------------------------- Kartenzustand & Raster

    // Räumliches Raster über die NPC-Indizes einer Karte: Nachbarschaftssuchen fragen nur die
    // Zellen im Suchradius ab statt alle NPCs (O(N·k) statt O(N²)).
    private sealed class NpcRaster
    {
        private const int ZX = WELT_BREITE / RASTER_ZELLE, ZY = WELT_HOEHE / RASTER_ZELLE;
        private readonly List<int>?[] zellen = new List<int>?[ZX * ZY];

        public static int Zx(int x) => Math.Clamp(x / RASTER_ZELLE, 0, ZX - 1);
        public static int Zy(int y) => Math.Clamp(y / RASTER_ZELLE, 0, ZY - 1);
        public List<int>? Zelle(int cx, int cy) => zellen[cx + cy * ZX];

        public void Hinzufuegen(int i, int x, int y) => (zellen[Zx(x) + Zy(y) * ZX] ??= new List<int>()).Add(i);
        public void Entfernen(int i, int x, int y) => zellen[Zx(x) + Zy(y) * ZX]?.Remove(i);

        public void Verschieben(int i, int ax, int ay, int nx, int ny)
        {
            int a = Zx(ax) + Zy(ay) * ZX, b = Zx(nx) + Zy(ny) * ZX;
            if (a == b) return;
            zellen[a]?.Remove(i);
            (zellen[b] ??= new List<int>()).Add(i);
        }

        // Alle Indizes in Zellen, die das Quadrat (x±r, y±r) berühren - Aufrufer filtert exakt.
        // Bequem, aber im Interpreter teuer - heiße Pfade (NaechstesZiel) iterieren Zelle() direkt.
        public IEnumerable<int> Umgebung(int x, int y, int r)
        {
            for (int cy = Zy(y - r); cy <= Zy(y + r); cy++)
            for (int cx = Zx(x - r); cx <= Zx(x + r); cx++)
            {
                var zelle = zellen[cx + cy * ZX];
                if (zelle == null) continue;
                foreach (var i in zelle) yield return i;
            }
        }
    }

    // Momentaufnahme einer Karte für einen Tick. Npc/NpcZustand-Zeilen werden in den Arrays
    // verändert und am Ende einmal pro geänderter Zeile zurückgeschrieben (ZustandSpeichern).
    private sealed class KartenZustand
    {
        public uint         MapId;
        public byte[]       Biome = Array.Empty<byte>(); // aus BiomKarte (Cache)
        public Npc[]        Npcs = Array.Empty<Npc>();
        public NpcZustand[] Zustand = Array.Empty<NpcZustand>();
        public bool[]       Tot = Array.Empty<bool>();
        public bool[]       NpcGeaendert = Array.Empty<bool>();
        public bool[]       ZustandGeaendert = Array.Empty<bool>();
        public bool[]       ZustandNeu = Array.Empty<bool>();
        // Nur für den Editor-Einblick (Einblick.cs): Entscheidung und Laufziel dieses Ticks.
        public byte[]       Aktionen = Array.Empty<byte>();
        public bool[]       AktZielGesetzt = Array.Empty<bool>();
        public short[]      AktZielX = Array.Empty<short>();
        public short[]      AktZielY = Array.Empty<short>();
        public List<Player> Spieler = new();
        public NpcRaster    Raster = new();
        public int[]        ArtAnzahl = new int[NPC_ARTEN];
        public int          Lebend;
        public Dictionary<ulong, int>    IndexVonId = new();
        public Dictionary<ulong, Gruppe> Gruppen = new();
        // Sippen.cs
        public Dictionary<ulong, Sippe>        Sippen = new();
        public Dictionary<ulong, SiedlungInfo> Siedlungen = new();
        public Dictionary<int, Gebaeude>       Gebaeude = new();   // Schlüssel x + y*WELT_BREITE
        public Dictionary<ulong, int>          SippenMitglieder = new();
        public Dictionary<(ulong Spieler, ulong Sippe), int> Ruf = new();
    }

    // Pro Tick aus den Mitgliedern berechnet: Mittelpunkt (Zusammenhalt) und Alarm (Verteidigung).
    private sealed class Gruppe
    {
        public int   Anzahl;
        public long  SummeX, SummeY;
        public ulong FeindNpcId, FeindSpielerId;
        public long  FeindBisUs;
        public int MitteX => (int)(SummeX / Anzahl);
        public int MitteY => (int)(SummeY / Anzahl);
    }

    private static KartenZustand? KarteLaden(ReducerContext ctx, uint mapId, long jetzt)
    {
        var npcs = new List<Npc>(ctx.Db.Npc.MapId.Filter(mapId));
        if (npcs.Count == 0) return null;

        var zustaende = new Dictionary<ulong, NpcZustand>();
        foreach (var z in ctx.Db.NpcZustand.MapId.Filter(mapId)) zustaende[z.NpcId] = z;

        int n = npcs.Count;
        var k = new KartenZustand
        {
            MapId            = mapId,
            Biome            = BiomKarte(ctx, mapId),
            Npcs             = npcs.ToArray(),
            Zustand          = new NpcZustand[n],
            Tot              = new bool[n],
            NpcGeaendert     = new bool[n],
            ZustandGeaendert = new bool[n],
            ZustandNeu       = new bool[n],
            Aktionen         = new byte[n],
            AktZielGesetzt   = new bool[n],
            AktZielX         = new short[n],
            AktZielY         = new short[n],
            Spieler          = OnlineSpieler(ctx, mapId),
            Lebend           = n,
        };
        for (int i = 0; i < n; i++)
        {
            var npc = k.Npcs[i];
            if (zustaende.TryGetValue(npc.NpcId, out var z))
            {
                k.Zustand[i] = z;
            }
            else
            {
                // NPC ohne Zustand (z. B. aus einer DB von vor der Ökologie): mit verteiltem
                // Alter/Hunger nachrüsten, damit nicht alle gleichzeitig hungern oder sterben.
                k.Zustand[i] = ZustandInitial(ctx, npc.NpcId, mapId, npc.Art, jetzt, verteilt: true);
                k.ZustandNeu[i] = true;
            }
            k.Raster.Hinzufuegen(i, npc.PosX, npc.PosY);
            k.IndexVonId[npc.NpcId] = i;
            if (npc.Art < NPC_ARTEN) k.ArtAnzahl[npc.Art]++;

            var zi = k.Zustand[i];
            if (zi.GruppeId != 0)
            {
                if (!k.Gruppen.TryGetValue(zi.GruppeId, out var g)) k.Gruppen[zi.GruppeId] = g = new Gruppe();
                g.Anzahl++;
                g.SummeX += npc.PosX;
                g.SummeY += npc.PosY;
                if (zi.FeindBisUs > jetzt && zi.FeindBisUs > g.FeindBisUs)
                {
                    g.FeindBisUs = zi.FeindBisUs;
                    g.FeindNpcId = zi.FeindNpcId;
                    g.FeindSpielerId = zi.FeindSpielerId;
                }
            }
        }
        SippenLaden(ctx, k);
        RufLaden(ctx, k);
        return k;
    }

    private static List<Player> OnlineSpieler(ReducerContext ctx, uint mapId)
    {
        var liste = new List<Player>();
        foreach (var sp in ctx.Db.Player.MapId.Filter(mapId))
            if (sp.Online) liste.Add(sp);
        return liste;
    }

    private static void ZustandSpeichern(ReducerContext ctx, KartenZustand k)
    {
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i]) continue;
            if (k.NpcGeaendert[i]) ctx.Db.Npc.NpcId.Update(k.Npcs[i]);
            if (k.ZustandNeu[i]) ctx.Db.NpcZustand.Insert(k.Zustand[i]);
            else if (k.ZustandGeaendert[i]) ctx.Db.NpcZustand.NpcId.Update(k.Zustand[i]);
        }
        SiedlungenSpeichern(ctx, k);
    }

    private static NpcZustand ZustandInitial(ReducerContext ctx, ulong npcId, uint mapId, byte art, long jetzt, bool verteilt,
        ulong gruppeId = 0)
    {
        var p = NPC_VERHALTEN[art];
        long alterUs   = verteilt && p.LebensdauerS > 0 ? (long)(ctx.Rng.NextDouble() * p.LebensdauerS * 0.5 * US_PRO_S) : 0;
        long hungerUs  = verteilt && p.HungrigNachS > 0 ? (long)(ctx.Rng.NextDouble() * p.HungrigNachS * US_PRO_S) : 0;
        return new NpcZustand
        {
            NpcId                 = npcId,
            MapId                 = mapId,
            GeburtUs              = jetzt - alterUs,
            LetzteMahlzeitUs      = jetzt - hungerUs,
            LetzteFortpflanzungUs = verteilt ? 0 : jetzt,
            SprintSeitUs          = 0,
            GruppeId              = gruppeId,
            FeindNpcId            = 0,
            FeindSpielerId        = 0,
            FeindBisUs            = 0,
            Aufgabe               = 0,
            ZielX                 = 0,
            ZielY                 = 0,
        };
    }

    private static int Cheb(int ax, int ay, int bx, int by) => Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by));

    private static bool IstHungrig(in NpcVerhalten p, in NpcZustand z, long jetzt) =>
        p.Ernaehrung != Ernaehrung.Keine && jetzt - z.LetzteMahlzeitUs > p.HungrigNachS * US_PRO_S;

    private static bool IstErwachsen(in NpcVerhalten p, in NpcZustand z, long jetzt)
    {
        long schwelle = p.LebensdauerS > 0 ? (long)(p.LebensdauerS * ERWACHSEN_ANTEIL) : 60;
        return jetzt - z.GeburtUs >= schwelle * US_PRO_S;
    }

    // ---------------------------------------------------------------- Einfügen / Entfernen

    // Einziger Weg, einen NPC anzulegen: Npc-Zeile + passende NpcZustand-Zeile.
    // gruendetGruppe: der NPC wird Gründer einer neuen Gruppe (GruppeId = eigene NpcId),
    // sonst tritt er der Gruppe gruppeId bei (0 = Einzelgänger).
    private static Npc NpcEinfuegen(ReducerContext ctx, uint mapId, byte kategorie, byte art, short x, short y,
        long jetzt, bool verteilt, ulong gruppeId = 0, bool gruendetGruppe = false, ulong sippeId = 0)
    {
        ushort hp = HpFuerArt(art);
        var npc = ctx.Db.Npc.Insert(new Npc
        {
            NpcId     = 0, // AutoInc
            MapId     = mapId,
            Kategorie = kategorie,
            Art       = art,
            PosX      = x,
            PosY      = y,
            Hp        = hp,
            HpMaximum = hp,
            SippeId   = sippeId
        });
        ctx.Db.NpcZustand.Insert(ZustandInitial(ctx, npc.NpcId, mapId, art, jetzt, verteilt,
            gruendetGruppe ? npc.NpcId : gruppeId));
        return npc;
    }

    // Einziger Weg, einen NPC zu löschen - räumt NpcZustand immer mit ab.
    private static void NpcEntfernen(ReducerContext ctx, ulong npcId)
    {
        ctx.Db.Npc.NpcId.Delete(npcId);
        ctx.Db.NpcZustand.NpcId.Delete(npcId);
    }

    // Innerhalb eines Ticks: Zeile sofort löschen und im Kartenzustand als tot markieren.
    private static void NpcSterben(ReducerContext ctx, KartenZustand k, int i)
    {
        if (k.Tot[i]) return;
        k.Tot[i] = true;
        k.Lebend--;
        var npc = k.Npcs[i];
        if (npc.Art < NPC_ARTEN) k.ArtAnzahl[npc.Art]--;
        k.Raster.Entfernen(i, npc.PosX, npc.PosY);
        NpcEntfernen(ctx, npc.NpcId);
    }

    // ---------------------------------------------------------------- Spawn

    private static void NpcsPlatzieren(ReducerContext ctx, uint mapId)
    {
        long jetzt = ctx.Timestamp.MicrosecondsSinceUnixEpoch;
        var biome = BiomKarte(ctx, mapId);
        var anzahl = new int[NPC_ARTEN]; // MaxProKarte gilt auch beim Spawn (vorher z. B. 96 Wölfe bei 80)
        foreach (var tile in ctx.Db.WorldTile.MapId.Filter(mapId))
        {
            if (tile.BiomTyp == (byte)Biom.Wasser || tile.BiomTyp == (byte)Biom.Berg) continue;

            float chance = NPC_SPAWN_CHANCE[tile.BiomTyp];
            if (chance <= 0f || ctx.Rng.NextDouble() >= chance) continue;

            var kategorie = KategorieWuerfeln(ctx, NPC_KATEGORIE_GEWICHTE[tile.BiomTyp]);
            byte art = ArtWuerfeln(ctx, kategorie);
            if (anzahl[art] >= NPC_VERHALTEN[art].MaxProKarte) continue;
            anzahl[art] += GruppeSpawnen(ctx, biome, mapId, art, tile.X, tile.Y, jetzt,
                NPC_VERHALTEN[art].MaxProKarte - anzahl[art]);
        }
    }

    // Einzelgänger oder - bei GruppeMax > 1 - ein Rudel/eine Herde um (x, y) herum, höchstens
    // maxAnzahl NPCs. Liefert die Zahl der angelegten NPCs.
    private static int GruppeSpawnen(ReducerContext ctx, byte[] biome, uint mapId, byte art, short x, short y, long jetzt,
        int maxAnzahl = int.MaxValue)
    {
        var p = NPC_VERHALTEN[art];
        byte kategorie = KategorieFuerArt(art);
        if (maxAnzahl <= 0) return 0;
        if (p.GruppeMax <= 1)
        {
            NpcEinfuegen(ctx, mapId, kategorie, art, x, y, jetzt, verteilt: true);
            return 1;
        }
        ulong sippeId = art == (byte)NpcArt.Wanderer ? SippeAnlegen(ctx, mapId).SippeId : 0;
        var gruender = NpcEinfuegen(ctx, mapId, kategorie, art, x, y, jetzt, verteilt: true, gruendetGruppe: true, sippeId: sippeId);
        int groesse = Math.Min(ctx.Rng.Next(p.GruppeMin, p.GruppeMax + 1), maxAnzahl);
        int angelegt = 1;
        short px = x, py = y;
        for (int m = 1; m < groesse; m++)
        {
            if (!ZufaelligerSchritt(ctx, biome, px, py, out short mx, out short my)) break;
            NpcEinfuegen(ctx, mapId, kategorie, art, mx, my, jetzt, verteilt: true, gruppeId: gruender.NpcId, sippeId: sippeId);
            angelegt++;
            px = mx; py = my;
        }
        return angelegt;
    }

    private static NpcKategorie KategorieWuerfeln(ReducerContext ctx, float[] gewichte)
    {
        float summe = gewichte[0] + gewichte[1] + gewichte[2];
        float r = (float)ctx.Rng.NextDouble() * summe;
        if (r < gewichte[0]) return NpcKategorie.Tiere;
        if (r < gewichte[0] + gewichte[1]) return NpcKategorie.Menschen;
        return NpcKategorie.Fabelwesen;
    }

    // Eine der 3 Arten der Kategorie, gewichtet nach SpawnGewicht (z. B. viel mehr Hasen als
    // Wölfe - gleichverteilt starteten Raubtiere weit über ihrer Nahrungsgrundlage).
    private static byte ArtWuerfeln(ReducerContext ctx, NpcKategorie kategorie)
    {
        byte erste = kategorie switch
        {
            NpcKategorie.Tiere    => (byte)NpcArt.Hase,
            NpcKategorie.Menschen => (byte)NpcArt.Wanderer,
            _                     => (byte)NpcArt.Fuchsgeist,
        };
        float summe = 0;
        for (int a = erste; a < erste + 3; a++) summe += NPC_VERHALTEN[a].SpawnGewicht;
        float r = (float)ctx.Rng.NextDouble() * summe;
        for (int a = erste; a < erste + 3; a++)
        {
            r -= NPC_VERHALTEN[a].SpawnGewicht;
            if (r < 0) return (byte)a;
        }
        return (byte)(erste + 2);
    }

    private static byte KategorieFuerArt(byte art) =>
        art <= (byte)NpcArt.Tiger ? (byte)NpcKategorie.Tiere
        : art <= (byte)NpcArt.Raeuber ? (byte)NpcKategorie.Menschen
        : (byte)NpcKategorie.Fabelwesen;

    private static ushort HpFuerArt(byte art)
    {
        if (art <= (byte)NpcArt.Tiger)   return TIERE_HP[art - (byte)NpcArt.Hase];
        if (art <= (byte)NpcArt.Raeuber) return MENSCHEN_HP[art - (byte)NpcArt.Wanderer];
        return FABELWESEN_HP[art - (byte)NpcArt.Fuchsgeist];
    }

    // ---------------------------------------------------------------- NpcTick (1 s)

    [SpacetimeDB.Reducer]
    public static void NpcTick(ReducerContext ctx, NpcTickTimer timer)
    {
        TimerAbgleichen(ctx, timer);
        long jetzt = ctx.Timestamp.MicrosecondsSinceUnixEpoch;

        // Etwa alle 30 s die Laufzeit messbar machen: Stopwatch liefert in WASM keine
        // brauchbaren Werte, aber der Host stempelt jede Logzeile mit echter Uhrzeit - die
        // Differenz zwischen "Start" und "Ende" ist die Tick-Dauer (scripts/tick_dauer.sh).
        bool messen = (jetzt / US_PRO_S) % 30 == 0;
        if (messen) Log.Info("NpcTick Start");
        int gesamt = 0;
        foreach (var map in ctx.Db.WorldMeta.Iter())
            gesamt += NpcsBewegen(ctx, map.MapId, jetzt);
        if (messen) Log.Info($"NpcTick Ende: {gesamt} NPCs");
    }

    private static int NpcsBewegen(ReducerContext ctx, uint mapId, long jetzt)
    {
        var k = KarteLaden(ctx, mapId, jetzt);
        if (k == null) return 0;
        for (int i = 0; i < k.Npcs.Length; i++)
            if (!k.Tot[i]) NpcHandeln(ctx, k, i, jetzt);
        VerhaltenZaehlen(k, jetzt);
        ZustandSpeichern(ctx, k);
        EinblickeSchreiben(ctx, k, jetzt);
        return k.Lebend;
    }

    // Ein Entscheidungsschritt pro NPC und Tick, in fester Priorität:
    // Bedrohung -> fliehen; hungrig + Beute -> jagen/angreifen; hungrig -> Kräuter fressen/suchen;
    // Spieler annähern (Profil); sonst mit WanderChance wandern.
    private static void NpcHandeln(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        var p = NPC_VERHALTEN[k.Npcs[i].Art];
        bool hungrig = IstHungrig(p, k.Zustand[i], jetzt);
        k.Aktionen[i] = (byte)Aktion.Nichts;

        // Alarm: die eigene Gruppe (oder der NPC selbst) wurde angegriffen. Kämpfer (Schaden > 0)
        // stellen den Angreifer, alle anderen fliehen vor ihm - überstimmt die normale Flucht,
        // so verteidigt z. B. ein Wolfsrudel ein Mitglied auch gegen einen Tiger.
        var feind = AlarmZiel(k, i, jetzt);
        if (feind.Gefunden)
        {
            k.Aktionen[i] = (byte)(p.Schaden > 0 ? Aktion.AlarmAngriff : Aktion.AlarmFlucht);
            if (p.Schaden > 0)
            {
                Laufen(ctx, k, i, feind.X, feind.Y, weg: false, sprint: true, jetzt);
                ZielAngreifenWennNah(ctx, k, i, feind, jetzt);
            }
            else
            {
                Laufen(ctx, k, i, feind.X, feind.Y, weg: true, sprint: true, jetzt);
            }
            return;
        }

        var bedrohung = NaechstesZiel(k, i, p.BedrohungMaske, p.FliehtVorSpielern, p.Wahrnehmungsradius);
        if (bedrohung.Gefunden)
        {
            k.Aktionen[i] = (byte)Aktion.Flucht;
            Laufen(ctx, k, i, bedrohung.X, bedrohung.Y, weg: true, sprint: true, jetzt);
            return;
        }

        if (FeindlicheSpielerAngreifen(ctx, k, i, jetzt)) { k.Aktionen[i] = (byte)Aktion.SpielerBekaempfen; return; }
        if (SippenArbeit(ctx, k, i, jetzt, hungrig)) { k.Aktionen[i] = (byte)Aktion.Sippenarbeit; return; }
        if (hungrig && k.Npcs[i].Art == (byte)NpcArt.Raeuber && RaeuberPluendern(ctx, k, i, jetzt, p.Wahrnehmungsradius + 4))
        {
            k.Aktionen[i] = (byte)Aktion.Pluendern;
            return;
        }

        if (hungrig && p.BeuteMaske != 0 && (p.Ernaehrung == Ernaehrung.Fleisch || p.Ernaehrung == Ernaehrung.Alles))
        {
            var beute = NaechstesZiel(k, i, p.BeuteMaske, p.GreiftSpielerAn, p.Wahrnehmungsradius);
            if (beute.Gefunden)
            {
                k.Aktionen[i] = (byte)Aktion.Jagd;
                var vorher = k.Npcs[i];
                var ausdauerVorher = AusdauerJetzt(p, k.Zustand[i], jetzt, out _);
                Laufen(ctx, k, i, beute.X, beute.Y, weg: false, sprint: true, jetzt);
                JagdZaehlen(k, i, Cheb(vorher.PosX, vorher.PosY, beute.X, beute.Y), vorher.PosX, vorher.PosY, beute.NpcIndex, ausdauerVorher);
                ZielAngreifenWennNah(ctx, k, i, beute, jetzt);
                return;
            }
        }

        if (hungrig && (p.Ernaehrung == Ernaehrung.Pflanzen || p.Ernaehrung == Ernaehrung.Alles))
        {
            if (KraeuterFressen(ctx, k, i, jetzt)) { k.Aktionen[i] = (byte)Aktion.Fressen; return; }
            if (FutterSuchen(ctx, k, i, out int fx, out int fy))
            {
                k.Aktionen[i] = (byte)Aktion.FutterSuche;
                // Gefressen wird nur auf der eigenen Kachel - also drauftreten. Ohne betreten
                // blieben Pflanzenfresser neben dem Futter stehen und verhungerten (Langzeittest:
                // Einsiedler/Kranich-Feen ausgestorben, 700 Hasen am Limit verhungernd neben vollem Wald).
                Laufen(ctx, k, i, fx, fy, weg: false, sprint: false, jetzt, betreten: true);
                return;
            }
        }

        // Hungrig, aber nichts in Sicht: gezielt auf Streifzug gehen statt nur gelegentlich zu
        // wandern - sonst finden Jäger ihre Beute kaum (Langzeittest: Wölfe verhungerten).
        // In Gruppen streift nur der Gründer, der Rest folgt über den Zusammenhalt.
        if (hungrig && p.WandertBeiLeerlauf && Streifzug(ctx, k, i, jetzt)) { k.Aktionen[i] = (byte)Aktion.Streifzug; return; }

        // Zusammenhalt: zu weit vom Gruppenmittelpunkt entfernt -> zurück zur Gruppe.
        var gid = k.Zustand[i].GruppeId;
        if (gid != 0 && k.Gruppen.TryGetValue(gid, out var gruppe) && gruppe.Anzahl > 1)
        {
            var n = k.Npcs[i];
            if (Cheb(n.PosX, n.PosY, gruppe.MitteX, gruppe.MitteY) > GRUPPEN_RADIUS)
            {
                k.Aktionen[i] = (byte)Aktion.Zusammenhalt;
                Laufen(ctx, k, i, gruppe.MitteX, gruppe.MitteY, weg: false, sprint: false, jetzt);
                return;
            }
        }

        if (p.NaehertSichSpielern)
        {
            var spieler = NaechstesZiel(k, i, 0, true, p.Wahrnehmungsradius);
            if (spieler.Gefunden)
            {
                k.Aktionen[i] = (byte)Aktion.SpielerAnnaehern;
                Laufen(ctx, k, i, spieler.X, spieler.Y, weg: false, sprint: false, jetzt);
                if (p.GreiftSpielerAn) ZielAngreifenWennNah(ctx, k, i, spieler, jetzt);
                return;
            }
        }

        if (p.WandertBeiLeerlauf && ctx.Rng.NextDouble() < p.WanderChance)
        {
            var n = k.Npcs[i];
            if (ZufaelligerSchritt(ctx, k.Biome, n.PosX, n.PosY, out short wx, out short wy))
            {
                k.Aktionen[i] = (byte)Aktion.Wandern;
                Bewegen(k, i, wx, wy);
            }
        }
    }

    // Läuft zum Streifzugziel in ZielX/ZielY (Aufgabe bleibt Keine), wählt bei Ankunft oder
    // Blockade ein neues. Nur für Einzelgänger und Gruppengründer ohne Sippenaufgabe.
    private static bool Streifzug(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        ref var z = ref k.Zustand[i];
        var n = k.Npcs[i];
        if (z.Aufgabe != 0) return false;
        if (z.GruppeId != 0 && z.GruppeId != n.NpcId && k.IndexVonId.ContainsKey(z.GruppeId)) return false; // Gründer lebt: folgen

        bool zielGueltig = (z.ZielX != 0 || z.ZielY != 0) && Cheb(n.PosX, n.PosY, z.ZielX, z.ZielY) > 1;
        if (!zielGueltig)
        {
            bool gefunden = false;
            for (int versuch = 0; versuch < 8 && !gefunden; versuch++)
            {
                double winkel = ctx.Rng.NextDouble() * Math.PI * 2;
                int d = ctx.Rng.Next(STREIFZUG_MIN, STREIFZUG_MAX + 1);
                int x = n.PosX + (int)(Math.Cos(winkel) * d), y = n.PosY + (int)(Math.Sin(winkel) * d);
                if (!Begehbar(k.Biome, x, y)) continue;
                z.ZielX = (short)x; z.ZielY = (short)y;
                k.ZustandGeaendert[i] = true;
                gefunden = true;
            }
            if (!gefunden) return false;
        }

        Laufen(ctx, k, i, z.ZielX, z.ZielY, weg: false, sprint: false, jetzt);
        if (k.Npcs[i].PosX == n.PosX && k.Npcs[i].PosY == n.PosY)
        {
            z.ZielX = 0; z.ZielY = 0; // festgefahren (Wasser/Berg im Weg) -> nächstes Mal neues Ziel
            k.ZustandGeaendert[i] = true;
        }
        return true;
    }

    private struct Ziel
    {
        public bool Gefunden;
        public int  X, Y;
        public int  NpcIndex;     // -1, wenn das Ziel ein Spieler ist
        public int  SpielerIndex; // -1, wenn das Ziel ein NPC ist
    }

    // Nächstes Ziel (NPC-Art in artMaske, optional plus Spieler) innerhalb radius, nach
    // Tschebyschew-Distanz - bei mehreren Treffern gewinnt das nächste.
    private static Ziel NaechstesZiel(KartenZustand k, int self, ushort artMaske, bool inklusiveSpieler, int radius)
    {
        var ziel = new Ziel { NpcIndex = -1, SpielerIndex = -1 };
        var s = k.Npcs[self];
        int besteDistanz = radius + 1;

        if (artMaske != 0)
        {
            int cy1 = NpcRaster.Zy(s.PosY + radius), cx1 = NpcRaster.Zx(s.PosX + radius);
            for (int cy = NpcRaster.Zy(s.PosY - radius); cy <= cy1; cy++)
            for (int cx = NpcRaster.Zx(s.PosX - radius); cx <= cx1; cx++)
            {
                var zelle = k.Raster.Zelle(cx, cy);
                if (zelle == null) continue;
                for (int t = 0; t < zelle.Count; t++)
                {
                    int j = zelle[t];
                    if (j == self || k.Tot[j]) continue;
                    var other = k.Npcs[j];
                    if ((artMaske & (1 << other.Art)) == 0) continue;
                    int dist = Cheb(other.PosX, other.PosY, s.PosX, s.PosY);
                    if (dist < besteDistanz)
                    {
                        besteDistanz = dist;
                        ziel = new Ziel { Gefunden = true, X = other.PosX, Y = other.PosY, NpcIndex = j, SpielerIndex = -1 };
                    }
                }
            }
        }

        if (inklusiveSpieler)
        {
            for (int j = 0; j < k.Spieler.Count; j++)
            {
                var p = k.Spieler[j];
                int px = (int)Math.Round(p.PosX), py = (int)Math.Round(p.PosY);
                int dist = Cheb(px, py, s.PosX, s.PosY);
                if (dist < besteDistanz)
                {
                    besteDistanz = dist;
                    ziel = new Ziel { Gefunden = true, X = px, Y = py, NpcIndex = -1, SpielerIndex = j };
                }
            }
        }
        return ziel;
    }

    // Aktiver Feind des NPCs: der Gruppenalarm, sonst der eigene (Einzelgänger verteidigen
    // sich selbst). Nur, solange der Feind lebt/auf der Karte ist und innerhalb ALARM_RADIUS steht.
    private static Ziel AlarmZiel(KartenZustand k, int i, long jetzt)
    {
        var keins = new Ziel { NpcIndex = -1, SpielerIndex = -1 };
        var z = k.Zustand[i];
        ulong feindNpc = 0, feindSpieler = 0;
        if (z.GruppeId != 0 && k.Gruppen.TryGetValue(z.GruppeId, out var g) && g.FeindBisUs > jetzt)
        {
            feindNpc = g.FeindNpcId; feindSpieler = g.FeindSpielerId;
        }
        else if (z.FeindBisUs > jetzt)
        {
            feindNpc = z.FeindNpcId; feindSpieler = z.FeindSpielerId;
        }
        else return keins;

        var n = k.Npcs[i];
        if (feindNpc != 0 && k.IndexVonId.TryGetValue(feindNpc, out int j) && !k.Tot[j] && j != i)
        {
            var f = k.Npcs[j];
            if (Cheb(f.PosX, f.PosY, n.PosX, n.PosY) <= ALARM_RADIUS)
                return new Ziel { Gefunden = true, X = f.PosX, Y = f.PosY, NpcIndex = j, SpielerIndex = -1 };
        }
        if (feindSpieler != 0)
        {
            for (int s = 0; s < k.Spieler.Count; s++)
            {
                if (k.Spieler[s].PlayerId != feindSpieler) continue;
                int px = (int)Math.Round(k.Spieler[s].PosX), py = (int)Math.Round(k.Spieler[s].PosY);
                if (Cheb(px, py, n.PosX, n.PosY) <= ALARM_RADIUS)
                    return new Ziel { Gefunden = true, X = px, Y = py, NpcIndex = -1, SpielerIndex = s };
            }
        }
        return keins;
    }

    // Ein bis SprintSchritte Felder auf ein Ziel zu (weg=false) oder davon weg (weg=true).
    // Ausdauer als festes Fenster: ab dem ersten Sprint darf SprintDauerS lang gesprintet
    // werden, danach ist der NPC ErholungS lang erschöpft (1 Feld/Tick), erst dann beginnt ein
    // neues Fenster. Pausen setzen das Fenster bewusst NICHT zurück - sonst hielte sich Beute,
    // die am Rand der Wahrnehmung pendelt, ewig frisch (so verhungerten im ersten Langzeittest
    // alle Raubtiere). So können Jagden gelingen (Beute erschöpft zuerst) oder scheitern.
    // betreten: auf die Zielkachel selbst treten (Futter liegt auf der Kachel) statt davor stehen
    // zu bleiben (Beute, Gebäude, Spieler).
    private static void Laufen(ReducerContext ctx, KartenZustand k, int i, int zx, int zy, bool weg, bool sprint, long jetzt,
        bool betreten = false)
    {
        var p = NPC_VERHALTEN[k.Npcs[i].Art];
        k.AktZielGesetzt[i] = true;
        k.AktZielX[i] = (short)zx;
        k.AktZielY[i] = (short)zy;
        int schritte = 1;
        if (sprint && p.SprintSchritte > 1)
        {
            ref var z = ref k.Zustand[i];
            long ende = z.SprintSeitUs + p.SprintDauerS * US_PRO_S;
            if (z.SprintSeitUs != 0 && jetzt >= ende + p.ErholungS * US_PRO_S) z.SprintSeitUs = 0; // erholt
            if (z.SprintSeitUs == 0)
            {
                z.SprintSeitUs = jetzt;
                k.ZustandGeaendert[i] = true;
                schritte = p.SprintSchritte;
            }
            else if (jetzt < ende)
            {
                schritte = p.SprintSchritte;
            }
        }

        for (int s = 0; s < schritte; s++)
        {
            var n = k.Npcs[i];
            int abstand = Cheb(n.PosX, n.PosY, zx, zy);
            if (!weg && abstand <= (betreten ? 0 : 1)) break; // schon dran - nicht aufs Ziel treten
            if (!SchrittRichtung(k.Biome, n.PosX, n.PosY, zx, zy, weg, out short nx, out short ny)) break;
            Bewegen(k, i, nx, ny);
        }
    }

    private static void Bewegen(KartenZustand k, int i, short nx, short ny)
    {
        ref var n = ref k.Npcs[i];
        k.Raster.Verschieben(i, n.PosX, n.PosY, nx, ny);
        n.PosX = nx;
        n.PosY = ny;
        k.NpcGeaendert[i] = true;
    }

    // Greift das Ziel (NPC oder Spieler) an, falls es nach dem Laufen in Reichweite steht.
    private static void ZielAngreifenWennNah(ReducerContext ctx, KartenZustand k, int i, Ziel ziel, long jetzt)
    {
        var n = k.Npcs[i];
        if (ziel.NpcIndex >= 0)
        {
            if (k.Tot[ziel.NpcIndex]) return;
            var f = k.Npcs[ziel.NpcIndex];
            if (Cheb(n.PosX, n.PosY, f.PosX, f.PosY) <= NPC_ANGRIFF_REICHWEITE)
                NpcGreiftNpcAn(ctx, k, i, ziel.NpcIndex, jetzt);
        }
        else if (ziel.SpielerIndex >= 0)
        {
            var sp = k.Spieler[ziel.SpielerIndex];
            if (Cheb(n.PosX, n.PosY, (int)Math.Round(sp.PosX), (int)Math.Round(sp.PosY)) <= NPC_ANGRIFF_REICHWEITE)
                NpcGreiftSpielerAn(ctx, k, i, ziel.SpielerIndex, jetzt);
        }
    }

    // Schaden am Spieler; bei 0 HP: Respawn am Spawnpunkt der Karte mit vollen HP und halbem Qi.
    private static void NpcGreiftSpielerAn(ReducerContext ctx, KartenZustand k, int angreifer, int spielerIndex, long jetzt)
    {
        var pa = NPC_VERHALTEN[k.Npcs[angreifer].Art];
        if (pa.Schaden == 0) return;
        // Frische Zeile lesen: der Spieler kann sich seit KarteLaden bewegt haben (UpdatePosition
        // läuft zwischen den Ticks, nicht während) - die Liste kennt aber nur den Tick-Anfang.
        var aktuell = ctx.Db.Player.PlayerId.Find(k.Spieler[spielerIndex].PlayerId);
        if (aktuell == null) return;
        var sp = aktuell.Value;

        int hp = sp.Hp - pa.Schaden;
        if (hp <= 0)
        {
            var (sx, sy) = SpawnPunkt(ctx, sp.MapId);
            sp.PosX = sx;
            sp.PosY = sy;
            sp.Hp   = sp.HpMaximum;
            sp.Qi  /= 2;
            sp.Tode++;
            Log.Info($"{sp.Name} wurde von {(NpcArt)k.Npcs[angreifer].Art} (#{k.Npcs[angreifer].NpcId}) besiegt.");
            if (pa.BeuteMaske != 0) // ein Jäger wird satt
            {
                k.Zustand[angreifer].LetzteMahlzeitUs = jetzt;
                k.ZustandGeaendert[angreifer] = true;
            }
        }
        else
        {
            sp.Hp = (ushort)hp;
        }
        ctx.Db.Player.PlayerId.Update(sp);
        k.Spieler[spielerIndex] = sp;
    }

    // Ein Rudel teilt die Beute: Gruppenmitglieder in GRUPPEN_RADIUS werden mit satt - sonst
    // bräuchte jedes Rudelmitglied einen eigenen Riss (im Langzeittest verhungerten so die Wölfe).
    private static void BeuteTeilen(KartenZustand k, int jaeger, long jetzt)
    {
        ulong gid = k.Zustand[jaeger].GruppeId;
        if (gid == 0) return;
        var n = k.Npcs[jaeger];
        foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, GRUPPEN_RADIUS))
        {
            if (j == jaeger || k.Tot[j] || k.Zustand[j].GruppeId != gid) continue;
            if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > GRUPPEN_RADIUS) continue;
            k.Zustand[j].LetzteMahlzeitUs = jetzt;
            k.ZustandGeaendert[j] = true;
        }
    }

    private static void NpcGreiftNpcAn(ReducerContext ctx, KartenZustand k, int angreifer, int opfer, long jetzt)
    {
        var pa = NPC_VERHALTEN[k.Npcs[angreifer].Art];
        if (pa.Schaden == 0) return;
        int hp = k.Npcs[opfer].Hp - pa.Schaden;
        if (hp <= 0)
        {
            bool istBeute = (pa.BeuteMaske & (1 << k.Npcs[opfer].Art)) != 0;
            Zaehlen(Zaehler(k.MapId).Gerissen, k.Npcs[opfer].Art);
            NpcSterben(ctx, k, opfer);
            if (istBeute) // Verteidigungs-Kills machen nicht satt
            {
                if (k.Npcs[angreifer].Art < NPC_ARTEN) Verhalten(k.MapId).Risse[k.Npcs[angreifer].Art]++;
                k.Zustand[angreifer].LetzteMahlzeitUs = jetzt;
                k.ZustandGeaendert[angreifer] = true;
                BeuteTeilen(k, angreifer, jetzt);
            }
        }
        else
        {
            k.Npcs[opfer].Hp = (ushort)hp;
            k.NpcGeaendert[opfer] = true;
            ref var zo = ref k.Zustand[opfer];
            zo.FeindNpcId = k.Npcs[angreifer].NpcId;
            zo.FeindSpielerId = 0;
            zo.FeindBisUs = jetzt + ALARM_S * US_PRO_S;
            k.ZustandGeaendert[opfer] = true;
        }
    }

    // Frisst eine Kräutereinheit von der eigenen Kachel, falls vorhanden.
    private static bool KraeuterFressen(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        var n = k.Npcs[i];
        ulong tileId = WorldTileId(k.MapId, n.PosX, n.PosY);
        var tile = ctx.Db.WorldTile.TileId.Find(tileId);
        if (tile == null || tile.Value.KraeuterMenge == 0) return false;

        var t = tile.Value;
        t.KraeuterMenge--;
        ctx.Db.WorldTile.TileId.Update(t);
        NachwachsenPlanen(ctx, tileId, jetzt);

        k.Zustand[i].LetzteMahlzeitUs = jetzt;
        k.ZustandGeaendert[i] = true;
        return true;
    }

    // Nächste begehbare Kachel mit Kräutern in wachsenden Ringen bis FUTTER_SUCHRADIUS.
    private static bool FutterSuchen(ReducerContext ctx, KartenZustand k, int i, out int fx, out int fy)
    {
        var n = k.Npcs[i];
        for (int r = 1; r <= FUTTER_SUCHRADIUS; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x = n.PosX + dx, y = n.PosY + dy;
            if (!Begehbar(k.Biome, x, y)) continue;
            var tile = ctx.Db.WorldTile.TileId.Find(WorldTileId(k.MapId, x, y));
            if (tile == null || tile.Value.KraeuterMenge == 0) continue;
            fx = x; fy = y;
            return true;
        }
        fx = 0; fy = 0;
        return false;
    }

    // Greedy ein-Kachel-Schritt Richtung (weg=false) oder von (weg=true) einem Ziel - bewusst
    // keine Pfadsuche. Annähern nur, wenn der Schritt die Distanz echt verringert; Fliehen
    // nimmt auch einen Schritt gleicher Distanz (seitlich ausweichen), aber nie einen näher ran.
    private static bool SchrittRichtung(byte[] biome, short x, short y, int zielX, int zielY,
        bool weg, out short nx, out short ny)
    {
        nx = x; ny = y;
        int aktuell = Cheb(x, y, zielX, zielY);
        bool gefunden = false;
        int besteBewertung = 0;

        for (int ndx = -1; ndx <= 1; ndx++)
        for (int ndy = -1; ndy <= 1; ndy++)
        {
            if (ndx == 0 && ndy == 0) continue;
            int cx = x + ndx, cy = y + ndy;
            if (cx < 0 || cx >= WELT_BREITE || cy < 0 || cy >= WELT_HOEHE) continue;

            int distZiel = Cheb(cx, cy, zielX, zielY);
            if (weg ? distZiel < aktuell : distZiel >= aktuell) continue;
            if (!Begehbar(biome, cx, cy)) continue;

            int bewertung = weg ? distZiel : -distZiel; // größer ist immer besser
            if (!gefunden || bewertung > besteBewertung)
            {
                besteBewertung = bewertung; nx = (short)cx; ny = (short)cy; gefunden = true;
            }
        }
        return gefunden;
    }

    // Zufälliges begehbares Nachbarfeld (Reservoir-Auswahl, ohne Liste).
    private static bool ZufaelligerSchritt(ReducerContext ctx, byte[] biome, short x, short y, out short nx, out short ny)
    {
        nx = x; ny = y;
        int gesehen = 0;
        for (int ndx = -1; ndx <= 1; ndx++)
        for (int ndy = -1; ndy <= 1; ndy++)
        {
            if (ndx == 0 && ndy == 0) continue;
            int cx = x + ndx, cy = y + ndy;
            if (!Begehbar(biome, cx, cy)) continue;
            gesehen++;
            if (ctx.Rng.Next(gesehen) == 0) { nx = (short)cx; ny = (short)cy; }
        }
        return gesehen > 0;
    }

    // ---------------------------------------------------------------- OekoTick (5 s)

    [SpacetimeDB.Reducer]
    public static void OekoTick(ReducerContext ctx, OekoTickTimer timer)
    {
        long jetzt = ctx.Timestamp.MicrosecondsSinceUnixEpoch;
        RessourcenNachwachsen(ctx, jetzt);
        SpielerRegenerieren(ctx);
        foreach (var map in ctx.Db.WorldMeta.Iter())
            OekoKarte(ctx, map.MapId, jetzt);
    }

    private static void OekoKarte(ReducerContext ctx, uint mapId, long jetzt)
    {
        var k = KarteLaden(ctx, mapId, jetzt);
        if (k == null) return;
        int n = k.Npcs.Length;
        var zaehler = Zaehler(mapId);

        // Tod durch Hunger oder Alter.
        for (int i = 0; i < n; i++)
        {
            var p = NPC_VERHALTEN[k.Npcs[i].Art];
            var z = k.Zustand[i];
            if (p.VerhungertNachS > 0 && jetzt - z.LetzteMahlzeitUs > p.VerhungertNachS * US_PRO_S)
            {
                Zaehlen(zaehler.Verhungert, k.Npcs[i].Art);
                NpcSterben(ctx, k, i);
            }
            else if (p.LebensdauerS > 0 && jetzt - z.GeburtUs > p.LebensdauerS * US_PRO_S
                     && ctx.Rng.NextDouble() < ALTERSTOD_CHANCE)
            {
                Zaehlen(zaehler.Altersschwach, k.Npcs[i].Art);
                NpcSterben(ctx, k, i);
            }
        }

        SippenOeko(ctx, k, jetzt);
        SiedlungenHeilen(ctx, k);

        // Fortpflanzung: satt, erwachsen, Cooldown abgelaufen, Partner gleicher Art in der Nähe,
        // Obergrenzen (Art und Karte) nicht erreicht. Nachwuchs entsteht auf Nachbarkacheln.
        for (int i = 0; i < n; i++)
        {
            if (k.Tot[i]) continue;
            var npc = k.Npcs[i];
            var p = NPC_VERHALTEN[npc.Art];
            if (!Fortpflanzungsbereit(p, k.Zustand[i], jetzt)) continue;
            if (k.ArtAnzahl[npc.Art] >= p.MaxProKarte || k.Lebend >= NPC_MAX_PRO_KARTE) continue;
            if (!NahrungsgrundlageReicht(k, p)) continue;

            int partner = -1;
            foreach (int j in k.Raster.Umgebung(npc.PosX, npc.PosY, PARTNER_RADIUS))
            {
                if (j == i || k.Tot[j] || k.Npcs[j].Art != npc.Art) continue;
                if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, npc.PosX, npc.PosY) > PARTNER_RADIUS) continue;
                if (!Fortpflanzungsbereit(p, k.Zustand[j], jetzt)) continue;
                partner = j;
                break;
            }
            if (partner < 0 || ctx.Rng.NextDouble() >= REPRO_CHANCE) continue;
            if (!SiedlungErlaubtGeburt(k, i)) continue;

            // Nachwuchs erbt die Gruppe der Mutter; ist die Gruppe auf das Doppelte ihrer
            // Spawngröße angewachsen, gründet der Nachwuchs eine eigene (Gruppe spaltet sich).
            // Sippen spalten sich nicht über Nachwuchs, sondern über ihre Siedlung (Abspalten).
            ulong gid = k.Zustand[i].GruppeId;
            ulong sippe = npc.SippeId;
            bool abspalten = sippe == 0 && gid != 0 && k.Gruppen.TryGetValue(gid, out var gr) && gr.Anzahl >= p.GruppeMax * 2;
            ulong neueGruppe = 0;
            for (int w = 0; w < p.Wurfgroesse; w++)
            {
                if (k.ArtAnzahl[npc.Art] >= p.MaxProKarte || k.Lebend >= NPC_MAX_PRO_KARTE) break;
                if (!ZufaelligerSchritt(ctx, k.Biome, npc.PosX, npc.PosY, out short kx, out short ky)) break;
                if (abspalten && neueGruppe == 0)
                    neueGruppe = NpcEinfuegen(ctx, mapId, npc.Kategorie, npc.Art, kx, ky, jetzt, verteilt: false, gruendetGruppe: true).NpcId;
                else
                    NpcEinfuegen(ctx, mapId, npc.Kategorie, npc.Art, kx, ky, jetzt, verteilt: false,
                        gruppeId: abspalten ? neueGruppe : gid, sippeId: sippe);
                if (!abspalten && gid != 0 && k.Gruppen.TryGetValue(gid, out var gw)) gw.Anzahl++;
                k.ArtAnzahl[npc.Art]++;
                k.Lebend++;
                Zaehlen(zaehler.Geboren, npc.Art);
            }
            k.Zustand[i].LetzteFortpflanzungUs = jetzt;
            k.Zustand[partner].LetzteFortpflanzungUs = jetzt;
            k.ZustandGeaendert[i] = true;
            k.ZustandGeaendert[partner] = true;
        }

        ZustandSpeichern(ctx, k);

        // Einmal pro angebrochener Minute Bestand loggen und in OekoVerlauf schreiben.
        if (NeueVerlaufsMinute(k.MapId, jetzt)) VerlaufSchreiben(ctx, k, jetzt);
    }

    private static void SpielerRegenerieren(ReducerContext ctx)
    {
        var verletzt = new List<Player>();
        foreach (var sp in ctx.Db.Player.Iter())
            if (sp.Hp < sp.HpMaximum) verletzt.Add(sp);
        foreach (var sp in verletzt)
        {
            var neu = sp;
            neu.Hp = (ushort)Math.Min(sp.Hp + SPIELER_HP_REGEN, sp.HpMaximum);
            ctx.Db.Player.PlayerId.Update(neu);
        }
    }

    // Fleischfresser: genug Beute pro Jäger? Gezählt werden alle Fleischfresser, die sich mit
    // dieser Art mindestens eine Beuteart teilen (Wolf, Tiger und Fuchsgeist konkurrieren um Hasen).
    private static bool NahrungsgrundlageReicht(KartenZustand k, in NpcVerhalten p)
    {
        if (p.Ernaehrung != Ernaehrung.Fleisch || p.BeuteMaske == 0) return true;
        int beute = 0, jaeger = 0;
        for (int a = 0; a < NPC_ARTEN; a++)
        {
            if ((p.BeuteMaske & (1 << a)) != 0) beute += k.ArtAnzahl[a];
            var pa = NPC_VERHALTEN[a];
            if (pa.Ernaehrung == Ernaehrung.Fleisch && (pa.BeuteMaske & p.BeuteMaske) != 0) jaeger += k.ArtAnzahl[a];
        }
        return beute >= BEUTE_PRO_JAEGER * jaeger;
    }

    private static bool Fortpflanzungsbereit(in NpcVerhalten p, in NpcZustand z, long jetzt) =>
        p.Wurfgroesse > 0
        && !IstHungrig(p, z, jetzt)
        && IstErwachsen(p, z, jetzt)
        && jetzt - z.LetzteFortpflanzungUs >= p.ReproCooldownS * US_PRO_S;

    private static void NachwachsenPlanen(ReducerContext ctx, ulong tileId, long jetzt)
    {
        if (ctx.Db.Nachwuchs.TileId.Find(tileId) != null) return;
        ctx.Db.Nachwuchs.Insert(new Nachwuchs { TileId = tileId, FaelligAbUs = jetzt + NACHWACHS_S * US_PRO_S });
    }

    // Fällige Kacheln wachsen um je eine Einheit Kräuter/Holz nach (bis zum Biom-Maximum).
    private static void RessourcenNachwachsen(ReducerContext ctx, long jetzt)
    {
        var faellig = new List<Nachwuchs>();
        foreach (var nw in ctx.Db.Nachwuchs.Iter())
            if (nw.FaelligAbUs <= jetzt) faellig.Add(nw);

        foreach (var nw in faellig)
        {
            var tile = ctx.Db.WorldTile.TileId.Find(nw.TileId);
            if (tile == null) { ctx.Db.Nachwuchs.TileId.Delete(nw.TileId); continue; }

            var t = tile.Value;
            byte maxK = t.BiomTyp < KRAEUTER_MAX.Length ? KRAEUTER_MAX[t.BiomTyp] : (byte)0;
            byte maxH = t.BiomTyp < HOLZ_MAX.Length ? HOLZ_MAX[t.BiomTyp] : (byte)0;
            bool geaendert = false;
            if (t.KraeuterMenge < maxK) { t.KraeuterMenge++; geaendert = true; }
            if (t.Holz < maxH) { t.Holz++; geaendert = true; }
            if (geaendert) ctx.Db.WorldTile.TileId.Update(t);

            if (t.KraeuterMenge < maxK || t.Holz < maxH)
                ctx.Db.Nachwuchs.TileId.Update(new Nachwuchs { TileId = nw.TileId, FaelligAbUs = jetzt + NACHWACHS_S * US_PRO_S });
            else
                ctx.Db.Nachwuchs.TileId.Delete(nw.TileId);
        }
    }

    // ---------------------------------------------------------------- Reducer

    [SpacetimeDB.Reducer]
    public static void Angreifen(ReducerContext ctx, ulong npcId)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;

        var npc = ctx.Db.Npc.NpcId.Find(npcId);
        if (npc == null) return;

        var p = player.Value;
        var n = npc.Value;
        if (n.MapId != p.MapId) return;
        if (Math.Abs(p.PosX - n.PosX) > NPC_ANGRIFF_REICHWEITE ||
            Math.Abs(p.PosY - n.PosY) > NPC_ANGRIFF_REICHWEITE)
            return;

        if (n.SippeId != 0 && ctx.Db.Sippe.SippeId.Find(n.SippeId) != null)
            RufAendern(ctx, p.PlayerId, n.SippeId, RUF_ANGRIFF);

        int neuesHp = n.Hp - NPC_ANGRIFF_SCHADEN;
        if (neuesHp <= 0)
        {
            NpcEntfernen(ctx, npcId);
            Zaehlen(Zaehler(n.MapId).DurchSpieler, n.Art);
            Log.Info($"NPC {n.Art} (#{n.NpcId}) wurde besiegt.");
            return;
        }

        n.Hp = (ushort)neuesHp;
        ctx.Db.Npc.NpcId.Update(n);

        // Opfer merkt sich den Spieler als Feind -> seine Gruppe verteidigt es (AlarmZiel).
        var zustand = ctx.Db.NpcZustand.NpcId.Find(npcId);
        if (zustand != null)
        {
            var z = zustand.Value;
            z.FeindNpcId = 0;
            z.FeindSpielerId = p.PlayerId;
            z.FeindBisUs = ctx.Timestamp.MicrosecondsSinceUnixEpoch + ALARM_S * US_PRO_S;
            ctx.Db.NpcZustand.NpcId.Update(z);
        }
    }

    [SpacetimeDB.Reducer]
    public static void NpcErstellen(ReducerContext ctx, uint mapId, byte kategorie, byte art, short x, short y)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;
        if (kategorie > (byte)NpcKategorie.Fabelwesen || art > (byte)NpcArt.Berggeist) return;

        NpcEinfuegen(ctx, mapId, kategorie, art, x, y, ctx.Timestamp.MicrosecondsSinceUnixEpoch, verteilt: false);
    }

    [SpacetimeDB.Reducer]
    public static void NpcVerschieben(ReducerContext ctx, ulong npcId, short x, short y)
    {
        if (!EditorAuthorized(ctx)) return;
        var npc = ctx.Db.Npc.NpcId.Find(npcId);
        if (npc == null) return;
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;

        var n = npc.Value;
        n.PosX = x;
        n.PosY = y;
        ctx.Db.Npc.NpcId.Update(n);
    }

    [SpacetimeDB.Reducer]
    public static void NpcLoeschen(ReducerContext ctx, ulong npcId)
    {
        if (!EditorAuthorized(ctx)) return;
        NpcEntfernen(ctx, npcId);
    }

    // Lasttest-Werkzeug: setzt `anzahl` zufällige NPCs auf zufällige begehbare Kacheln,
    // ohne die Populations-Obergrenzen zu beachten. Arten gleichverteilt.
    [SpacetimeDB.Reducer]
    public static void NpcsMassenSpawnen(ReducerContext ctx, uint mapId, uint anzahl)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        anzahl = Math.Min(anzahl, 10000u);
        long jetzt = ctx.Timestamp.MicrosecondsSinceUnixEpoch;

        uint gesetzt = 0;
        for (int versuch = 0; gesetzt < anzahl && versuch < anzahl * 20; versuch++)
        {
            int x = ctx.Rng.Next(WELT_BREITE), y = ctx.Rng.Next(WELT_HOEHE);
            if (!IstBegehbar(ctx, mapId, x, y)) continue;
            byte art = (byte)ctx.Rng.Next(NPC_ARTEN);
            NpcEinfuegen(ctx, mapId, KategorieFuerArt(art), art, (short)x, (short)y, jetzt, verteilt: true,
                gruendetGruppe: NPC_VERHALTEN[art].GruppeMax > 1);
            gesetzt++;
        }
        Log.Info($"NpcsMassenSpawnen: {gesetzt} NPCs auf Karte {mapId} gesetzt.");
    }
}
