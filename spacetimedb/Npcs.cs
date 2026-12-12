using SpacetimeDB;
using System;
using System.Collections.Generic;

// NPC-Ökosystem: Tabellen, Verhaltensprofile, die beiden Ticks und die NPC-bezogenen
// Reducer (Editor setzt NPCs, neue Karten starten leer). Gleiche partielle Klasse wie Lib.cs - nur zur Übersicht in eine eigene Datei gelegt.
//
// Spieluhr (SimUhr): jeder NpcTick ist SIM_TICK_US Spielzeit; alle NPC-Zeiten (Hunger, Alter,
// Cooldowns, Nachwachsen, Erholung) rechnen mit ihr statt mit der echten Zeit. Der Zeitraffer
// (SimUhr.Faktor, Editor-Reducer ZeitrafferSetzen) bestimmt nur, wie oft der Tick in echter Zeit
// läuft. Schafft der Server das Intervall nicht, läuft die ganze Simulation gleichmäßig langsamer.
// Pause (SimUhr.Pausiert, Editor-Reducer SimulationPausieren): der NpcTickTimer wird entfernt,
// die Spieluhr steht - kein NPC handelt, nichts wächst nach, niemand verhungert. Einzelne Karten
// hält KartePausieren an: die Uhr läuft weiter, die Karte wird übersprungen und ihre Zeiten werden
// beim Fortsetzen um die Pausendauer verschoben. Spieler laufen weiter in echter Zeit (OekoTick).
// Im NpcTick laufen alle NPC-Teile, jeweils in ihrem Takt (alle n Ticks, pro NPC über die NpcId
// gestaffelt, damit keine Lastspitzen entstehen):
//   jeder Tick: Wahrnehmen und Handeln (Priorität siehe NpcHandeln)
//   TOD_TAKT, GRUPPEN_TAKT, FORTPFLANZUNG_TAKT: gestaffelt pro NPC
//   jeder Tick, nur fällige Zeilen (Index auf FaelligAbUs): Nachwachsen, Erde -> Gras
// OekoTick (5 s echte Zeit): nur noch Spieler-Regeneration - Spieler leben in echter Zeit.
//
// Interner Zustand (Hunger, Alter, Sprint, Cooldowns) liegt in der privaten Tabelle
// NpcZustand - deren Änderungen gehen an keinen Client. Zeiten werden als Zeitstempel
// (Mikrosekunden) gespeichert statt als Zähler, damit nur bei Ereignissen geschrieben wird,
// nicht in jedem Tick. Npc-Zeilen werden nur geschrieben, wenn sich Position oder HP ändern.
public static partial class Module
{
    // ---------------------------------------------------------------- Takt & Konstanten

    // TimeSpan.FromSeconds ist keine Compile-Time-Konstante, daher static readonly statt const.
    private static readonly TimeSpan OEKO_TICK_INTERVALL = TimeSpan.FromSeconds(5); // echte Zeit (Spieler)
    private const long US_PRO_S = 1_000_000;
    private const long SIM_TICK_US      = US_PRO_S; // Spielzeit pro NpcTick
    private const byte ZEITRAFFER_START = 5;        // Ticks pro echter Sekunde für eine neue Spieluhr
    private const byte ZEITRAFFER_MAX   = 20;
    // Takte in Ticks (= Sekunden Spielzeit).
    private const int  TOD_TAKT           = 5;   // Verhungern/Altersschwäche prüfen
    private const int  GRUPPEN_TAKT       = 10;  // Gruppenbildung
    private const int  FORTPFLANZUNG_TAKT = 30;  // Paarung (jede Prüfung mit erfüllten Bedingungen zeugt Nachwuchs)

    private const ushort NPC_ANGRIFF_SCHADEN    = 15;   // Spieler -> NPC (Reducer Angreifen)
    private const int    NPC_ANGRIFF_REICHWEITE = 1;    // Tschebyschew, = 8 Nachbarfelder
    private const int    BAU_RADIUS             = 2;    // "am Bau": so nah (Tschebyschew) müssen beide Partner am Bau stehen
    private const int    BAUSUCHE_VERSUCHE      = 16;   // Zufallskandidaten pro Bauplatzsuche (plus die eigene Kachel)
    private const long   BAUZIEL_S              = 120;  // so lange gilt ein gewählter Bauplatz, dann neu suchen
    private const long   BAUSUCHE_PAUSE_S       = 10;   // nichts gefunden: so lange normal weiterleben, dann neu suchen
    private const int    WALD_SICHT             = 2;  // Deckung: Beute im Wald sehen Jäger erst aus so vielen Feldern
    private const int    FUTTER_SUCHRADIUS      = 3;
    private const long   NACHWACHS_S            = 120;  // pro Ressourceneinheit und Kachel (Holz) ...
    private const long   NACHWACHS_STREUUNG_S   = 15;   // ... plus 0-15 s Zufall (NachwachsFaellig)
    private const double KRAEUTER_NACHWACHS_CHANCE = 0.25; // Kräuter wachsen nur bei jedem 4. fälligen Nachwachsen -> ~510 s pro Einheit
    private const long   ERDE_ERHOLUNG_S        = 1800; // so lange nach dem Kahlfressen wird Erde wieder Gras
    private const float  ALTERSTOD_CHANCE       = 0.2f; // pro Prüfung (TOD_TAKT) ab Erreichen der Lebensdauer
    private const float  ERWACHSEN_ANTEIL       = 0.1f; // Anteil der Lebensdauer bis zur Fortpflanzungsfähigkeit
    private const int    RASTER_ZELLE           = 8;    // Kantenlänge einer Rasterzelle in Kacheln
    private const int    UMWEG_KNOTEN_MAX       = 4000;  // A*-Knoten pro Umwegsuche (~ein 60x60-Feld um den NPC) ...
    private const int    UMWEG_BUDGET_TICK      = 40000; // ... und pro Karte und Tick; danach wartet der NPC einen Tick
    private const int    UMWEG_ZIEL_TOLERANZ    = 3;     // gespeicherter Umweg gilt weiter, solange das Ziel so wenig wandert (Beute, Gruppenmitte)
    private const long   KEIN_WEG_S             = 10;    // kein Weg gefunden: so lange nicht erneut suchen
    private const int    GRUPPEN_RADIUS         = 4;    // weiter weg vom Gruppenmittelpunkt -> zurück zur Gruppe
    private const int    ALARM_RADIUS           = 8;    // so weit reagieren Gruppenmitglieder auf einen Angreifer
    private const long   ALARM_S                = 15;   // so lange bleibt ein Angreifer "Feind" der Gruppe
    private const int    RUDEL_RADIUS           = 8;    // Rudeljagd: so weit laufen Mitglieder mit; auch Radius fürs Teilen der Beute
    private const long   RUDELJAGD_S            = 3;    // so lange gilt die Beute eines Mitglieds als Rudelziel
    private const ushort SPIELER_HP_REGEN       = 2;    // pro OekoTick (5 s echte Zeit)
    // Stoffwechsel nach Körpermasse M (kg, fiktiv pro Art) - siehe MitStoffwechsel:
    //   Hungrig nach   HUNGER_BASIS_S * M^0.25  (Kleiber: Umsatz ~ M^0.75, pro kg ~ M^-0.25)
    //   Verhungert nach FASTEN_BASIS_S * M^0.44 (Fastenausdauer, Lindstedt & Boyce 1985)
    private const double HUNGER_BASIS_S         = 40;
    private const double FASTEN_BASIS_S         = 240;
    private const int    STREIFZUG_MIN          = 12;   // hungrige NPCs ohne Futter in Sicht ziehen so weit los ...
    private const int    STREIFZUG_MAX          = 24;   // ... höchstens so weit
    private const int    STREIFZUG_SICHT        = 3;    // Pflanzenfresser bewerten Streifzugziele nach den Kräutern im 7x7 darum

    private static readonly ushort[] NPC_HP = { 20, 40, 50 }; // Hase, Wolf, Mensch

    // Obergrenzen fürs Nachwachsen, nach Boden-Byte (Wasser, Sand, Gras, Waldboden, Fels, Schnee,
    // Schlamm, Erde, Hasenbau, Wolfsbau, Langhaus). Erde: keine Kräuter - kahlgefressenes Gras (KraeuterFressen), wird nach
    // ERDE_ERHOLUNG_S wieder Gras. Sand: Werte der früheren Wüste (1 Kraut, kein Holz), gilt jetzt
    // auch am Strand. Baue und Langhäuser: nichts. Die Startmengen würfelt der Kartengenerator (Kartengenerator.cs) je Biom.
    private static readonly byte[] KRAEUTER_MAX = { 0, 1, 2, 8, 2, 0, 6, 0, 0, 0, 0 };
    private static readonly byte[] HOLZ_MAX     = { 0, 0, 2, 6, 2, 0, 1, 2, 0, 0, 0 };

    // ---------------------------------------------------------------- Enums & Profile

    // Indiziert NPC_VERHALTEN und NPC_HP. Die übrigen Arten (Tiger, Menschen samt Sippen,
    // Fabelwesen) wurden am 07.12.2026 entfernt; Menschen kamen am 10.12.2026 als Familien mit
    // Langhaus zurück (nutzen das Bau-System, keine Sippen/Siedlungen/Gebäude).
    public enum NpcArt : byte
    {
        Hase   = 0,
        Wolf   = 1,
        Mensch = 2,
    }
    private const int NPC_ARTEN = 3;

    private enum Ernaehrung : byte
    {
        Keine    = 0, // wird nie hungrig
        Pflanzen = 1, // frisst Kräuter von Kacheln
        Fleisch  = 2, // jagt Beute (BeuteMaske)
        Alles    = 3  // jagt, wenn Beute in Sicht, sonst Kräuter
    }

    // Statisches Verhaltensprofil pro NpcArt - reine Balancing-Daten, der NpcTick liest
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
        public Ernaehrung Ernaehrung;
        public byte       SprintSchritte;      // Felder pro Tick beim Jagen/Fliehen (1 = kein Sprint); Jäger 3 > Beute 2, sonst holen sie nur in der Erschöpfungsphase der Beute auf. Max 3 (SNAP_DISTANCE im Client)
        public int        SprintDauerS;        // so lange hält der Sprint ...
        public int        ErholungS;           // ... danach so lange erschöpft (nur 1 Feld/Tick)
        public ushort     Schaden;             // pro Angriff auf andere NPCs
        public float      Masse;               // kg (fiktiv) - daraus HungrigNachS/VerhungertNachS (MitStoffwechsel)
        public float      SpawnGewicht;        // ungenutzt seit 10.12.2026 (Karten starten ohne NPCs), bleibt fürs NpcProfil-Schema
        public int        HungrigNachS;        // ab dann wird aktiv Futter gesucht (berechnet)
        public int        VerhungertNachS;     // ab dann stirbt der NPC (berechnet, 0 = nie)
        public int        LebensdauerS;        // ab dann droht Alterstod (0 = unsterblich)
        public int        ReproCooldownS;
        public byte       Wurfgroesse;         // 0 = pflanzt sich nicht fort
        public int        RissBonusS;          // pro gefressener Beute so viele s Cooldown gutgeschrieben, unter den Essern geteilt (0 = aus)
        public Boden      GraebtAuf;           // auf diesem Boden gräbt eine Gruppe ihren Bau ...
        public Boden      BauBoden;            // ... und so wird die Kachel dann (Hasenbau/Wolfsbau)
        public int        BauAbstand;          // Mindestabstand (Tschebyschew) zu anderen Bauen derselben Art - Reviergröße
        public byte       BauBreite;           // Kacheln nach rechts ab Bau.X (0/1 = eine Kachel; Langhaus 2x1)
        public byte       GruppeMin, GruppeMax; // GruppeMax > 1 = Herdenart; unter GruppeMin schließt sie sich anderen an (GruppenBilden)
        public byte       TeilenAb;            // so groß geworden, spaltet sich die Gruppe (RudelTeilen); beitreten nur darunter
        public bool       GreiftSpielerAn;     // hungrig: Spieler zählen als Beute
    }

    private static ushort Maske(params NpcArt[] arten)
    {
        ushort m = 0;
        foreach (var a in arten) m |= (ushort)(1 << (byte)a);
        return m;
    }

    // Indiziert direkt per (byte)NpcArt.
    private static readonly NpcVerhalten[] NPC_VERHALTEN = MitStoffwechsel(new NpcVerhalten[]
    {
        // Hase (0): schreckhafte Beute, vermehrt sich schnell.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.07f, Wahrnehmungsradius = 5,
            BeuteMaske = 0, BedrohungMaske = Maske(NpcArt.Wolf, NpcArt.Mensch),
            FliehtVorSpielern = true, Ernaehrung = Ernaehrung.Pflanzen,
            SprintSchritte = 2, SprintDauerS = 4, ErholungS = 8, Schaden = 0,
            Masse = 2f, SpawnGewicht = 6f, LebensdauerS = 900,
            ReproCooldownS = 180, Wurfgroesse = 2, // 60 s: +40 %/min; 120 s: 10.000 Hasen in 20 Spielmin (Tick 5 s); 300 s / 1 Junges: nur Ersatz
            // Nachwuchs nur im Hasenbau auf Gras (Ebene), Baue mindestens 5 Felder auseinander. Ersetzt die
            // frühere Dichtebremse (10 Hasen in 5 Feldern: kein Nachwuchs; 17.000 Hasen ohne jede Bremse).
            GraebtAuf = Boden.Gras, BauBoden = Boden.Hasenbau, BauAbstand = 5,
            GruppeMin = 3, GruppeMax = 5, TeilenAb = 6 },
        // Wolf (1): jagt Hasen, fürchtet nichts.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.05f, Wahrnehmungsradius = 6,
            BeuteMaske = Maske(NpcArt.Hase), BedrohungMaske = 0,
            Ernaehrung = Ernaehrung.Fleisch,
            SprintSchritte = 3, SprintDauerS = 8, ErholungS = 10, Schaden = 20,
            Masse = 40f, SpawnGewicht = 2f, LebensdauerS = 1500,
            // Nachwuchs kostet Beute: 1800 s ohne Risse (länger als ein erwachsenes Leben = kein Wurf), jeder
            // gefressene Hase bringt 200 s (im Rudel geteilt). Einzelwolf mit Riss alle 100 s: alle ~600 s ein Wurf.
            // Vorher fester Cooldown 600 s / Wurf 2: Rudel wuchsen auf 700 Wölfe, fraßen alle Gehege leer, verhungerten.
            ReproCooldownS = 1800, RissBonusS = 200, Wurfgroesse = 2,
            // Revier: Nachwuchs nur im Wolfsbau auf Waldboden, Baue mindestens 20 Felder auseinander. Vorher
            // Dichtebremse 6 Wölfe in 20 Feldern - ohne Bremse schwang die Kopplung über Beute zu stark (bis 117
            // Wölfe pro Gehege, Hasen ausgerottet, Wölfe verhungert); mit ihr stauten sich die Wölfe beim
            // Abwandern an der Küste und vermehrten sich nicht mehr (08.12.2026).
            GraebtAuf = Boden.Waldboden, BauBoden = Boden.Wolfsbau, BauAbstand = 20,
            // Teilung erst ab 8 (vorher über 4): bei Rudeln von 4-5 war am Bau zu selten ein zweites
            // paarungsbereites Mitglied, die Wölfe starben wiederholt aus (08.12.2026).
            GruppeMin = 3, GruppeMax = 4, TeilenAb = 8,
            GreiftSpielerAn = false }, // Rudel verteidigen sich gegen Spieler (Alarm), jagen sie aber nicht
        // Mensch (2): Familien mit Langhaus. Allesfresser - jagt Hasen, wenn welche in Sicht sind, sonst
        // Kräuter. Ausdauerjäger: kein schneller Sprint (2 Felder wie der Hase), aber ein langes
        // Sprintfenster - holt den Hasen in dessen Erschöpfungsphase ein. Fürchtet nichts; Wölfe jagen
        // keine Menschen, wehren sich aber gegenseitig (Alarm, Schaden > 0).
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.04f, Wahrnehmungsradius = 6,
            BeuteMaske = Maske(NpcArt.Hase), BedrohungMaske = 0,
            FliehtVorSpielern = false, Ernaehrung = Ernaehrung.Alles,
            SprintSchritte = 2, SprintDauerS = 30, ErholungS = 30, Schaden = 10,
            Masse = 60f, SpawnGewicht = 0f, LebensdauerS = 3600,
            // Ein Kind pro Paar und 900 s, langsamer als Hasen (180 s, Wurf 2) und unabhängig von Rissen.
            ReproCooldownS = 900, Wurfgroesse = 1,
            // Nachwuchs nur im Langhaus der Familie: 2x1 Kacheln auf Gras, mindestens 6 Felder bis zum
            // nächsten Langhaus - neue Familien suchen in der Nähe (BauSuchen: Umkreis 3·BauAbstand), so
            // entstehen Weiler statt eines gleichmäßigen Rasters.
            GraebtAuf = Boden.Gras, BauBoden = Boden.Langhaus, BauAbstand = 6, BauBreite = 2,
            // Familie: ab 7 zieht die jüngere Hälfte aus und baut ein eigenes Langhaus (RudelTeilen).
            GruppeMin = 2, GruppeMax = 5, TeilenAb = 7,
            GreiftSpielerAn = false }, // verteidigen sich gegen Spieler (Alarm), greifen sie nicht an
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
        public byte   Art;         // NpcArt
        public short  PosX;
        public short  PosY;
        public ushort Hp;
        public ushort HpMaximum;
        // Spiegel von NpcZustand.GruppeId für den Editor (Linien Tier -> Bau); maßgeblich bleibt
        // NpcZustand, ZustandSpeichern gleicht ab. Angehängt mit Default, damit die DB migriert.
        [SpacetimeDB.Default(0UL)] public ulong GruppeId;
    }

    // Nicht Public: interner Simulationszustand, eine Zeile pro Npc (gleiche NpcId). Alle
    // Zeiten in Mikrosekunden Spielzeit (SimUhr.ZeitUs).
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
        public short ZielX;            // Streifzugziel, (0, 0) = keins
        public short ZielY;
    }

    // Nicht Public: Kacheln, deren Kräuter/Holz abgeerntet wurden, mit Fälligkeit des nächsten
    // Nachwachsens. Hält das Nachwachsen auf die tatsächlich betroffenen Kacheln beschränkt; der
    // Index auf FaelligAbUs lässt jeden Tick nur die fälligen Zeilen lesen (RessourcenNachwachsen).
    [SpacetimeDB.Table(Accessor = "Nachwuchs")]
    public partial struct Nachwuchs
    {
        [PrimaryKey] public ulong TileId;
        [SpacetimeDB.Index.BTree] public long FaelligAbUs;
    }

    // Nicht Public: durch Überweidung zu Erde gewordene Kacheln - werden zum Fälligkeitszeitpunkt
    // wieder Gras (BodenErholen). Vom Editor gesetzte Erde bekommt keinen Eintrag und bleibt.
    [SpacetimeDB.Table(Accessor = "Erholung")]
    public partial struct Erholung
    {
        [PrimaryKey] public ulong TileId;
        [SpacetimeDB.Index.BTree] public long FaelligAbUs; // jeden Tick nur fällige Zeilen (BodenErholen)
    }

    // Nicht Public: aus Erde erholtes Gras (BodenErholen). Es verödet erst wieder, wenn seine Kräuter
    // einmal ganz nachgewachsen sind - sonst wurde es beim ersten nachgewachsenen und gleich
    // gefressenen Kraut wieder kahl (Versuch 2026-11-28: verödete Fläche wuchs trotz Erholung weiter).
    [SpacetimeDB.Table(Accessor = "Schonung")]
    public partial struct Schonung
    {
        [PrimaryKey] public ulong TileId;
    }

    // Der Bau einer Gruppe (Herde/Rudel). Nur dort pflanzt sie sich fort. Die Kachel trägt
    // den Boden des Baus (Hasenbau/Wolfsbau); die Gruppe gräbt ihn selbst (BauSuchen), er zerfällt sofort
    // wieder zu Gras/Waldboden, sobald die Gruppe kein lebendes Mitglied mehr hat (BaueVerfallen).
    // Public, damit der Editor Baue und die zugehörigen Tiere (Npc.GruppeId) zeigen kann.
    [SpacetimeDB.Table(Accessor = "Bau", Public = true)]
    public partial struct Bau
    {
        [PrimaryKey] public ulong GruppeId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public byte  Art;
        public short X;
        public short Y;
    }

    // Nicht Public: Terrain-Version pro Karte, bei jeder Boden- oder Kräuteränderung erhöht.
    // Der Terrain-Cache (BodenKarte/KraeuterKarte) lädt neu, sobald die Version nicht mehr passt.
    [SpacetimeDB.Table(Accessor = "TerrainStand")]
    public partial struct TerrainStand
    {
        [PrimaryKey] public uint MapId;
        public ulong Version;
    }

    // Spieluhr (eine Zeile, Id 0): Tick-Zähler, Spielzeit und Zeitraffer. Public, damit der
    // Editor den Faktor anzeigen kann.
    [SpacetimeDB.Table(Accessor = "SimUhr", Public = true)]
    public partial struct SimUhr
    {
        [PrimaryKey] public byte Id;
        public ulong Tick;
        public long  ZeitUs;  // Spielzeit in µs; startet bei der echten Zeit der ersten Nutzung
        public byte  Faktor;  // NpcTicks pro echter Sekunde
        // Angehängt mit Default, damit bestehende Datenbanken ohne Datenverlust migrieren.
        [SpacetimeDB.Default(false)] public bool Pausiert; // NPC-Simulation angehalten (kein NpcTickTimer)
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
        if (!UhrLesen(ctx).Pausiert && !ctx.Db.NpcTickTimer.Iter().Any())
            ctx.Db.NpcTickTimer.Insert(new NpcTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(TickIntervall(UhrLesen(ctx).Faktor)) });
        if (!ctx.Db.OekoTickTimer.Iter().Any())
            ctx.Db.OekoTickTimer.Insert(new OekoTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(OEKO_TICK_INTERVALL) });
    }

    private static TimeSpan TickIntervall(byte faktor) =>
        TimeSpan.FromTicks(TimeSpan.TicksPerSecond / Math.Clamp((int)faktor, 1, ZEITRAFFER_MAX));

    // Init läuft auf einer bestehenden DB nicht erneut - daher gleicht der NpcTick selbst ab:
    // passt das Intervall seiner Timer-Zeile nicht zum Zeitraffer, wird die Zeile ersetzt;
    // fehlt der OekoTickTimer, wird er angelegt.
    private static void TimerAbgleichen(ReducerContext ctx, NpcTickTimer timer, byte faktor)
    {
        var soll = TickIntervall(faktor);
        long sollUs = (long)(soll.TotalMilliseconds * 1000);
        if (timer.ScheduledAt is ScheduleAt.Interval iv && iv.Interval_.Microseconds != sollUs)
        {
            ctx.Db.NpcTickTimer.ScheduledId.Delete(timer.ScheduledId);
            ctx.Db.NpcTickTimer.Insert(new NpcTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(soll) });
            Log.Info($"NpcTickTimer auf {soll.TotalMilliseconds} ms umgestellt (Zeitraffer {faktor}x).");
        }
        if (!ctx.Db.OekoTickTimer.Iter().Any())
        {
            ctx.Db.OekoTickTimer.Insert(new OekoTickTimer
                { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(OEKO_TICK_INTERVALL) });
            Log.Info("OekoTickTimer angelegt.");
        }
    }

    // ---------------------------------------------------------------- Spieluhr

    private static SimUhr UhrLesen(ReducerContext ctx)
    {
        var u = ctx.Db.SimUhr.Id.Find(0);
        if (u != null) return u.Value;
        var neu = new SimUhr { Id = 0, Tick = 0, ZeitUs = ctx.Timestamp.MicrosecondsSinceUnixEpoch, Faktor = ZEITRAFFER_START, Pausiert = false };
        ctx.Db.SimUhr.Insert(neu);
        return neu;
    }

    // Aktuelle Spielzeit für Reducer außerhalb des Ticks (Editor, Spielerangriff).
    private static long SimJetzt(ReducerContext ctx) => UhrLesen(ctx).ZeitUs;

    // Spielzeit einer Karte außerhalb des Ticks: auf einer pausierten Karte steht ihre Uhr beim Pausenbeginn -
    // so bekommen z. B. im Editor gesetzte NPCs Zeiten, die nach dem Verschieben beim Fortsetzen stimmen.
    private static long KartenJetzt(ReducerContext ctx, uint mapId)
    {
        var meta = ctx.Db.WorldMeta.MapId.Find(mapId);
        return meta != null && meta.Value.Pausiert ? meta.Value.PausiertSeitUs : SimJetzt(ctx);
    }

    // ---------------------------------------------------------------- Messpunkte

    // Ist der laufende NpcTick ein Messtick? Modulspeicher, wird am Anfang jedes Ticks neu gesetzt.
    // Stopwatch liefert in WASM keine brauchbaren Werte, aber der Host stempelt jede Logzeile mit
    // echter Uhrzeit: die Abstände zwischen "NpcTick Start", den Messpunkten und "NpcTick Ende"
    // sind die Laufzeiten der Phasen (scripts/tick_phasen.py, Gesamtdauer scripts/tick_dauer.sh).
    private static bool MESSTICK;

    private static void Messpunkt(string name)
    {
        if (MESSTICK) Log.Info($"NpcTick Messpunkt {name}");
    }

    // Zweig-Messung (scripts/handeln_zweige.py): in den ersten ZWEIG_MESSTICKS Messticks nach einem
    // Publish schreibt die handeln-Phase nach jedem NPC eine Zeile "NpcZweig <aktion> <art> <sammelt>
    // <zug>". Der Abstand zur vorigen Zeile ist die Laufzeit dieses NPCs (plus der Logzeile selbst);
    // das Skript ordnet sie dem Zweig zu, den NpcHandeln gewählt hat. Danach schaltet sie sich ab
    // (Modulspeicher, ein Publish startet sie neu) - sonst ~120 Logzeilen/s bei 3.600 NPCs.
    private const int ZWEIG_MESSTICKS = 4;
    private static int ZWEIG_MESSUNGEN;
    private static bool ZWEIGTICK;

    // Stichprobe (jeder ZWEIG_STICHPROBE-te NPC im Zweigtick): zusätzlich "NpcSchritt <name>" an festen
    // Stellen in NpcHandeln - der Abstand zur vorigen Zeile ist die Laufzeit des Abschnitts davor.
    private const int ZWEIG_STICHPROBE = 8;
    private static bool SCHRITTE;

    private static void Schritt(string name)
    {
        if (SCHRITTE) Log.Info($"NpcSchritt {name}");
    }

    private static void ZweigMesspunkt(KartenZustand k, int i)
    {
        var n = k.Npcs[i];
        bool sammelt = false;
        byte zug = 0;
        if (k.Qi.TryGetValue(n.NpcId, out var q)) { sammelt = KannSammeln(q); zug = q.Charakterzug; }
        Log.Info($"NpcZweig {AKTION_KURZ[k.Aktionen[i]]} {n.Art} {(sammelt ? 1 : 0)} {zug}");
    }

    // Gestaffelter Takt: ein NPC kommt in jedem takt-ten Tick dran, verschiedene NPCs in verschiedenen.
    private static bool ImTakt(ulong npcId, ulong tick, int takt) => (npcId + tick) % (ulong)takt == 0;

    // Editor: Zeitraffer = NpcTicks pro echter Sekunde (1 = Echtzeit). Wirkt sofort.
    [SpacetimeDB.Reducer]
    public static void ZeitrafferSetzen(ReducerContext ctx, byte faktor)
    {
        if (!EditorAuthorized(ctx)) return;
        faktor = (byte)Math.Clamp((int)faktor, 1, ZEITRAFFER_MAX);
        var u = UhrLesen(ctx);
        u.Faktor = faktor;
        ctx.Db.SimUhr.Id.Update(u);
        // In der Pause nur den Faktor merken - der Timer entsteht erst beim Fortsetzen.
        if (!u.Pausiert) NpcTimerNeu(ctx, faktor);
        Log.Info($"Editor setzt Zeitraffer auf {faktor}x (NpcTick alle {TickIntervall(faktor).TotalMilliseconds} ms)"
            + (u.Pausiert ? ", Simulation pausiert." : "."));
    }

    // Editor: NPC-Simulation anhalten (true) oder fortsetzen (false). Wirkt sofort, global für
    // alle Karten; mehrfaches Setzen desselben Werts ist harmlos.
    [SpacetimeDB.Reducer]
    public static void SimulationPausieren(ReducerContext ctx, bool pausiert)
    {
        if (!EditorAuthorized(ctx)) return;
        var u = UhrLesen(ctx);
        u.Pausiert = pausiert;
        ctx.Db.SimUhr.Id.Update(u);
        if (pausiert) NpcTimerEntfernen(ctx);
        else NpcTimerNeu(ctx, u.Faktor);
        Log.Info(pausiert
            ? $"Editor pausiert die NPC-Simulation (Tick {u.Tick})."
            : $"Editor setzt die NPC-Simulation fort (Tick {u.Tick}, Zeitraffer {u.Faktor}x).");
    }

    // ---------------------------------------------------------------- Einzelne Karte pausieren

    // Geparkte Fälligkeit: PARK_US + Rest bis zur Fälligkeit (ab Pausenbeginn) - liegt so weit in der
    // Zukunft, dass der Index-Filter im NpcTick sie nie als fällig liefert (sonst läsen RessourcenNachwachsen
    // und BodenErholen die ganze Pause lang Tick für Tick alle Zeilen der Karte).
    private const long PARK_US = 1L << 60; // ~36.000 Jahre in µs
    private static long Parken(long faelligAbUs, long pauseSeitUs) => PARK_US + (faelligAbUs - pauseSeitUs);

    // Editor: nur diese Karte anhalten bzw. fortsetzen. Alle Karten teilen eine Spieluhr, deshalb:
    // Pausieren = die Karte wird im NpcTick übersprungen, ihre Nachwachs-/Erholungszeilen geparkt;
    // Fortsetzen = alle Zeiten der Karte (NpcZustand, geparkte Zeilen) um die Pausendauer verschieben -
    // für die Tiere ist keine Zeit vergangen (sonst wären beim Fortsetzen alle verhungert oder alt).
    // Kostet einmal ein Update pro NPC und Nachwachs-Zeile der Karte. Unabhängig von SimulationPausieren.
    [SpacetimeDB.Reducer]
    public static void KartePausieren(ReducerContext ctx, uint mapId, bool pausieren)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        var meta = ctx.Db.WorldMeta.MapId.Find(mapId);
        if (meta == null) throw new Exception($"Karte {mapId} gibt es nicht.");
        var m = meta.Value;
        if (m.Pausiert == pausieren) return;
        long jetzt = SimJetzt(ctx);

        if (pausieren)
        {
            int zeilen = FaelligkeitenVerschieben(ctx, mapId, f => Parken(f, jetzt));
            m.Pausiert = true;
            m.PausiertSeitUs = jetzt;
            ctx.Db.WorldMeta.MapId.Update(m);
            Log.Info($"Karte {mapId}: Editor pausiert die Karte ({zeilen} Nachwachs-/Erholungszeilen geparkt).");
            return;
        }

        long dauer = Math.Max(0, jetzt - m.PausiertSeitUs);
        int npcs = NpcZeitenVerschieben(ctx, mapId, dauer);
        int geparkt = FaelligkeitenVerschieben(ctx, mapId,
            f => f >= PARK_US / 2 ? jetzt + (f - PARK_US) : f + dauer);
        m.Pausiert = false;
        m.PausiertSeitUs = 0;
        ctx.Db.WorldMeta.MapId.Update(m);
        Log.Info($"Karte {mapId}: Editor setzt die Karte fort nach {dauer / US_PRO_S} s Spielzeit Pause " +
                 $"({npcs} NPCs und {geparkt} Nachwachs-/Erholungszeilen verschoben).");
    }

    // Alle zeitabhängigen Felder der NPCs einer Karte um dauer verschieben. 0 heißt "nie"/"erholt" und bleibt.
    private static int NpcZeitenVerschieben(ReducerContext ctx, uint mapId, long dauer)
    {
        var zustaende = new List<NpcZustand>(ctx.Db.NpcZustand.MapId.Filter(mapId));
        foreach (var alt in zustaende)
        {
            var z = alt;
            z.GeburtUs += dauer;
            z.LetzteMahlzeitUs += dauer;
            if (z.LetzteFortpflanzungUs != 0) z.LetzteFortpflanzungUs += dauer;
            if (z.SprintSeitUs != 0) z.SprintSeitUs += dauer;
            if (z.FeindBisUs != 0) z.FeindBisUs += dauer;
            ctx.Db.NpcZustand.NpcId.Update(z);
            if (LETZTE_SPENDE.TryGetValue(z.NpcId, out long spende)) LETZTE_SPENDE[z.NpcId] = spende + dauer;
        }
        return zustaende.Count;
    }

    // Nachwuchs- und Erholungszeilen der Karte (TileId >> 32 = MapId) mit neu(FaelligAbUs) umschreiben.
    // Beide Tabellen haben keinen MapId-Index - einmaliger Durchlauf über alle Zeilen, nur beim Pausieren/Fortsetzen.
    private static int FaelligkeitenVerschieben(ReducerContext ctx, uint mapId, Func<long, long> neu)
    {
        var nachwuchs = new List<Nachwuchs>();
        foreach (var n in ctx.Db.Nachwuchs.Iter()) if ((uint)(n.TileId >> 32) == mapId) nachwuchs.Add(n);
        foreach (var n in nachwuchs)
            ctx.Db.Nachwuchs.TileId.Update(new Nachwuchs { TileId = n.TileId, FaelligAbUs = neu(n.FaelligAbUs) });
        var erholung = new List<Erholung>();
        foreach (var e in ctx.Db.Erholung.Iter()) if ((uint)(e.TileId >> 32) == mapId) erholung.Add(e);
        foreach (var e in erholung)
            ctx.Db.Erholung.TileId.Update(new Erholung { TileId = e.TileId, FaelligAbUs = neu(e.FaelligAbUs) });
        return nachwuchs.Count + erholung.Count;
    }

    private static void NpcTimerEntfernen(ReducerContext ctx)
    {
        var alt = new List<ulong>();
        foreach (var t in ctx.Db.NpcTickTimer.Iter()) alt.Add(t.ScheduledId);
        foreach (var id in alt) ctx.Db.NpcTickTimer.ScheduledId.Delete(id);
    }

    // Ersetzt alle NpcTickTimer-Zeilen durch genau eine mit dem Intervall zum Faktor.
    private static void NpcTimerNeu(ReducerContext ctx, byte faktor)
    {
        NpcTimerEntfernen(ctx);
        ctx.Db.NpcTickTimer.Insert(new NpcTickTimer { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(TickIntervall(faktor)) });
    }

    // ---------------------------------------------------------------- Terrain-Cache (Boden + Kräuter)

    // Begehbarkeit ist der teuerste Teil der NPC-Ticks: ein WorldTile-Find pro Nachbarfeld
    // kostet im WASM-Interpreter viel (Lasttest: ~15.000 Finds/Tick bei 3.700 NPCs). Der Cache
    // hält Boden und Kräuter einer Karte als byte[] im Modulspeicher. Er wird nie direkt verändert,
    // sondern bei abweichender TerrainStand-Version komplett aus der DB neu geladen - dadurch
    // bleibt er auch bei zurückgerollten Transaktionen oder mehreren Modulinstanzen korrekt.
    private const byte BODEN_UNBEKANNT = 255; // Kachel ohne Zeile: gilt wie in IstBegehbar als begehbar

    // Boden und Kräutermenge je Kachel (x + y*WELT_BREITE). Die Arrays eines Eintrags werden nie
    // verändert: Änderungen erzeugen Kopien unter einer neuen Version (TerrainCachePatchen).
    private sealed class TerrainCacheEintrag
    {
        public ulong  Version;
        public byte[] Boeden = Array.Empty<byte>();
        public byte[] Kraeuter = Array.Empty<byte>();
        public byte[] Steine = Array.Empty<byte>(); // Spirit Stones - ändern sich nur im Editor (Version erhöhen)
    }
    private static readonly Dictionary<uint, TerrainCacheEintrag> TERRAIN_CACHE = new();

    // KarteLoeschen: Modulspeicher einer gelöschten Karte freigeben (MapIds werden nie wiederverwendet).
    private static void KartenSpeicherVergessen(uint mapId)
    {
        TERRAIN_CACHE.Remove(mapId);
        LANDSTUECKE.Remove(mapId);
        OEKO_ZAEHLER.Remove(mapId);
        LETZTE_VERLAUFSMINUTE.Remove(mapId);
        VERHALTEN_ZAEHLER.Remove(mapId);
        KULTIVIERUNGS_ZAEHLER.Remove(mapId);
        HERRSCHAFTS_ZAEHLER.Remove(mapId);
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
    private static byte[] KraeuterKarte(ReducerContext ctx, uint mapId) => TerrainCache(ctx, mapId).Kraeuter;
    private static byte[] SteineKarte(ReducerContext ctx, uint mapId) => TerrainCache(ctx, mapId).Steine;

    private static ulong TerrainVersionErhoehen(ReducerContext ctx, uint mapId)
    {
        var stand = ctx.Db.TerrainStand.MapId.Find(mapId);
        ulong neu = (stand?.Version ?? 0) + 1;
        if (stand == null) ctx.Db.TerrainStand.Insert(new TerrainStand { MapId = mapId, Version = neu });
        else ctx.Db.TerrainStand.MapId.Update(new TerrainStand { MapId = mapId, Version = neu });
        return neu;
    }

    // Boden-Änderung durch die Simulation (Überweidung): sofort im Tick-lokalen Array sichtbar
    // (bei Bedarf vorher kopiert - der Cache selbst wird nie verändert) und für
    // TerrainAenderungenSpeichern vorgemerkt. Die WorldTile-Zeile schreibt der Aufrufer.
    private static void BodenAendern(KartenZustand k, int x, int y, byte boden)
    {
        int idx = x + y * WELT_BREITE;
        if (TERRAIN_CACHE.TryGetValue(k.MapId, out var e) && ReferenceEquals(k.Boeden, e.Boeden))
            k.Boeden = (byte[])k.Boeden.Clone();
        k.Boeden[idx] = boden;
        k.BodenAenderungen.Add((idx, boden));
    }

    // Kräutermenge durch die Simulation (Fressen): wie BodenAendern. Die
    // WorldTile-Zeile schreibt der Aufrufer.
    private static void KraeuterAendern(KartenZustand k, int idx, byte menge)
    {
        if (TERRAIN_CACHE.TryGetValue(k.MapId, out var e) && ReferenceEquals(k.Kraeuter, e.Kraeuter))
            k.Kraeuter = (byte[])k.Kraeuter.Clone();
        k.Kraeuter[idx] = menge;
        k.KraeuterAenderungen.Add((idx, menge));
    }

    // Einmal pro Tick: Terrain-Version erhöhen und den Cache als geänderte Kopie unter der neuen
    // Version ablegen, statt 65.536 Kacheln neu zu laden. Rollt die Transaktion zurück, passt
    // die Version nicht mehr und der nächste Tick lädt komplett neu.
    private static void TerrainAenderungenSpeichern(ReducerContext ctx, KartenZustand k) =>
        TerrainCachePatchen(ctx, k.MapId, k.BodenAenderungen, k.KraeuterAenderungen);

    private static void BodenCachePatchen(ReducerContext ctx, uint mapId, List<(int Idx, byte Boden)> aenderungen) =>
        TerrainCachePatchen(ctx, mapId, aenderungen, null);

    // Die WorldTile-Zeilen sind schon geschrieben: Version erhöhen, Cache-Kopie patchen (nur das
    // geänderte Array wird kopiert). Jede Biom- oder Kräuteränderung muss hier oder über
    // TerrainVersionErhoehen laufen, sonst sehen die NPC-Ticks veraltetes Gelände.
    private static void TerrainCachePatchen(ReducerContext ctx, uint mapId,
        List<(int Idx, byte Boden)>? bodenAenderungen, List<(int Idx, byte Menge)>? kraeuterAenderungen)
    {
        bool bodenNeu = bodenAenderungen != null && bodenAenderungen.Count > 0;
        bool kraeuterNeu = kraeuterAenderungen != null && kraeuterAenderungen.Count > 0;
        if (!bodenNeu && !kraeuterNeu) return;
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
        TERRAIN_CACHE[mapId] = new TerrainCacheEintrag { Version = version, Boeden = boeden, Kraeuter = kraeuter, Steine = e.Steine };
    }

    // Jeden Tick: kahlgefressene Erde, deren Erholungszeit um ist, wird wieder Gras (ohne
    // Kräuter, die wachsen danach normal nach) und bleibt geschont (Schonung), bis es einmal voll ist.
    // Hat der Editor die Kachel inzwischen umgestaltet, verfällt der Eintrag nur.
    // Rückgabe: Zahl der fälligen Zeilen (für die Messpunkte).
    private static int BodenErholen(ReducerContext ctx, long jetzt, Dictionary<uint, long> pausiert)
    {
        var faellig = new List<Erholung>(ctx.Db.Erholung.FaelligAbUs.Filter(new Bound<long>(long.MinValue, jetzt)));
        if (faellig.Count == 0) return 0;

        var proKarte = new Dictionary<uint, List<(int Idx, byte Boden)>>();
        foreach (var e in faellig)
        {
            if (pausiert.TryGetValue((uint)(e.TileId >> 32), out long seit))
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
            NachwachsenPlanen(ctx, e.TileId, jetzt);
            if (ctx.Db.Schonung.TileId.Find(e.TileId) == null) ctx.Db.Schonung.Insert(new Schonung { TileId = e.TileId });
            if (!proKarte.TryGetValue(t.MapId, out var liste)) proKarte[t.MapId] = liste = new();
            liste.Add((t.X + t.Y * WELT_BREITE, t.Boden));
        }
        foreach (var (mapId, liste) in proKarte) BodenCachePatchen(ctx, mapId, liste);
        return faellig.Count;
    }

    // Gleiche Regel wie IstBegehbar (BodenBegehbar), nur aus dem Cache bzw. der Tick-lokalen Kopie.
    private static bool Begehbar(byte[] boeden, int x, int y)
    {
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return false;
        byte b = boeden[x + y * WELT_BREITE];
        return b == BODEN_UNBEKANNT || BodenBegehbar(b);
    }

    // Ein NPC pro Kachel: belegt zählt NPCs je Kachel (x + y*WELT_BREITE, gesättigt bei 255);
    // null = Belegung ignorieren. Spieler zählen nicht. Steht ein NPC schon auf einer belegten
    // Kachel (Altbestand, Editor-Einzelplatzierung), darf er sie verlassen.
    private static bool Frei(byte[] boeden, byte[]? belegt, int x, int y) =>
        Begehbar(boeden, x, y) && (belegt == null || belegt[x + y * WELT_BREITE] == 0);

    private static void Belegen(byte[] belegt, int x, int y)
    {
        int idx = x + y * WELT_BREITE;
        if (belegt[idx] < byte.MaxValue) belegt[idx]++;
    }

    private static void Freigeben(byte[] belegt, int x, int y)
    {
        int idx = x + y * WELT_BREITE;
        if (belegt[idx] > 0) belegt[idx]--;
    }

    // Für Reducer außerhalb des Ticks (Editor, Spawn): Belegung aus den Npc-Zeilen der Karte.
    private static byte[] BelegungLaden(ReducerContext ctx, uint mapId)
    {
        var belegt = new byte[WELT_BREITE * WELT_HOEHE];
        foreach (var n in ctx.Db.Npc.MapId.Filter(mapId))
            if (n.PosX >= 0 && n.PosX < WELT_BREITE && n.PosY >= 0 && n.PosY < WELT_HOEHE) Belegen(belegt, n.PosX, n.PosY);
        return belegt;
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
        public byte[]       Boeden = Array.Empty<byte>(); // aus BodenKarte (Cache)
        public List<(int Idx, byte Boden)> BodenAenderungen = new(); // Überweidung in diesem Tick
        public byte[]       Kraeuter = Array.Empty<byte>(); // aus KraeuterKarte (Cache)
        public List<(int Idx, byte Menge)> KraeuterAenderungen = new(); // gefressen in diesem Tick
        public byte[]       Belegt = new byte[WELT_BREITE * WELT_HOEHE]; // NPCs je Kachel (Frei/Belegen)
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
        public Dictionary<ulong, Gruppe> Gruppen = new();   // nur Gruppen mit lebenden Mitgliedern (NpcSterben pflegt Anzahl)
        public Dictionary<ulong, (short X, short Y, byte Art)> Baue = new(); // GruppeId -> Bau (Tabelle Bau)
        public int          UmwegBudget = UMWEG_BUDGET_TICK; // A*-Knoten, die in diesem Tick noch erlaubt sind
        // Kultivierung der Menschen (Kultivierung.cs): NpcId -> Zeile, nur auf Karten mit Menschen geladen.
        public Dictionary<ulong, Kultivierung> Qi = new();
        public HashSet<ulong> QiGeaendert = new();
        public HashSet<ulong> QiNeu = new(); // Bestand ohne Zeile, beim Laden nachgerüstet
        // Charakterzüge (Charakterzuege.cs): Profil pro erwachtem Menschen (NpcIndex -> Profil, ProfilVon),
        // Aura-Bits pro NPC und "Tiere vertrauen ihm" - leer, solange es keine gibt.
        // Profile/HatProfil: Array statt Dictionary, ProfilVon gibt eine Referenz zurück (keine Kopie pro Abfrage).
        public NpcVerhalten[] Profile = Array.Empty<NpcVerhalten>();
        public bool[]       HatProfil = Array.Empty<bool>();
        public byte[]       Zug = Array.Empty<byte>(); // Charakterzug erwachter Menschen (ProfilVon -> MENSCH_ZUG_PROFIL)
        public ushort[]     Aura = Array.Empty<ushort>();
        public bool[]       Vertraut = Array.Empty<bool>();
        public byte[]       Steine = Array.Empty<byte>(); // Spirit Stones pro Kachel (SteineKarte, Cache)
        // Fähigkeits-Bits erwachter Menschen (FAEHIG_*, ZuegeAnwenden) - die Zweige fragen ein Array statt
        // jedes Mal Kultivierungszeile und Zugwirkung nachzuschlagen. Leer, solange niemand erwacht ist.
        public ushort[]     Faehig = Array.Empty<ushort>();
        // Pro Tick vorberechnet (KultivierungLaden), damit nicht jeder Mensch seine Umgebung absucht:
        public List<int>    Empfaenger = new();  // Menschen, die Qi empfangen können (Spendensuche)
        public List<int>    Angegriffen = new(); // Menschen mit aktivem Alarm (HeldenAlarm); NpcGreiftNpcAn ergänzt
        // Herrschaft (Herrschaft.cs), nur auf Karten mit Menschen geladen:
        public Dictionary<ulong, ulong> LehenVon = new();     // Familie (GruppeId) -> Herrscher (NpcId)
        public HashSet<ulong> LehenGeaendert = new();          // zu schreibende Lehen-Zeilen
        public HashSet<ulong> LehenGeloescht = new();
        public Dictionary<ulong, int> Oberhaupt = new();       // Familie -> Index ihres Oberhaupts
        public Dictionary<ulong, ulong> Herausgefordert = new(); // Oberhaupt (NpcId) -> herausfordernder Herrscher
        public long         Jetzt;               // Spielzeit dieses Ticks
        public ulong        Tick;                // Tick-Nummer (Meditationsblöcke)
    }

    // Pro Tick aus den Mitgliedern berechnet: Mittelpunkt (Zusammenhalt) und Alarm (Verteidigung).
    private sealed class Gruppe
    {
        public byte  Art;
        public int   Anzahl;
        public long  SummeX, SummeY;
        public ulong FeindNpcId, FeindSpielerId;
        public long  FeindBisUs;
        public int MitteX => (int)(SummeX / Anzahl);
        public int MitteY => (int)(SummeY / Anzahl);
    }

    private static KartenZustand? KarteLaden(ReducerContext ctx, uint mapId, long jetzt, ulong tick)
    {
        var npcs = new List<Npc>(ctx.Db.Npc.MapId.Filter(mapId));
        if (npcs.Count == 0) return null;
        Messpunkt($"laden_npc K{mapId} ({npcs.Count})");

        var zustaende = new Dictionary<ulong, NpcZustand>();
        foreach (var z in ctx.Db.NpcZustand.MapId.Filter(mapId)) zustaende[z.NpcId] = z;
        Messpunkt($"laden_zustand K{mapId}");

        int n = npcs.Count;
        var k = new KartenZustand
        {
            MapId            = mapId,
            Boeden           = BodenKarte(ctx, mapId),
            Kraeuter         = KraeuterKarte(ctx, mapId),
            Steine           = SteineKarte(ctx, mapId),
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
            Jetzt            = jetzt,
            Tick             = tick,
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
            if (npc.PosX >= 0 && npc.PosX < WELT_BREITE && npc.PosY >= 0 && npc.PosY < WELT_HOEHE) Belegen(k.Belegt, npc.PosX, npc.PosY);
            k.IndexVonId[npc.NpcId] = i;
            if (npc.Art < NPC_ARTEN) k.ArtAnzahl[npc.Art]++;

            var zi = k.Zustand[i];
            if (zi.GruppeId != 0)
            {
                if (!k.Gruppen.TryGetValue(zi.GruppeId, out var g)) k.Gruppen[zi.GruppeId] = g = new Gruppe { Art = npc.Art };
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
        foreach (var b in ctx.Db.Bau.MapId.Filter(mapId)) k.Baue[b.GruppeId] = (b.X, b.Y, b.Art);
        Messpunkt($"laden_raster K{mapId}");
        KultivierungLaden(ctx, k);
        Messpunkt($"laden_aufbau K{mapId}");
        return k;
    }

    private static List<Player> OnlineSpieler(ReducerContext ctx, uint mapId)
    {
        var liste = new List<Player>();
        foreach (var sp in ctx.Db.Player.MapId.Filter(mapId))
            if (sp.Online) liste.Add(sp);
        return liste;
    }

    // Rückgabe (geschriebene Npc-Zeilen, NpcZustand-Updates, NpcZustand-Inserts) - für die Messpunkte.
    private static (int Npc, int Zustand, int Neu) ZustandSpeichern(ReducerContext ctx, KartenZustand k)
    {
        int npc = 0, zustand = 0, neu = 0;
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i]) continue;
            if (k.Npcs[i].GruppeId != k.Zustand[i].GruppeId)
            {
                k.Npcs[i].GruppeId = k.Zustand[i].GruppeId; // Gruppenwechsel, Teilung, Altbestand ohne Spiegel
                k.NpcGeaendert[i] = true;
            }
            if (k.NpcGeaendert[i]) { ctx.Db.Npc.NpcId.Update(k.Npcs[i]); npc++; }
            if (k.ZustandNeu[i]) { EinfuegenGeprueft("NpcZustand", k.Zustand[i].NpcId, () => ctx.Db.NpcZustand.Insert(k.Zustand[i])); neu++; }
            else if (k.ZustandGeaendert[i]) { ctx.Db.NpcZustand.NpcId.Update(k.Zustand[i]); zustand++; }
        }
        KultivierungSpeichern(ctx, k);
        HerrschaftSpeichern(ctx, k);
        return (npc, zustand, neu);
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
            ZielX                 = 0,
            ZielY                 = 0,
        };
    }

    private static int Cheb(int ax, int ay, int bx, int by) => Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by));

    // Diagnose (12.12.2026): ein Insert mit schon vorhandenem Schlüssel ließ jeden NpcTick scheitern - und mit
    // ihm die ganze Transaktion. Hier wird der Fall mit Tabelle und Schlüssel geloggt und übersprungen.
    private static void EinfuegenGeprueft(string tabelle, ulong schluessel, Action einfuegen)
    {
        try { einfuegen(); }
        catch (Exception e) { Log.Warn($"Insert übersprungen: {tabelle} #{schluessel} ({e.GetType().Name}: {e.Message})"); }
    }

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
    private static Npc NpcEinfuegen(ReducerContext ctx, uint mapId, byte art, short x, short y,
        long jetzt, bool verteilt, ulong gruppeId = 0, bool gruendetGruppe = false, double qiBegabtChance = QI_BEGABT_CHANCE)
    {
        ushort hp = NPC_HP[art];
        var npc = ctx.Db.Npc.Insert(new Npc
        {
            NpcId     = 0, // AutoInc
            MapId     = mapId,
            Art       = art,
            PosX      = x,
            PosY      = y,
            Hp        = hp,
            HpMaximum = hp,
            GruppeId  = gruendetGruppe ? 0 : gruppeId, // Gründer: eigene NpcId erst nach dem Insert bekannt
        });
        if (gruendetGruppe) { npc.GruppeId = npc.NpcId; ctx.Db.Npc.NpcId.Update(npc); }
        ctx.Db.NpcZustand.Insert(ZustandInitial(ctx, npc.NpcId, mapId, art, jetzt, verteilt,
            gruendetGruppe ? npc.NpcId : gruppeId));
        if (art == (byte)NpcArt.Mensch)
            EinfuegenGeprueft("Kultivierung (Geburt)", npc.NpcId, () => ctx.Db.Kultivierung.Insert(KultivierungInitial(ctx, npc.NpcId, mapId, qiBegabtChance)));
        return npc;
    }

    // Einziger Weg, einen NPC zu löschen - räumt NpcZustand und Kultivierung immer mit ab.
    private static void NpcEntfernen(ReducerContext ctx, ulong npcId)
    {
        ctx.Db.Npc.NpcId.Delete(npcId);
        ctx.Db.NpcZustand.NpcId.Delete(npcId);
        ctx.Db.Kultivierung.NpcId.Delete(npcId);
        KultivierungVergessen(npcId);
        ZugVergessen(npcId);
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
        Freigeben(k.Belegt, npc.PosX, npc.PosY);
        // Gruppengröße aktuell halten: Rudelteilung und Bauverfall (BaueVerfallen) lesen sie im selben Tick.
        ulong gid = k.Zustand[i].GruppeId;
        if (gid != 0 && k.Gruppen.TryGetValue(gid, out var g))
        {
            g.Anzahl--; g.SummeX -= npc.PosX; g.SummeY -= npc.PosY;
            if (g.Anzahl <= 0) k.Gruppen.Remove(gid);
        }
        NpcEntfernen(ctx, npc.NpcId);
    }

    // ---------------------------------------------------------------- NpcTick (1 s)

    [SpacetimeDB.Reducer]
    public static void NpcTick(ReducerContext ctx, NpcTickTimer timer)
    {
        var uhr = UhrLesen(ctx);
        // Sicherheitsnetz: SimulationPausieren entfernt den Timer schon; ein noch ausstehender
        // Aufruf oder eine wieder aufgetauchte Timer-Zeile ändert nichts an der Spielzeit.
        if (uhr.Pausiert)
        {
            NpcTimerEntfernen(ctx);
            return;
        }
        uhr.Tick++;
        uhr.ZeitUs += SIM_TICK_US;
        ctx.Db.SimUhr.Id.Update(uhr);
        TimerAbgleichen(ctx, timer, uhr.Faktor);
        ProfileAbgleichenEinmal(ctx);
        long jetzt = uhr.ZeitUs;
        ulong tick = uhr.Tick;

        // Etwa alle 30 s echter Zeit zwei aufeinanderfolgende Ticks vermessen (Messpunkt). Alle Ticks
        // machen dieselbe Arbeit, seit Nachwachsen/Erholung jeden Tick laufen; zwei Stichproben glätten.
        ulong messRest = tick % (30UL * Math.Max((byte)1, uhr.Faktor));
        MESSTICK = messRest <= 1;
        // Nur der erste Tick des Messpaars, damit der zweite die Phasen unverfälscht misst.
        ZWEIGTICK = messRest == 0 && ZWEIG_MESSUNGEN < ZWEIG_MESSTICKS;
        if (ZWEIGTICK) ZWEIG_MESSUNGEN++;
        if (MESSTICK) Log.Info("NpcTick Start");

        // Einzeln pausierte Karten (KartePausieren): kein Tick, ihre fälligen Nachwachs-/Erholungszeilen
        // werden geparkt statt verarbeitet. Karte -> Pausenbeginn.
        var pausiert = new Dictionary<uint, long>();
        foreach (var map in ctx.Db.WorldMeta.Iter())
            if (map.Pausiert) pausiert[map.MapId] = map.PausiertSeitUs;

        int nachgewachsen = RessourcenNachwachsen(ctx, jetzt, pausiert);
        Messpunkt($"nachwachsen ({nachgewachsen} fällig)");
        int erholt = BodenErholen(ctx, jetzt, pausiert);
        Messpunkt($"erholung ({erholt} fällig)");
        int gesamt = 0;
        foreach (var map in ctx.Db.WorldMeta.Iter())
            if (!map.Pausiert) gesamt += KarteTicken(ctx, map.MapId, jetzt, tick);
        if (MESSTICK) Log.Info($"NpcTick Ende: {gesamt} NPCs");
        MESSTICK = false;
        ZWEIGTICK = false;
    }

    private static int KarteTicken(ReducerContext ctx, uint mapId, long jetzt, ulong tick)
    {
        var k = KarteLaden(ctx, mapId, jetzt, tick);
        if (k == null)
        {
            BaueAufloesen(ctx, mapId); // letzte Tiere z. B. im Editor gelöscht: Baue zerfallen trotzdem
            LetzteVerlaufszeileLeer(ctx, mapId, jetzt);
            return 0;
        }
        if (ZWEIGTICK)
        {
            // Eichung: 100 Zeilen ohne Arbeit dazwischen = Kosten einer Logzeile, zieht das Skript ab.
            for (int e = 0; e < 100; e++) Log.Info($"NpcZweig eichung {NpcArt.Mensch} {(e < 0 ? 1 : 0)} {(byte)e}");
            Log.Info($"NpcZweig Start K{mapId}");
            for (int i = 0; i < k.Npcs.Length; i++)
                if (!k.Tot[i])
                {
                    SCHRITTE = i % ZWEIG_STICHPROBE == 0;
                    NpcHandeln(ctx, k, i, jetzt);
                    SCHRITTE = false;
                    ZweigMesspunkt(k, i);
                }
        }
        else
        {
            for (int i = 0; i < k.Npcs.Length; i++)
                if (!k.Tot[i]) NpcHandeln(ctx, k, i, jetzt);
        }
        Messpunkt($"handeln K{mapId}");
        VerhaltenZaehlen(k, jetzt);
        Messpunkt($"verhalten_zaehlen K{mapId}");
        OekoKarte(ctx, k, jetzt, tick);
        var (npcGeschrieben, zustandGeschrieben, zustandNeu) = ZustandSpeichern(ctx, k);
        Messpunkt($"speichern K{mapId} ({npcGeschrieben} npc, {zustandGeschrieben} zustand, {zustandNeu} neu)");
        int terrain = k.BodenAenderungen.Count + k.KraeuterAenderungen.Count;
        TerrainAenderungenSpeichern(ctx, k);
        Messpunkt($"terrain K{mapId} ({terrain} Änderungen)");
        EinblickeSchreiben(ctx, k, jetzt);
        // Einmal pro Spielminute Bestand loggen und in OekoVerlauf schreiben.
        if (NeueVerlaufsMinute(k.MapId, jetzt)) VerlaufSchreiben(ctx, k, jetzt);
        Messpunkt($"einblick_verlauf K{mapId}");
        return k.Lebend;
    }

    // Ein Entscheidungsschritt pro NPC und Tick, in fester Priorität: Alarm (auch Held) -> kämpfende Gruppe:
    // zusammenrücken -> Bedrohung fliehen ->
    // hungrig jagen -> Rudeljagd -> hungrig Kräuter fressen/suchen -> Streifzug -> Bausuche -> zum Bau
    // (paarungsbereit) -> herausfordern (Herrscher) -> Qi spenden -> Zusammenhalt -> heilen -> Leerlauf der Charakterzüge -> meditieren ->
    // mit WanderChance wandern.
    private static void NpcHandeln(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        ref readonly var p = ref ProfilVon(k, i); // Artprofil, angepasst nach Charakterzug und Auren (Narr in der Nähe: später hungrig)
        bool hungrig = IstHungrig(p, k.Zustand[i], jetzt);
        k.Aktionen[i] = (byte)Aktion.Nichts;
        Schritt("profil");

        // Alarm: die eigene Gruppe (oder der NPC selbst) wurde angegriffen. Kämpfer (Schaden > 0)
        // stellen den Angreifer, alle anderen fliehen vor ihm - überstimmt die normale Flucht,
        // so verteidigt z. B. ein Wolfsrudel ein Mitglied gegen einen Spieler.
        var feind = AlarmZiel(k, i, jetzt);
        Schritt("alarm");
        if (!feind.Gefunden) feind = HeldenAlarm(k, i, jetzt); // Held: hilft jedem angegriffenen Menschen
        Schritt("heldenalarm");
        if (!feind.Gefunden) feind = HerrschaftsAlarm(k, i, jetzt); // Familien einer Herrschaft verteidigen einander
        if (feind.Gefunden)
        {
            k.Aktionen[i] = (byte)(p.Schaden > 0 ? Aktion.AlarmAngriff : Aktion.AlarmFlucht);
            if (p.Schaden > 0 && Beschuetzen(ctx, k, i, feind, jetzt)) return; // Fürsorger stellt sich dazwischen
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
        // Die Gruppe kämpft, der Feind ist aber außer Reichweite: Kämpfer rücken zusammen.
        if (p.Schaden > 0 && KampfSammeln(ctx, k, i, jetzt)) { k.Aktionen[i] = (byte)Aktion.KampfSammeln; return; }
        Schritt("kampfsammeln");

        var bedrohung = NaechstesZiel(k, i, p.BedrohungMaske, p.FliehtVorSpielern, p.Wahrnehmungsradius, ohneVertraute: true);
        Schritt("bedrohung");
        if (bedrohung.Gefunden)
        {
            k.Aktionen[i] = (byte)Aktion.Flucht;
            Laufen(ctx, k, i, bedrohung.X, bedrohung.Y, weg: true, sprint: true, jetzt);
            return;
        }

        if (hungrig && p.BeuteMaske != 0 && (p.Ernaehrung == Ernaehrung.Fleisch || p.Ernaehrung == Ernaehrung.Alles))
        {
            var beute = NaechstesZiel(k, i, p.BeuteMaske, p.GreiftSpielerAn, p.Wahrnehmungsradius, deckung: true);
            if (beute.Gefunden)
            {
                k.Aktionen[i] = (byte)Aktion.Jagd;
                if (beute.NpcIndex >= 0) RudelzielMelden(k, i, beute.NpcIndex, jetzt);
                var vorher = k.Npcs[i];
                var ausdauerVorher = AusdauerJetzt(p, k.Zustand[i], jetzt, out _);
                Laufen(ctx, k, i, beute.X, beute.Y, weg: false, sprint: true, jetzt);
                JagdZaehlen(k, i, Cheb(vorher.PosX, vorher.PosY, beute.X, beute.Y), vorher.PosX, vorher.PosY, beute.NpcIndex, ausdauerVorher);
                ZielAngreifenWennNah(ctx, k, i, beute, jetzt);
                return;
            }
        }

        Schritt("jagd");
        // Rudeljagd: ein Mitglied jagt gerade -> mitlaufen, auch satt (sonst steht der Rest beim
        // Riss zu weit weg, um mitzufressen - Insel-Versuch: zwei von vier Wölfen nie satt).
        if (Rudeljagd(ctx, k, i, p, jetzt)) { k.Aktionen[i] = (byte)Aktion.Rudeljagd; return; }
        Schritt("rudeljagd");

        if (hungrig && (p.Ernaehrung == Ernaehrung.Pflanzen || p.Ernaehrung == Ernaehrung.Alles))
        {
            if (KraeuterFressen(ctx, k, i, jetzt)) { k.Aktionen[i] = (byte)Aktion.Fressen; return; }
            Schritt("kraeuterfressen");
            if (FutterSuchen(k, i, out int fx, out int fy))
            {
                k.Aktionen[i] = (byte)Aktion.FutterSuche;
                // Gefressen wird nur auf der eigenen Kachel - also drauftreten. Ohne betreten
                // blieben Pflanzenfresser neben dem Futter stehen und verhungerten (Langzeittest:
                // 700 Hasen am Limit verhungernd neben vollem Wald).
                Laufen(ctx, k, i, fx, fy, weg: false, sprint: false, jetzt, betreten: true);
                return;
            }
        }

        // Hungrig, aber nichts in Sicht: gezielt auf Streifzug gehen statt nur gelegentlich zu
        // wandern - sonst finden Jäger ihre Beute kaum (Langzeittest: Wölfe verhungerten).
        // In Gruppen streift nur der Gründer, der Rest folgt über den Zusammenhalt.
        Schritt("futtersuchen");
        if (hungrig && p.WandertBeiLeerlauf && Streifzug(ctx, k, i, jetzt)) { k.Aktionen[i] = (byte)Aktion.Streifzug; return; }
        Schritt("streifzug");

        // Gruppe ohne Bau (frisch abgespalten, neu gebildet, Bau übermalt): alle Mitglieder ziehen zu
        // einem freien Bauplatz, dort wird gegraben. Ersetzt das Abwandern aus dem Gedränge - das staute
        // die Wölfe an der Küste, wo sie sich gegenseitig die Fortpflanzung sperrten (08.12.2026).
        if (BauSuchen(ctx, k, i, p, jetzt)) { k.Aktionen[i] = (byte)Aktion.BauSuchen; return; }
        Schritt("bausuchen");

        // Paarungsbereit (also satt): zum eigenen Bau gehen und dort auf die Fortpflanzungsprüfung warten.
        if (ZumBau(ctx, k, i, p, jetzt)) { k.Aktionen[i] = (byte)Aktion.ZumBau; return; }
        Schritt("zumbau");

        // Regierender Herrscher: Oberhäupter fremder Familien in Reichweite herausfordern (Herrschaft.cs).
        if (Herausfordern(ctx, k, i, hungrig, jetzt)) return;

        // Sammelfähige Menschen mit genug Qi gehen zu einem Empfänger und spenden (Kultivierung.cs) - vor dem
        // Zusammenhalt, sonst zöge der den Spender unterwegs zurück.
        if (KultivierungSpenden(ctx, k, i, hungrig, jetzt)) return;
        Schritt("spenden");

        // Zusammenhalt: zu weit vom Gruppenmittelpunkt entfernt -> zurück zur Gruppe.
        var gid = k.Zustand[i].GruppeId;
        if (gid != 0 && k.Gruppen.TryGetValue(gid, out var gruppe) && gruppe.Anzahl > 1 && !OhneZusammenhalt(k, i))
        {
            var n = k.Npcs[i];
            if (Cheb(n.PosX, n.PosY, gruppe.MitteX, gruppe.MitteY) > GRUPPEN_RADIUS)
            {
                k.Aktionen[i] = (byte)Aktion.Zusammenhalt;
                Laufen(ctx, k, i, gruppe.MitteX, gruppe.MitteY, weg: false, sprint: false, jetzt);
                return;
            }
        }

        Schritt("zusammenhalt");
        // Charakterzüge im Leerlauf: Fürsorger heilt, Narr ist unberechenbar, Entdecker zieht umher.
        if (Heilen(ctx, k, i, hungrig, jetzt)) return;
        Schritt("heilen");
        if (ZugLeerlauf(ctx, k, i, hungrig, jetzt)) return;
        Schritt("zugleerlauf");

        // Satt und untätig: sammelfähige Menschen meditieren statt zu wandern.
        if (KultivierungMeditieren(ctx, k, i, hungrig, jetzt)) return;
        Schritt("meditieren");

        if (p.WandertBeiLeerlauf && ctx.Rng.NextDouble() < p.WanderChance)
        {
            var n = k.Npcs[i];
            if (ZufaelligerSchritt(ctx, k.Boeden, k.Belegt, n.PosX, n.PosY, out short wx, out short wy))
            {
                k.Aktionen[i] = (byte)Aktion.Wandern;
                Bewegen(k, i, wx, wy);
            }
        }
    }

    // Gruppenmitglied, dessen Gründer noch führt? Dann folgt es über den Zusammenhalt.
    private static bool FolgtGruender(KartenZustand k, int i)
    {
        if (OhneZusammenhalt(k, i)) return false; // Entdecker streift selbst
        var z = k.Zustand[i];
        return z.GruppeId != 0 && z.GruppeId != k.Npcs[i].NpcId && k.IndexVonId.TryGetValue(z.GruppeId, out int gruender)
            && !k.Tot[gruender] && k.Zustand[gruender].GruppeId == z.GruppeId;
    }

    // ---------------------------------------------------------------- Baue

    // Gewählter Bauplatz je Gruppe ohne Bau (Modulspeicher wie RUDELZIELE - geht bei Publish/Rollback
    // verloren, dann wird eben neu gesucht). X < 0: zuletzt nichts gefunden, bis BisUs nicht erneut suchen.
    private static readonly Dictionary<ulong, (short X, short Y, long BisUs)> BAUZIELE = new();

    private static void BauzieleAufraeumen(long jetzt)
    {
        List<ulong>? alt = null;
        foreach (var e in BAUZIELE) if (e.Value.BisUs <= jetzt) (alt ??= new()).Add(e.Key);
        if (alt != null) foreach (var gid in alt) BAUZIELE.Remove(gid);
    }

    // Ein Bau belegt die Kacheln Bau.X .. Bau.X + Breite - 1 in Zeile Bau.Y: Hasen-/Wolfsbau eine,
    // das Langhaus der Menschen zwei (2x1). Die Tabelle Bau speichert nur die linke Kachel.
    private static int BauBreite(byte art) => art < NPC_ARTEN ? Math.Max(1, (int)NPC_VERHALTEN[art].BauBreite) : 1;

    // Tschebyschew-Abstand von (x, y) zur nächsten Kachel des Baus ("am Bau" = höchstens BAU_RADIUS).
    private static int ChebZumBau(int x, int y, int bauX, int bauY, byte art)
    {
        int rechts = bauX + BauBreite(art) - 1;
        int dx = x < bauX ? bauX - x : x > rechts ? x - rechts : 0;
        return Math.Max(dx, Math.Abs(y - bauY));
    }

    // Tragen noch alle Kacheln des Baus seinen Boden? (Der Editor kann eine übermalt haben.)
    private static bool BauIntakt(byte[] boeden, int x, int y, byte art)
    {
        if (art >= NPC_ARTEN || y < 0 || y >= WELT_HOEHE) return false;
        byte bauBoden = (byte)NPC_VERHALTEN[art].BauBoden;
        for (int b = 0; b < BauBreite(art); b++)
            if (x + b < 0 || x + b >= WELT_BREITE || boeden[x + b + y * WELT_BREITE] != bauBoden) return false;
        return true;
    }

    // Darf hier (linke Kachel x, y) ein Bau dieser Art entstehen? Passender Boden unter allen Kacheln und
    // kein Bau derselben Art näher als BauAbstand - gelesen aus dem Boden-Array, so zählen auch frisch
    // gegrabene Baue dieses Ticks.
    private static bool BauplatzFrei(byte[] boeden, int x, int y, in NpcVerhalten p)
    {
        int breite = Math.Max(1, (int)p.BauBreite);
        if (x < 0 || x + breite > WELT_BREITE || y < 0 || y >= WELT_HOEHE) return false;
        for (int b = 0; b < breite; b++)
            if (boeden[x + b + y * WELT_BREITE] != (byte)p.GraebtAuf) return false;
        int r = p.BauAbstand - 1;
        byte bau = (byte)p.BauBoden;
        for (int yy = Math.Max(0, y - r); yy <= Math.Min(WELT_HOEHE - 1, y + r); yy++)
        for (int xx = Math.Max(0, x - r); xx <= Math.Min(WELT_BREITE - 1, x + breite - 1 + r); xx++)
            if (boeden[xx + yy * WELT_BREITE] == bau) return false;
        return true;
    }

    // Gruppe ohne Bau: Bauplatz wählen (eigene Kachel oder der nächste von BAUSUCHE_VERSUCHE Zufalls-
    // kandidaten im Umkreis 3·BauAbstand, mindestens 16), alle Mitglieder laufen hin, wer ankommt, gräbt.
    // Der Platz wird beim Graben erneut geprüft (inzwischen kann daneben ein anderer Bau entstanden sein).
    private static bool BauSuchen(ReducerContext ctx, KartenZustand k, int i, in NpcVerhalten p, long jetzt)
    {
        var n = k.Npcs[i];
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || p.Wurfgroesse == 0 || p.BauAbstand <= 0 || k.Baue.ContainsKey(gid)) return false;

        // Familie einer Herrschaft: dichter bauen, gesucht wird um das Langhaus des Herrschers (Herrschaft.cs).
        var pb = p;
        int mx = n.PosX, my = n.PosY;
        HerrschaftsBauplatz(k, gid, ref pb, ref mx, ref my);

        if (!BAUZIELE.TryGetValue(gid, out var ziel) || ziel.BisUs <= jetzt)
        {
            int besteX = -1, besteY = -1, besteDistanz = int.MaxValue;
            if (BauplatzFrei(k.Boeden, n.PosX, n.PosY, pb)) { besteX = n.PosX; besteY = n.PosY; besteDistanz = Cheb(mx, my, n.PosX, n.PosY); }
            int radius = Math.Max(3 * pb.BauAbstand, 16);
            for (int v = 0; v < BAUSUCHE_VERSUCHE && besteDistanz > 0; v++)
            {
                double winkel = ctx.Rng.NextDouble() * Math.PI * 2;
                int d = ctx.Rng.Next(1, radius + 1);
                int x = mx + (int)Math.Round(Math.Cos(winkel) * d), y = my + (int)Math.Round(Math.Sin(winkel) * d);
                int dist = Cheb(mx, my, x, y);
                if (dist >= besteDistanz || !BauplatzFrei(k.Boeden, x, y, pb)) continue;
                besteX = x; besteY = y; besteDistanz = dist;
            }
            if (besteX < 0)
            {
                BAUZIELE[gid] = (-1, -1, jetzt + BAUSUCHE_PAUSE_S * US_PRO_S);
                return false;
            }
            ziel = ((short)besteX, (short)besteY, jetzt + BAUZIEL_S * US_PRO_S);
            BAUZIELE[gid] = ziel;
        }
        if (ziel.X < 0) return false; // Suche ruht: normal weiterleben (Wandern bringt neue Kandidaten)

        if (ChebZumBau(n.PosX, n.PosY, ziel.X, ziel.Y, n.Art) <= 1)
        {
            if (BauplatzFrei(k.Boeden, ziel.X, ziel.Y, pb)) BauGraben(ctx, k, gid, n.Art, ziel.X, ziel.Y);
            BAUZIELE.Remove(gid); // gegraben oder Platz inzwischen vergeben -> im nächsten Tick neu suchen
            k.AktZielGesetzt[i] = true; k.AktZielX[i] = ziel.X; k.AktZielY[i] = ziel.Y;
            return true;
        }
        Laufen(ctx, k, i, ziel.X, ziel.Y, weg: false, sprint: false, jetzt);
        return true;
    }

    // Kacheln werden zum Bau: Boden Hasenbau/Wolfsbau/Langhaus, Kräuter und Holz weg (Bau trägt nichts).
    private static void BauGraben(ReducerContext ctx, KartenZustand k, ulong gid, byte art, short x, short y)
    {
        var p = NPC_VERHALTEN[art];
        for (int b = 0; b < BauBreite(art); b++)
        {
            short bx = (short)(x + b);
            ulong tileId = WorldTileId(k.MapId, bx, y);
            var tile = ctx.Db.WorldTile.TileId.Find(tileId);
            if (tile == null) continue;
            var t = tile.Value;
            t.Boden = (byte)p.BauBoden;
            t.KraeuterMenge = 0;
            t.Holz = 0;
            ctx.Db.WorldTile.TileId.Update(t);
            ctx.Db.Nachwuchs.TileId.Delete(tileId);
            ctx.Db.Erholung.TileId.Delete(tileId);
            ctx.Db.Schonung.TileId.Delete(tileId);
            BodenAendern(k, bx, y, t.Boden);
            int idx = bx + y * WELT_BREITE;
            if (k.Kraeuter[idx] != 0) KraeuterAendern(k, idx, 0);
        }
        EinfuegenGeprueft("Bau", gid, () => ctx.Db.Bau.Insert(new Bau { GruppeId = gid, MapId = k.MapId, Art = art, X = x, Y = y }));
        k.Baue[gid] = (x, y, art);
        Verhalten(k.MapId).BaueGegraben[art]++;
    }

    // Paarungsbereit und die Gruppe hat einen Bau: hingehen; steht der NPC schon in BAU_RADIUS, dort
    // warten, bis die Fortpflanzungsprüfung (FORTPFLANZUNG_TAKT) greift.
    private static bool ZumBau(ReducerContext ctx, KartenZustand k, int i, in NpcVerhalten p, long jetzt)
    {
        var n = k.Npcs[i];
        if (n.Art >= NPC_ARTEN || !Fortpflanzungsbereit(p, k.Zustand[i], jetzt)) return false;
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || !k.Baue.TryGetValue(gid, out var bau)) return false;
        if (ChebZumBau(n.PosX, n.PosY, bau.X, bau.Y, bau.Art) > BAU_RADIUS) Laufen(ctx, k, i, bau.X, bau.Y, weg: false, sprint: false, jetzt);
        else { k.AktZielGesetzt[i] = true; k.AktZielX[i] = bau.X; k.AktZielY[i] = bau.Y; }
        return true;
    }

    // Bau-Kachel zurück zum Boden, auf dem gegraben wurde - nur, wenn sie noch Bau ist (der Editor kann
    // sie übermalt haben). Liefert die geänderte WorldTile-Zeile oder null; der Aufrufer pflegt den Cache.
    private static WorldTile? BauKachelZurueck(ReducerContext ctx, uint mapId, short x, short y, byte art, long jetzt)
    {
        if (art >= NPC_ARTEN) return null;
        var p = NPC_VERHALTEN[art];
        ulong tileId = WorldTileId(mapId, x, y);
        var tile = ctx.Db.WorldTile.TileId.Find(tileId);
        if (tile == null || tile.Value.Boden != (byte)p.BauBoden) return null;
        var t = tile.Value;
        t.Boden = (byte)p.GraebtAuf;
        ctx.Db.WorldTile.TileId.Update(t);
        NachwachsenPlanen(ctx, tileId, jetzt); // Kräuter/Holz wachsen normal nach
        return t;
    }

    // Alle Kacheln eines Baus zurück (BauKachelZurueck je Kachel); geänderte Kacheln landen in aenderungen.
    private static void BauKachelnZurueck(ReducerContext ctx, uint mapId, short x, short y, byte art, long jetzt,
        List<(int Idx, byte Boden)> aenderungen)
    {
        for (int b = 0; b < BauBreite(art); b++)
        {
            var t = BauKachelZurueck(ctx, mapId, (short)(x + b), y, art, jetzt);
            if (t != null) aenderungen.Add((x + b + y * WELT_BREITE, t.Value.Boden));
        }
    }

    // Ende von OekoKarte: Baue, deren Gruppe kein lebendes Mitglied mehr hat, zerfallen sofort; Baue,
    // deren Kachel der Editor übermalt hat, verfallen (die Gruppe sucht sich einen neuen) - beim Langhaus
    // wird die nicht übermalte Hälfte wieder zu Gras.
    private static void BaueVerfallen(ReducerContext ctx, KartenZustand k, long jetzt)
    {
        List<ulong>? weg = null;
        List<(int Idx, byte Boden)>? aenderungen = null;
        foreach (var (gid, bau) in k.Baue)
        {
            bool gruppeLebt = k.Gruppen.TryGetValue(gid, out var g) && g.Anzahl > 0;
            if (gruppeLebt && BauIntakt(k.Boeden, bau.X, bau.Y, bau.Art)) continue;
            (weg ??= new()).Add(gid);
            aenderungen ??= new();
            aenderungen.Clear();
            BauKachelnZurueck(ctx, k.MapId, bau.X, bau.Y, bau.Art, jetzt, aenderungen);
            foreach (var (idx, boden) in aenderungen) BodenAendern(k, idx % WELT_BREITE, idx / WELT_BREITE, boden);
            if (aenderungen.Count > 0 && bau.Art < NPC_ARTEN) Verhalten(k.MapId).BaueVerfallen[bau.Art]++;
        }
        if (weg == null) return;
        foreach (var gid in weg) { k.Baue.Remove(gid); ctx.Db.Bau.GruppeId.Delete(gid); }
    }

    // Außerhalb des Ticks (Karte geleert, Karte ohne NPCs): alle Baue der Karte zerfallen.
    private static void BaueAufloesen(ReducerContext ctx, uint mapId)
    {
        var baue = new List<Bau>(ctx.Db.Bau.MapId.Filter(mapId));
        if (baue.Count == 0) return;
        long jetzt = KartenJetzt(ctx, mapId);
        var aenderungen = new List<(int Idx, byte Boden)>();
        foreach (var b in baue)
        {
            ctx.Db.Bau.GruppeId.Delete(b.GruppeId);
            BauKachelnZurueck(ctx, mapId, b.X, b.Y, b.Art, jetzt, aenderungen);
        }
        BodenCachePatchen(ctx, mapId, aenderungen);
    }

    // Gruppen ab TeilenAb Tieren (Nachwuchs ist dazugekommen) teilen sich: die jüngere Hälfte zieht als neue
    // Gruppe los - ihr ältestes Mitglied wird Gründer - und sucht sich einen eigenen Bau (BauSuchen).
    // Der alte Bau bleibt bei der alten Gruppe.
    private static void RudelTeilen(KartenZustand k)
    {
        List<ulong>? volle = null;
        foreach (var (gid, g) in k.Gruppen)
            if (g.Art < NPC_ARTEN && g.Anzahl >= TeilenAbFuer(k, gid, g.Art)) (volle ??= new()).Add(gid);
        if (volle == null) return;

        var mitglieder = new Dictionary<ulong, List<int>>();
        foreach (var gid in volle) mitglieder[gid] = new List<int>();
        for (int i = 0; i < k.Npcs.Length; i++)
            if (!k.Tot[i] && mitglieder.TryGetValue(k.Zustand[i].GruppeId, out var liste)) liste.Add(i);

        var v = Verhalten(k.MapId);
        foreach (var gid in volle)
        {
            var liste = mitglieder[gid];
            liste.RemoveAll(j => k.Npcs[j].NpcId == gid); // der Gründer bleibt bei seiner Gruppe
            liste.Sort((a, b) => k.Zustand[b].GeburtUs.CompareTo(k.Zustand[a].GeburtUs)); // jüngste zuerst
            int gehen = (liste.Count + 1) / 2;
            if (gehen < 1 || gehen > liste.Count) continue;
            ulong neu = k.Npcs[liste[gehen - 1]].NpcId; // ältestes der Gehenden
            for (int t = 0; t < gehen; t++) GruppeWechseln(k, liste[t], neu);
            v.Teilungen[k.Npcs[liste[0]].Art]++;
            if (k.LehenVon.TryGetValue(gid, out ulong herr)) LehenSetzen(k, neu, herr); // die neue Familie bleibt in der Herrschaft
        }
    }

    // Läuft zum Streifzugziel in ZielX/ZielY, wählt bei Ankunft oder Blockade ein neues. Nur für
    // Einzelgänger und Gruppengründer.
    private static bool Streifzug(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        ref var z = ref k.Zustand[i];
        var n = k.Npcs[i];
        if (FolgtGruender(k, i)) return false; // Gründer führt: folgen

        bool zielGueltig = (z.ZielX != 0 || z.ZielY != 0) && Cheb(n.PosX, n.PosY, z.ZielX, z.ZielY) > 1;
        if (!zielGueltig)
        {
            // Pflanzenfresser wiegen alle Kandidaten nach den Kräutern rund ums Ziel ab und ziehen
            // zum vollsten - mit Zufallsrichtung liefen Hasen so oft zurück in die abgefressene
            // Menge wie aufs Futter zu und hockten in einer Ecke des Geheges (Lauf 11).
            var e = n.Art < NPC_ARTEN ? NPC_VERHALTEN[n.Art].Ernaehrung : Ernaehrung.Fleisch;
            bool abwaegen = e == Ernaehrung.Pflanzen || e == Ernaehrung.Alles;
            bool gefunden = false;
            int besteWertung = -1;
            for (int versuch = 0; versuch < 8 && (abwaegen || !gefunden); versuch++)
            {
                double winkel = ctx.Rng.NextDouble() * Math.PI * 2;
                int d = (int)(ctx.Rng.Next(STREIFZUG_MIN, STREIFZUG_MAX + 1) * StreifzugFaktor(k, i)); // Entdecker: weiter
                int x = n.PosX + (int)(Math.Cos(winkel) * d), y = n.PosY + (int)(Math.Sin(winkel) * d);
                if (!Begehbar(k.Boeden, x, y)) continue;
                int wertung = abwaegen ? KraeuterUmZiel(k, x, y) : 0;
                if (wertung <= besteWertung) continue;
                besteWertung = wertung;
                z.ZielX = (short)x; z.ZielY = (short)y;
                k.ZustandGeaendert[i] = true;
                gefunden = true;
            }
            if (!gefunden) return false;
        }

        Laufen(ctx, k, i, z.ZielX, z.ZielY, weg: false, sprint: false, jetzt);
        if (k.Npcs[i].PosX == n.PosX && k.Npcs[i].PosY == n.PosY)
        {
            z.ZielX = 0; z.ZielY = 0; // festgefahren (Wasser/Fels im Weg) -> nächstes Mal neues Ziel
            k.ZustandGeaendert[i] = true;
        }
        return true;
    }

    // Kräuter im Umkreis STREIFZUG_SICHT um (x, y), aus dem Terrain-Cache.
    private static int KraeuterUmZiel(KartenZustand k, int x, int y)
    {
        int summe = 0;
        for (int yy = Math.Max(0, y - STREIFZUG_SICHT); yy <= Math.Min(WELT_HOEHE - 1, y + STREIFZUG_SICHT); yy++)
        for (int xx = Math.Max(0, x - STREIFZUG_SICHT); xx <= Math.Min(WELT_BREITE - 1, x + STREIFZUG_SICHT); xx++)
            summe += k.Kraeuter[xx + yy * WELT_BREITE];
        return summe;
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
    // deckung: NPCs im Wald zählen erst ab WALD_SICHT Nähe (Jagd - Wald ist Rückzugsort der Beute).
    private static Ziel NaechstesZiel(KartenZustand k, int self, ushort artMaske, bool inklusiveSpieler, int radius,
        bool deckung = false, bool ohneVertraute = false)
    {
        var ziel = new Ziel { NpcIndex = -1, SpielerIndex = -1 };
        var s = k.Npcs[self];
        int besteDistanz = radius + 1;

        // Keine lebende Art der Maske auf der Karte (z. B. hungrige Menschen auf einer Karte ohne Hasen): nichts absuchen.
        if (artMaske != 0)
        {
            bool vorhanden = false;
            for (int a = 0; a < NPC_ARTEN; a++)
                if ((artMaske & (1 << a)) != 0 && k.ArtAnzahl[a] > 0) { vorhanden = true; break; }
            if (!vorhanden) artMaske = 0;
        }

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
                    if (ohneVertraute && k.Vertraut.Length > 0 && k.Vertraut[j]) continue; // Unschuldiger: Tiere fliehen nicht
                    int dist = Cheb(other.PosX, other.PosY, s.PosX, s.PosY);
                    if (dist < besteDistanz)
                    {
                        if (deckung && dist > WALD_SICHT && ImWald(k, other.PosX, other.PosY)) continue;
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
    // Beide werden geprüft: steht der Feind der Gruppe außer Reichweite, zählt der eigene Angreifer daneben
    // trotzdem (vorher verdeckte ein aktiver Gruppenalarm den eigenen Feind ganz).
    private static Ziel AlarmZiel(KartenZustand k, int i, long jetzt)
    {
        var z = k.Zustand[i];
        if (z.GruppeId != 0 && k.Gruppen.TryGetValue(z.GruppeId, out var g) && g.FeindBisUs > jetzt)
        {
            var gruppenFeind = FeindInReichweite(k, i, g.FeindNpcId, g.FeindSpielerId);
            if (gruppenFeind.Gefunden) return gruppenFeind;
        }
        if (z.FeindBisUs > jetzt) return FeindInReichweite(k, i, z.FeindNpcId, z.FeindSpielerId);
        return new Ziel { NpcIndex = -1, SpielerIndex = -1 };
    }

    // Kämpft die Gruppe (Alarm aktiv), sieht dieses Mitglied den Feind aber nicht in ALARM_RADIUS: Kämpfer rücken
    // zur Gruppenmitte auf (enger als der normale Zusammenhalt) und halten dort, bis der Alarm abläuft - so kämpft
    // die Gruppe geschlossen, statt dass ein Teil weiterfrisst oder wegwandert. Nutzer, 12.12.2026.
    private const int KAMPF_GRUPPEN_RADIUS = 2;

    private static bool KampfSammeln(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || !k.Gruppen.TryGetValue(gid, out var g) || g.Anzahl <= 1 || g.FeindBisUs <= jetzt) return false;
        if (OhneZusammenhalt(k, i)) return false; // Entdecker zieht allein umher
        var n = k.Npcs[i];
        int mx = g.MitteX, my = g.MitteY;
        if (Cheb(n.PosX, n.PosY, mx, my) > KAMPF_GRUPPEN_RADIUS) Laufen(ctx, k, i, mx, my, weg: false, sprint: false, jetzt);
        else { k.AktZielGesetzt[i] = true; k.AktZielX[i] = (short)mx; k.AktZielY[i] = (short)my; }
        return true;
    }

    // Feind (NPC oder Spieler) als Ziel, wenn er lebt bzw. online auf der Karte ist und in ALARM_RADIUS steht.
    private static Ziel FeindInReichweite(KartenZustand k, int i, ulong feindNpc, ulong feindSpieler)
    {
        var keins = new Ziel { NpcIndex = -1, SpielerIndex = -1 };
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
    // zu bleiben (Beute, Spieler).
    private static void Laufen(ReducerContext ctx, KartenZustand k, int i, int zx, int zy, bool weg, bool sprint, long jetzt,
        bool betreten = false)
    {
        ref readonly var p = ref ProfilVon(k, i);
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

        int stopp = betreten ? 0 : 1;
        for (int s = 0; s < schritte; s++)
        {
            var n = k.Npcs[i];
            int abstand = Cheb(n.PosX, n.PosY, zx, zy);
            if (!weg && abstand <= stopp) break; // schon dran - nicht aufs Ziel treten
            short nx, ny;
            bool geschafft = weg
                ? SchrittRichtung(k.Boeden, k.Belegt, n.PosX, n.PosY, zx, zy, weg: true, out nx, out ny) // Flucht bleibt gierig
                : SchrittMitUmweg(k, i, zx, zy, stopp, jetzt, out nx, out ny);
            if (!geschafft) break;
            Bewegen(k, i, nx, ny);
        }
    }

    // ---------------------------------------------------------------- Umwege (A* nur bei Blockade)

    // Ein gespeicherter Umweg pro NPC (Modulspeicher wie RUDELZIELE): Wegpunkte vom Start bis neben das
    // Ziel. Pfad leer = es gibt keinen Weg (bis BisUs nicht erneut suchen).
    private sealed class Umweg
    {
        public uint    MapId;
        public short   ZielX, ZielY;
        public short[] Pfad = Array.Empty<short>(); // x0, y0, x1, y1, ... (ohne Startfeld)
        public int     Index;                       // nächster Wegpunkt (Paarindex)
        public long    BisUs;
    }
    private static readonly Dictionary<ulong, Umweg> UMWEGE = new();

    private static void UmwegeAufraeumen(long jetzt)
    {
        List<ulong>? alt = null;
        foreach (var e in UMWEGE) if (e.Value.BisUs <= jetzt) (alt ??= new()).Add(e.Key);
        if (alt != null) foreach (var id in alt) UMWEGE.Remove(id);
    }

    // Ein Schritt Richtung Ziel: gierig wie bisher (SchrittRichtung) - nur wenn das Gelände (Wasser, Fels)
    // jeden verkürzenden Schritt versperrt, wird ein Umweg per A* gesucht und gespeichert; die folgenden
    // Ticks laufen ihn ab. Versperren nur andere NPCs den Weg, wird gewartet (die ziehen meist weiter).
    // Vorher blieben Tiere an Seeufern und Felsriegeln stehen: auf der offenen Karte (08.12.2026) steckten
    // 9 % der Hasen auf dem Weg zum Bau und 15 % der Streifzüge so fest, obwohl ein Weg existierte.
    private static bool SchrittMitUmweg(KartenZustand k, int i, int zx, int zy, int stopp, long jetzt, out short nx, out short ny)
    {
        var n = k.Npcs[i];
        ulong id = n.NpcId;
        var v = Verhalten(k.MapId);

        if (UMWEGE.TryGetValue(id, out var u))
        {
            bool gilt = u.MapId == k.MapId && u.BisUs > jetzt && Cheb(u.ZielX, u.ZielY, zx, zy) <= UMWEG_ZIEL_TOLERANZ;
            if (gilt && u.Pfad.Length == 0) { nx = n.PosX; ny = n.PosY; return false; } // kein Weg, Sperrzeit läuft
            if (gilt)
            {
                // Bis zum ersten Wegpunkt vorspulen, der noch vor uns liegt (seitlich abgedrängt oder abgekürzt).
                int letzter = u.Pfad.Length / 2 - 1;
                for (int w = letzter; w >= u.Index; w--)
                    if (Cheb(n.PosX, n.PosY, u.Pfad[2 * w], u.Pfad[2 * w + 1]) <= 1) { u.Index = w; break; }
                while (u.Index <= letzter && n.PosX == u.Pfad[2 * u.Index] && n.PosY == u.Pfad[2 * u.Index + 1]) u.Index++;
                if (u.Index <= letzter)
                {
                    int wx = u.Pfad[2 * u.Index], wy = u.Pfad[2 * u.Index + 1];
                    if (Cheb(n.PosX, n.PosY, wx, wy) == 1 && Frei(k.Boeden, k.Belegt, wx, wy))
                    {
                        nx = (short)wx; ny = (short)wy; u.Index++;
                        return true;
                    }
                    if (SchrittRichtung(k.Boeden, k.Belegt, n.PosX, n.PosY, wx, wy, weg: false, out nx, out ny)) return true;
                    if (SchrittRichtung(k.Boeden, null, n.PosX, n.PosY, wx, wy, weg: false, out _, out _))
                    {
                        v.Blockiert[n.Art]++; // nur NPCs im Weg: warten
                        return false;
                    }
                    // Gelände versperrt auch den Wegpunkt (Boden geändert, weit abgedrängt): neu planen.
                }
            }
            UMWEGE.Remove(id);
        }

        if (SchrittRichtung(k.Boeden, k.Belegt, n.PosX, n.PosY, zx, zy, weg: false, out nx, out ny)) return true;
        if (SchrittRichtung(k.Boeden, null, n.PosX, n.PosY, zx, zy, weg: false, out _, out _))
        {
            v.Blockiert[n.Art]++;
            return false;
        }

        // Gelände versperrt den direkten Weg: Umweg suchen (Belegung ignoriert - NPCs ziehen weiter).
        // Liegt kein Feld am Ziel im eigenen Landstück (Gruppenmitte im See, Bau hinter dem Meer), gibt es
        // keinen Weg - ohne Suche; sonst lief A* jedes Mal sein ganzes Knotenbudget leer (Messung 08.12.2026:
        // 400 erfolglose Suchen pro Spielminute fraßen ~90 % der Knoten, +70 % Zeit in "handeln").
        if (!ZielImLandstueck(Landstuecke(k), n.PosX, n.PosY, zx, zy, stopp))
        {
            v.UmwegKeiner[n.Art]++;
            UMWEGE[id] = new Umweg { MapId = k.MapId, ZielX = (short)zx, ZielY = (short)zy, BisUs = jetzt + KEIN_WEG_S * US_PRO_S };
            return false;
        }
        if (k.UmwegBudget <= 0) return false; // Budget dieses Ticks verbraucht: nächsten Tick wieder
        var pfad = UmwegSuchen(k, n.PosX, n.PosY, zx, zy, stopp, out int knoten);
        k.UmwegBudget -= knoten;
        v.UmwegKnoten[n.Art] += knoten;
        if (pfad == null)
        {
            v.UmwegKeiner[n.Art]++;
            UMWEGE[id] = new Umweg { MapId = k.MapId, ZielX = (short)zx, ZielY = (short)zy, BisUs = jetzt + KEIN_WEG_S * US_PRO_S };
            return false;
        }
        v.UmwegGefunden[n.Art]++;
        var neu = new Umweg { MapId = k.MapId, ZielX = (short)zx, ZielY = (short)zy, Pfad = pfad, Index = 0,
                              BisUs = jetzt + (pfad.Length / 2 + 30) * US_PRO_S };
        UMWEGE[id] = neu;
        int ex = pfad[0], ey = pfad[1];
        if (!Frei(k.Boeden, k.Belegt, ex, ey)) return false; // erster Wegpunkt gerade besetzt
        nx = (short)ex; ny = (short)ey; neu.Index = 1;
        return true;
    }

    // Zusammenhängende begehbare Landstücke je Karte (8er-Nachbarschaft, 0 = unbegehbar), Modulspeicher.
    // Die Simulation ändert die Begehbarkeit nie (Gras, Erde, Baue sind alle begehbar) - neu berechnet wird
    // nur nach Editor-Änderungen am Boden (LandstueckeVergessen) und nach einem Publish.
    private static readonly Dictionary<uint, int[]> LANDSTUECKE = new();

    private static void LandstueckeVergessen(uint mapId) => LANDSTUECKE.Remove(mapId);

    private static int[] Landstuecke(KartenZustand k)
    {
        if (LANDSTUECKE.TryGetValue(k.MapId, out var stuecke)) return stuecke;
        stuecke = new int[WELT_BREITE * WELT_HOEHE];
        var stapel = new int[WELT_BREITE * WELT_HOEHE];
        int nummer = 0;
        for (int start = 0; start < stuecke.Length; start++)
        {
            if (stuecke[start] != 0 || !Begehbar(k.Boeden, start % WELT_BREITE, start / WELT_BREITE)) continue;
            nummer++;
            int oben = 0;
            stapel[oben++] = start;
            stuecke[start] = nummer;
            while (oben > 0)
            {
                int feld = stapel[--oben];
                int x = feld % WELT_BREITE, y = feld / WELT_BREITE;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = x + dx, cy = y + dy;
                    if ((dx == 0 && dy == 0) || !Begehbar(k.Boeden, cx, cy)) continue;
                    int nf = cx + cy * WELT_BREITE;
                    if (stuecke[nf] != 0) continue;
                    stuecke[nf] = nummer;
                    stapel[oben++] = nf;
                }
            }
        }
        LANDSTUECKE[k.MapId] = stuecke;
        return stuecke;
    }

    // Liegt ein Feld höchstens stopp vom Ziel entfernt im selben Landstück wie der Start?
    private static bool ZielImLandstueck(int[] stuecke, int sx, int sy, int zx, int zy, int stopp)
    {
        int eigenes = stuecke[sx + sy * WELT_BREITE];
        if (eigenes == 0) return true; // steht auf Unbegehbarem (Editor): A* entscheiden lassen
        for (int y = Math.Max(0, zy - stopp); y <= Math.Min(WELT_HOEHE - 1, zy + stopp); y++)
        for (int x = Math.Max(0, zx - stopp); x <= Math.Min(WELT_BREITE - 1, zx + stopp); x++)
            if (stuecke[x + y * WELT_BREITE] == eigenes) return true;
        return false;
    }

    // Wiederverwendete Puffer der A*-Suche (eine Karte = 65.536 Felder). Stempel statt Leeren: ein Feld
    // gilt als besucht, wenn sein Stempel zur laufenden Suche gehört.
    private static readonly int[] ASTERN_STEMPEL = new int[WELT_BREITE * WELT_HOEHE];
    private static readonly int[] ASTERN_G = new int[WELT_BREITE * WELT_HOEHE];
    private static readonly int[] ASTERN_VON = new int[WELT_BREITE * WELT_HOEHE];
    private static readonly int[] ASTERN_ZU = new int[WELT_BREITE * WELT_HOEHE]; // Stempel: schon expandiert
    private static int ASTERN_LAUF;
    private static readonly PriorityQueue<int, int> ASTERN_OFFEN = new();

    // A* auf 8 Nachbarn, jeder Schritt kostet 1 (wie die Bewegung: diagonal = 1 Tick), Heuristik
    // Tschebyschew (zulässig). Ziel erreicht, sobald ein Feld höchstens stopp vom Ziel entfernt ist.
    // Höchstens UMWEG_KNOTEN_MAX Knoten; null = kein Weg in diesem Rahmen.
    private static short[]? UmwegSuchen(KartenZustand k, int sx, int sy, int zx, int zy, int stopp, out int knoten)
    {
        knoten = 0;
        if (++ASTERN_LAUF == int.MaxValue) { Array.Clear(ASTERN_STEMPEL); Array.Clear(ASTERN_ZU); ASTERN_LAUF = 1; }
        int lauf = ASTERN_LAUF;
        var offen = ASTERN_OFFEN;
        offen.Clear();
        int start = sx + sy * WELT_BREITE;
        ASTERN_STEMPEL[start] = lauf; ASTERN_G[start] = 0; ASTERN_VON[start] = -1;
        int h0 = Cheb(sx, sy, zx, zy);
        offen.Enqueue(start, h0 * 1024 + h0); // f, bei Gleichstand das Feld näher am Ziel zuerst
        while (offen.Count > 0 && knoten < UMWEG_KNOTEN_MAX)
        {
            int feld = offen.Dequeue();
            if (ASTERN_ZU[feld] == lauf) continue; // veralteter Eintrag (Feld wurde billiger erreicht)
            ASTERN_ZU[feld] = lauf;
            int x = feld % WELT_BREITE, y = feld / WELT_BREITE;
            int g = ASTERN_G[feld];
            knoten++;
            if (Cheb(x, y, zx, zy) <= stopp && feld != start)
            {
                int laenge = g;
                var pfad = new short[2 * laenge];
                for (int f = feld, w = laenge - 1; w >= 0; f = ASTERN_VON[f], w--)
                {
                    pfad[2 * w] = (short)(f % WELT_BREITE);
                    pfad[2 * w + 1] = (short)(f / WELT_BREITE);
                }
                return pfad;
            }
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                int cx = x + dx, cy = y + dy;
                if (!Begehbar(k.Boeden, cx, cy)) continue;
                int nf = cx + cy * WELT_BREITE;
                if (ASTERN_STEMPEL[nf] == lauf && ASTERN_G[nf] <= g + 1) continue;
                ASTERN_STEMPEL[nf] = lauf; ASTERN_G[nf] = g + 1; ASTERN_VON[nf] = feld;
                int h = Cheb(cx, cy, zx, zy);
                offen.Enqueue(nf, (g + 1 + h) * 1024 + h);
            }
        }
        return null;
    }

    private static void Bewegen(KartenZustand k, int i, short nx, short ny)
    {
        ref var n = ref k.Npcs[i];
        k.Raster.Verschieben(i, n.PosX, n.PosY, nx, ny);
        Freigeben(k.Belegt, n.PosX, n.PosY);
        Belegen(k.Belegt, nx, ny);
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
        var pa = ProfilVon(k, angreifer);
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

    // Gruppe -> (Beute-NpcId, gültig bis). Nur Verhalten, kein Spielstand - daher Modulspeicher
    // wie die Zähler; NpcIds sind kartenübergreifend eindeutig. Abgelaufenes räumt
    // RudelzieleAufraeumen (einmal pro Minute) weg.
    private static readonly Dictionary<ulong, (ulong Beute, long BisUs)> RUDELZIELE = new();

    private static void RudelzielMelden(KartenZustand k, int jaeger, int beute, long jetzt)
    {
        ulong gid = k.Zustand[jaeger].GruppeId;
        if (gid == 0 || NPC_VERHALTEN[k.Npcs[jaeger].Art].Ernaehrung != Ernaehrung.Fleisch) return;
        RUDELZIELE[gid] = (k.Npcs[beute].NpcId, jetzt + RUDELJAGD_S * US_PRO_S);
    }

    private static bool Rudeljagd(ReducerContext ctx, KartenZustand k, int i, in NpcVerhalten p, long jetzt)
    {
        if (p.Ernaehrung != Ernaehrung.Fleisch || p.BeuteMaske == 0) return false;
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || !RUDELZIELE.TryGetValue(gid, out var rz) || rz.BisUs <= jetzt) return false;
        if (!k.IndexVonId.TryGetValue(rz.Beute, out int b) || k.Tot[b]) return false;
        var n = k.Npcs[i];
        var f = k.Npcs[b];
        int abstand = Cheb(n.PosX, n.PosY, f.PosX, f.PosY);
        if (abstand > RUDEL_RADIUS + p.Wahrnehmungsradius) return false;
        if (abstand > WALD_SICHT && ImWald(k, f.PosX, f.PosY)) return false; // Deckung wie bei der eigenen Jagd

        var ziel = new Ziel { Gefunden = true, X = f.PosX, Y = f.PosY, NpcIndex = b, SpielerIndex = -1 };
        Laufen(ctx, k, i, f.PosX, f.PosY, weg: false, sprint: true, jetzt);
        ZielAngreifenWennNah(ctx, k, i, ziel, jetzt);
        return true;
    }

    private static bool ImWald(KartenZustand k, int x, int y) =>
        x >= 0 && x < WELT_BREITE && y >= 0 && y < WELT_HOEHE && k.Boeden[x + y * WELT_BREITE] == (byte)Boden.Waldboden;

    private static void RudelzieleAufraeumen(long jetzt)
    {
        var alt = new List<ulong>();
        foreach (var e in RUDELZIELE) if (e.Value.BisUs <= jetzt) alt.Add(e.Key);
        foreach (var gid in alt) RUDELZIELE.Remove(gid);
    }

    // Ein Rudel teilt die Beute: der Jäger und die Gruppenmitglieder in RUDEL_RADIUS bekommen je
    // 1/n einer Mahlzeit (HungrigNachS/n Sättigung, zur vorhandenen dazu; ein bestehendes Defizit
    // verfällt wie bei einer ganzen Mahlzeit). Früher machte ein Hase das ganze Rudel satt - ein
    // Rudel fraß so ein Fünftel dessen, was fünf Einzelwölfe fressen, und die Wölfe blieben
    // Statisten (Versuch 2026-11-29: 6 h lang 4-6 Wölfe pro Rudel, Hasen wie ohne Wölfe).
    // Nachwuchs kostet Beute (RissBonusS): der Riss verkürzt den Fortpflanzungs-Cooldown aller Esser,
    // geteilt durch ihre Zahl - ein Rudel verdient pro Hase so viel wie ein Einzelgänger. Gutschrift
    // nur bis "jetzt bereit", kein Ansparen darüber hinaus.
    private static void BeuteTeilen(KartenZustand k, int jaeger, long jetzt)
    {
        var esser = new List<int> { jaeger };
        ulong gid = k.Zustand[jaeger].GruppeId;
        if (gid != 0)
        {
            var n = k.Npcs[jaeger];
            int radius = RUDEL_RADIUS;
            foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, radius))
            {
                if (j == jaeger || k.Tot[j] || k.Zustand[j].GruppeId != gid) continue;
                if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > radius) continue;
                esser.Add(j);
            }
        }
        foreach (int j in esser)
        {
            var p = ProfilVon(k, j);
            ref var z = ref k.Zustand[j];
            long voll = (long)p.HungrigNachS * US_PRO_S;
            z.LetzteMahlzeitUs = Math.Min(jetzt, Math.Max(z.LetzteMahlzeitUs, jetzt - voll) + voll / esser.Count);
            k.ZustandGeaendert[j] = true;
            if (p.RissBonusS == 0) continue;
            long fruehestens = jetzt - (long)p.ReproCooldownS * US_PRO_S; // so weit zurück = sofort bereit
            if (z.LetzteFortpflanzungUs <= fruehestens) continue;
            z.LetzteFortpflanzungUs = Math.Max(fruehestens, z.LetzteFortpflanzungUs - (long)p.RissBonusS * US_PRO_S / esser.Count);
            k.ZustandGeaendert[j] = true;
        }
    }

    private static void NpcGreiftNpcAn(ReducerContext ctx, KartenZustand k, int angreifer, int opfer, long jetzt)
    {
        var pa = ProfilVon(k, angreifer);
        if (pa.Schaden == 0) return;
        int hp = k.Npcs[opfer].Hp - pa.Schaden;
        if (hp <= 0)
        {
            bool istBeute = (pa.BeuteMaske & (1 << k.Npcs[opfer].Art)) != 0;
            Zaehlen(Zaehler(k.MapId).Gerissen, k.Npcs[opfer].Art);
            NpcSterben(ctx, k, opfer);
            HerausforderungEntschieden(k, angreifer, opfer); // Oberhaupt eines herausgeforderten Hauses gefallen?
            if (istBeute) // Verteidigungs-Kills machen nicht satt
            {
                if (k.Npcs[angreifer].Art < NPC_ARTEN) Verhalten(k.MapId).Risse[k.Npcs[angreifer].Art]++;
                BeuteTeilen(k, angreifer, jetzt); // macht auch den Jäger satt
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
            if (k.Npcs[opfer].Art == (byte)NpcArt.Mensch) k.Angegriffen.Add(opfer); // Helden sehen ihn noch in diesem Tick
        }
    }

    // Frisst eine Kräutereinheit von der eigenen Kachel, falls vorhanden; ist Gras danach kahl, wird
    // der Boden Erde (Waldboden wird durch Fressen nicht kahl). Erde wird nach ERDE_ERHOLUNG_S wieder
    // Gras (Erholung/BodenErholen) - das verödet erst wieder, wenn es einmal voll nachgewachsen ist
    // (Schonung). Das Biom der Kachel bleibt dabei unverändert.
    private static bool KraeuterFressen(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        var n = k.Npcs[i];
        if (n.PosX < 0 || n.PosX >= WELT_BREITE || n.PosY < 0 || n.PosY >= WELT_HOEHE) return false;
        int idx = n.PosX + n.PosY * WELT_BREITE;
        if (k.Kraeuter[idx] == 0) return false; // Cache: kahle Kachel ohne DB-Zugriff
        ulong tileId = WorldTileId(k.MapId, n.PosX, n.PosY);
        var tile = ctx.Db.WorldTile.TileId.Find(tileId);
        if (tile == null || tile.Value.KraeuterMenge == 0)
        {
            KraeuterAendern(k, idx, 0); // Cache war veraltet
            return false;
        }

        var t = tile.Value;
        t.KraeuterMenge--;
        KraeuterAendern(k, idx, t.KraeuterMenge);
        // Überweidung: kahlgefressenes Gras wird Erde (dort wächst nichts, bis es sich erholt hat).
        // Waldboden nicht - die Bäume bleiben stehen.
        if (t.KraeuterMenge == 0 && t.Boden == (byte)Boden.Gras && ctx.Db.Schonung.TileId.Find(tileId) == null)
        {
            t.Boden = (byte)Boden.Erde;
            t.Holz = Math.Min(t.Holz, HOLZ_MAX[t.Boden]);
            BodenAendern(k, n.PosX, n.PosY, t.Boden);
            var erholung = new Erholung { TileId = tileId, FaelligAbUs = jetzt + ERDE_ERHOLUNG_S * US_PRO_S };
            if (ctx.Db.Erholung.TileId.Find(tileId) == null) ctx.Db.Erholung.Insert(erholung);
            else ctx.Db.Erholung.TileId.Update(erholung);
        }
        ctx.Db.WorldTile.TileId.Update(t);
        NachwachsenPlanen(ctx, tileId, jetzt);

        k.Zustand[i].LetzteMahlzeitUs = jetzt;
        k.ZustandGeaendert[i] = true;
        return true;
    }

    // Nächste freie Kachel mit Kräutern in wachsenden Ringen bis FUTTER_SUCHRADIUS (aus dem
    // Kräuter-Cache - früher bis zu 48 WorldTile-Abfragen pro hungrigem Pflanzenfresser und Tick).
    private static bool FutterSuchen(KartenZustand k, int i, out int fx, out int fy)
    {
        var n = k.Npcs[i];
        for (int r = 1; r <= FUTTER_SUCHRADIUS; r++)
        for (int dy = -r; dy <= r; dy++)
        for (int dx = -r; dx <= r; dx++)
        {
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
            int x = n.PosX + dx, y = n.PosY + dy;
            if (!Frei(k.Boeden, k.Belegt, x, y)) continue; // dort frisst schon ein anderer
            if (k.Kraeuter[x + y * WELT_BREITE] == 0) continue;
            fx = x; fy = y;
            return true;
        }
        fx = 0; fy = 0;
        return false;
    }

    // Greedy ein-Kachel-Schritt Richtung (weg=false) oder von (weg=true) einem Ziel - bewusst
    // keine Pfadsuche. Annähern nur, wenn der Schritt die Distanz echt verringert; Fliehen
    // nimmt auch einen Schritt gleicher Distanz (seitlich ausweichen), aber nie einen näher ran.
    private static bool SchrittRichtung(byte[] boeden, byte[]? belegt, short x, short y, int zielX, int zielY,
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
            if (!Frei(boeden, belegt, cx, cy)) continue;

            int bewertung = weg ? distZiel : -distZiel; // größer ist immer besser
            if (!gefunden || bewertung > besteBewertung)
            {
                besteBewertung = bewertung; nx = (short)cx; ny = (short)cy; gefunden = true;
            }
        }
        return gefunden;
    }

    // Zufälliges begehbares Nachbarfeld (Reservoir-Auswahl, ohne Liste).
    private static bool ZufaelligerSchritt(ReducerContext ctx, byte[] boeden, byte[]? belegt, short x, short y, out short nx, out short ny)
    {
        nx = x; ny = y;
        int gesehen = 0;
        for (int ndx = -1; ndx <= 1; ndx++)
        for (int ndy = -1; ndy <= 1; ndy++)
        {
            if (ndx == 0 && ndy == 0) continue;
            int cx = x + ndx, cy = y + ndy;
            if (!Frei(boeden, belegt, cx, cy)) continue;
            gesehen++;
            if (ctx.Rng.Next(gesehen) == 0) { nx = (short)cx; ny = (short)cy; }
        }
        return gesehen > 0;
    }

    // ---------------------------------------------------------------- OekoTick (5 s echte Zeit)

    // Nur noch Spieler: die leben in echter Zeit, unabhängig vom Zeitraffer der NPCs.
    [SpacetimeDB.Reducer]
    public static void OekoTick(ReducerContext ctx, OekoTickTimer timer) => SpielerRegenerieren(ctx);

    // ---------------------------------------------------------------- Ökologie (im NpcTick, eigene Takte)

    private static void OekoKarte(ReducerContext ctx, KartenZustand k, long jetzt, ulong tick)
    {
        uint mapId = k.MapId;
        int n = k.Npcs.Length;
        var zaehler = Zaehler(mapId);
        var vz = Verhalten(mapId);

        // Tod durch Hunger oder Alter.
        for (int i = 0; i < n; i++)
        {
            if (k.Tot[i] || !ImTakt(k.Npcs[i].NpcId, tick, TOD_TAKT)) continue;
            var p = ProfilVon(k, i);
            var z = k.Zustand[i];
            if (p.VerhungertNachS > 0 && jetzt - z.LetzteMahlzeitUs > p.VerhungertNachS * US_PRO_S)
            {
                Zaehlen(zaehler.Verhungert, k.Npcs[i].Art);
                NpcSterben(ctx, k, i);
            }
            else if (p.LebensdauerS > 0 && jetzt - z.GeburtUs > LebensdauerUs(k, i, p) // Menschen: + pro Kultivierungsstufe
                     && ctx.Rng.NextDouble() < ALTERSTOD_CHANCE)
            {
                Zaehlen(zaehler.Altersschwach, k.Npcs[i].Art);
                NpcSterben(ctx, k, i);
            }
        }

        HerrschaftTribut(ctx, k, tick);
        Messpunkt($"oeko_tod K{mapId}");
        GruppenBilden(k, tick);
        RudelTeilen(k);
        Messpunkt($"oeko_gruppen K{mapId}");

        // Fortpflanzung: satt, erwachsen, Cooldown abgelaufen, am Bau der eigenen Gruppe und dort ein
        // ebenfalls bereites Gruppenmitglied - geprüft alle FORTPFLANZUNG_TAKT Ticks pro NPC. Keine
        // Populationsgrenzen - begrenzt wird über Nahrung (Kräuter, Beute) und den Platz für Baue
        // (BauAbstand). Nachwuchs entsteht auf Nachbarkacheln und gehört zur Gruppe; wird sie dadurch
        // so groß wie TeilenAb, teilt sie sich im nächsten Tick (RudelTeilen).
        for (int i = 0; i < n; i++)
        {
            if (k.Tot[i] || !ImTakt(k.Npcs[i].NpcId, tick, FORTPFLANZUNG_TAKT)) continue;
            var npc = k.Npcs[i];
            var p = ProfilVon(k, i); // Liebender: kürzere Wartezeit
            if (p.Wurfgroesse == 0 || npc.Art >= NPC_ARTEN) continue;
            vz.PaarungGeprueft[npc.Art]++;
            if (!Fortpflanzungsbereit(p, k.Zustand[i], jetzt))
            {
                if (IstHungrig(p, k.Zustand[i], jetzt)) vz.PaarungHungrig[npc.Art]++;
                else if (!IstErwachsen(p, k.Zustand[i], jetzt)) vz.PaarungJung[npc.Art]++;
                else vz.PaarungCooldown[npc.Art]++;
                continue;
            }
            vz.PaarungBereit[npc.Art]++;
            ulong gid = k.Zustand[i].GruppeId;
            if (gid == 0 || !k.Baue.TryGetValue(gid, out var bau)) { vz.PaarungOhneBau[npc.Art]++; continue; }
            if (ChebZumBau(npc.PosX, npc.PosY, bau.X, bau.Y, bau.Art) > BAU_RADIUS) { vz.PaarungNichtAmBau[npc.Art]++; continue; }

            int partner = -1;
            foreach (int j in k.Raster.Umgebung(bau.X, bau.Y, BAU_RADIUS + BauBreite(bau.Art) - 1))
            {
                if (j == i || k.Tot[j] || k.Zustand[j].GruppeId != gid) continue;
                if (ChebZumBau(k.Npcs[j].PosX, k.Npcs[j].PosY, bau.X, bau.Y, bau.Art) > BAU_RADIUS) continue;
                if (!Fortpflanzungsbereit(ProfilVon(k, j), k.Zustand[j], jetzt)) continue;
                partner = j;
                break;
            }
            if (partner < 0) continue;
            vz.PaarungPartner[npc.Art]++;

            for (int w = 0; w < p.Wurfgroesse; w++)
            {
                if (!ZufaelligerSchritt(ctx, k.Boeden, k.Belegt, npc.PosX, npc.PosY, out short kx, out short ky)) break; // kein freies Nachbarfeld: kein (weiteres) Junges
                Belegen(k.Belegt, kx, ky);
                NpcEinfuegen(ctx, mapId, npc.Art, kx, ky, jetzt, verteilt: false, gruppeId: gid,
                    qiBegabtChance: KindQiBegabtChance(k, i, partner)); // Liebende: öfter begabte Kinder
                if (k.Gruppen.TryGetValue(gid, out var gw)) gw.Anzahl++;
                k.ArtAnzahl[npc.Art]++;
                k.Lebend++;
                Zaehlen(zaehler.Geboren, npc.Art);
                vz.Kinder[npc.Art]++;
            }
            k.Zustand[i].LetzteFortpflanzungUs = jetzt;
            k.Zustand[partner].LetzteFortpflanzungUs = jetzt;
            k.ZustandGeaendert[i] = true;
            k.ZustandGeaendert[partner] = true;
        }
        BaueVerfallen(ctx, k, jetzt);
        HerrschaftPflegen(k);
        Messpunkt($"oeko_fortpflanzung K{mapId}");
    }

    // Gruppenbildung: Herdentiere (GruppeMax > 1) ohne Gruppe oder in einer Gruppe
    // unter GruppeMin schließen sich der größten Gruppe ihrer Art in Sichtweite an, die mit ihnen
    // noch unter TeilenAb bleibt; zwei Einzelgänger gründen zusammen eine. So werden aus versprengten
    // Überlebenden und einzeln (Editor) gesetzten Tieren wieder Rudel/Herden - mit Zusammenhalt,
    // gemeinsamem Alarm und geteilter Beute.
    private static void GruppenBilden(KartenZustand k, ulong tick)
    {
        var v = Verhalten(k.MapId);
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i] || !ImTakt(k.Npcs[i].NpcId, tick, GRUPPEN_TAKT)) continue;
            var n = k.Npcs[i];
            if (n.Art >= NPC_ARTEN) continue;
            var p = NPC_VERHALTEN[n.Art];
            if (p.GruppeMax <= 1) continue;
            if (IstRebell(k, i) || IstRegent(k, i)) continue; // tritt keiner fremden Familie bei (andere dürfen ihm beitreten)
            int eigene = GruppenGroesse(k, i);
            if (eigene >= Math.Max((int)p.GruppeMin, 2)) continue;

            ulong eigeneGid = k.Zustand[i].GruppeId;
            int bester = -1, besteGroesse = 0, besteDistanz = int.MaxValue;
            foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, p.Wahrnehmungsradius))
            {
                if (j == i || k.Tot[j]) continue;
                var o = k.Npcs[j];
                if (o.Art != n.Art) continue;
                if (eigeneGid != 0 && k.Zustand[j].GruppeId == eigeneGid) continue;
                int d = Cheb(o.PosX, o.PosY, n.PosX, n.PosY);
                if (d > p.Wahrnehmungsradius) continue;
                int groesse = GruppenGroesse(k, j);
                if (groesse < eigene || groesse + 1 >= p.TeilenAb) continue; // nur zur größeren, keine Teilung auslösen
                if (groesse > besteGroesse || (groesse == besteGroesse && d < besteDistanz))
                {
                    bester = j; besteGroesse = groesse; besteDistanz = d;
                }
            }
            if (bester < 0) continue;

            ulong ziel = k.Zustand[bester].GruppeId;
            if (ziel == 0 || !k.Gruppen.ContainsKey(ziel))
            {
                ziel = k.Npcs[bester].NpcId; // Einzelgänger: wird Gründer
                GruppeWechseln(k, bester, ziel);
            }
            GruppeWechseln(k, i, ziel);
            v.Beitritte[n.Art]++;
        }
    }

    private static int GruppenGroesse(KartenZustand k, int i)
    {
        ulong gid = k.Zustand[i].GruppeId;
        return gid != 0 && k.Gruppen.TryGetValue(gid, out var g) ? g.Anzahl : 1;
    }

    // Verschiebt NPC i in die Gruppe neu und hält die Gruppensummen des Ticks aktuell.
    private static void GruppeWechseln(KartenZustand k, int i, ulong neu)
    {
        var n = k.Npcs[i];
        ref var z = ref k.Zustand[i];
        if (z.GruppeId == neu) return;
        if (z.GruppeId != 0 && k.Gruppen.TryGetValue(z.GruppeId, out var alt))
        {
            alt.Anzahl--; alt.SummeX -= n.PosX; alt.SummeY -= n.PosY;
            if (alt.Anzahl <= 0) k.Gruppen.Remove(z.GruppeId);
        }
        z.GruppeId = neu;
        k.ZustandGeaendert[i] = true;
        if (!k.Gruppen.TryGetValue(neu, out var g)) k.Gruppen[neu] = g = new Gruppe { Art = n.Art };
        g.Anzahl++; g.SummeX += n.PosX; g.SummeY += n.PosY;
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

    private static bool Fortpflanzungsbereit(in NpcVerhalten p, in NpcZustand z, long jetzt) =>
        p.Wurfgroesse > 0
        && !IstHungrig(p, z, jetzt)
        && IstErwachsen(p, z, jetzt)
        && jetzt - z.LetzteFortpflanzungUs >= p.ReproCooldownS * US_PRO_S;

    private static void NachwachsenPlanen(ReducerContext ctx, ulong tileId, long jetzt)
    {
        if (ctx.Db.Nachwuchs.TileId.Find(tileId) != null) return;
        ctx.Db.Nachwuchs.Insert(new Nachwuchs { TileId = tileId, FaelligAbUs = NachwachsFaellig(ctx, jetzt) });
    }

    // Nächste Fälligkeit: NACHWACHS_S plus 0..NACHWACHS_STREUUNG_S Zufall. Ohne Streuung blieben
    // gleichzeitig fällige Kacheln für immer im Gleichschritt (alter 15-Tick-Takt: jeder 15. Tick
    // hatte Tausende fällige Kacheln, die übrigen fast keine). Im Mittel ~127 s - so viel wie früher
    // mit der durchschnittlichen Verspätung durch den 15-Tick-Takt, das Nachwachstempo bleibt gleich.
    private static long NachwachsFaellig(ReducerContext ctx, long jetzt) =>
        jetzt + NACHWACHS_S * US_PRO_S + (long)(ctx.Rng.NextDouble() * NACHWACHS_STREUUNG_S * US_PRO_S);

    // Fällige Kacheln wachsen um je eine Einheit Holz nach, Kräuter nur mit KRAEUTER_NACHWACHS_CHANCE
    // (bis zum Maximum des Bodens).
    // Jeden Tick, nur die fälligen Zeilen über den Index auf FaelligAbUs - früher alle 15 Ticks die
    // ganze Tabelle (~25.000 Zeilen, 2.000-6.000 fällig), das war mit 0,2-0,5 s die größte Spitze im
    // NpcTick. Rückgabe: Zahl der fälligen Zeilen (für die Messpunkte).
    private static int RessourcenNachwachsen(ReducerContext ctx, long jetzt, Dictionary<uint, long> pausiert)
    {
        var faellig = new List<Nachwuchs>(ctx.Db.Nachwuchs.FaelligAbUs.Filter(new Bound<long>(long.MinValue, jetzt)));

        var proKarte = new Dictionary<uint, List<(int Idx, byte Menge)>>();
        foreach (var nw in faellig)
        {
            if (pausiert.TryGetValue((uint)(nw.TileId >> 32), out long seit))
            {
                // Während der Pause angelegt (z. B. Bau im Editor aufgelöst): parken wie beim Pausieren der Karte.
                ctx.Db.Nachwuchs.TileId.Update(new Nachwuchs { TileId = nw.TileId, FaelligAbUs = Parken(nw.FaelligAbUs, seit) });
                continue;
            }
            var tile = ctx.Db.WorldTile.TileId.Find(nw.TileId);
            if (tile == null) { ctx.Db.Nachwuchs.TileId.Delete(nw.TileId); continue; }

            var t = tile.Value;
            byte maxK = t.Boden < KRAEUTER_MAX.Length ? KRAEUTER_MAX[t.Boden] : (byte)0;
            byte maxH = t.Boden < HOLZ_MAX.Length ? HOLZ_MAX[t.Boden] : (byte)0;
            bool geaendert = false;
            if (t.KraeuterMenge < maxK && ctx.Rng.NextDouble() < KRAEUTER_NACHWACHS_CHANCE)
            {
                t.KraeuterMenge++;
                geaendert = true;
                if (!proKarte.TryGetValue(t.MapId, out var liste)) proKarte[t.MapId] = liste = new();
                liste.Add((t.X + t.Y * WELT_BREITE, t.KraeuterMenge));
                if (t.KraeuterMenge == maxK) ctx.Db.Schonung.TileId.Delete(nw.TileId); // einmal voll: Schonung vorbei
            }
            if (t.Holz < maxH) { t.Holz++; geaendert = true; }
            if (geaendert) ctx.Db.WorldTile.TileId.Update(t);

            if (t.KraeuterMenge < maxK || t.Holz < maxH)
                ctx.Db.Nachwuchs.TileId.Update(new Nachwuchs { TileId = nw.TileId, FaelligAbUs = NachwachsFaellig(ctx, jetzt) });
            else
                ctx.Db.Nachwuchs.TileId.Delete(nw.TileId);
        }
        foreach (var (mapId, liste) in proKarte) TerrainCachePatchen(ctx, mapId, null, liste);
        return faellig.Count;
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
            z.FeindBisUs = KartenJetzt(ctx, n.MapId) + ALARM_S * US_PRO_S;
            ctx.Db.NpcZustand.NpcId.Update(z);
        }
    }

    [SpacetimeDB.Reducer]
    public static void NpcErstellen(ReducerContext ctx, uint mapId, byte art, short x, short y)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;
        if (art >= NPC_ARTEN) throw new Exception($"Unbekannte NPC-Art {art} (Server kennt {NPC_ARTEN} Arten - Modul veraltet?).");

        // verteilt: zufälliges Alter/Hunger (wie früher beim Kartenspawn) - sonst altern Editor-Tiere im
        // Gleichschritt und sterben alle in derselben Minute (Insel-Versuch).
        NpcEinfuegen(ctx, mapId, art, x, y, KartenJetzt(ctx, mapId), verteilt: true);
    }

    // Editor: anzahl NPCs einer Art um (x, y) - Herdenarten (GruppeMax > 1) als eine Gruppe,
    // Einzelgänger-Arten nebeneinander ohne Gruppe.
    [SpacetimeDB.Reducer]
    public static void NpcGruppeErstellen(ReducerContext ctx, uint mapId, byte art, short x, short y, byte anzahl)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;
        if (art >= NPC_ARTEN) throw new Exception($"Unbekannte NPC-Art {art} (Server kennt {NPC_ARTEN} Arten - Modul veraltet?).");
        int n = Math.Clamp((int)anzahl, 1, 12);

        long jetzt = KartenJetzt(ctx, mapId);
        var boeden = BodenKarte(ctx, mapId);
        var belegt = BelegungLaden(ctx, mapId);
        Belegen(belegt, x, y); // der erste steht, wo geklickt wurde
        bool gruppe = n > 1 && NPC_VERHALTEN[art].GruppeMax > 1;
        var erster = NpcEinfuegen(ctx, mapId, art, x, y, jetzt, verteilt: true, gruendetGruppe: gruppe);
        int gesetzt = 1;
        short px = x, py = y;
        for (; gesetzt < n; gesetzt++)
        {
            if (!ZufaelligerSchritt(ctx, boeden, belegt, px, py, out short mx, out short my)) break;
            Belegen(belegt, mx, my);
            NpcEinfuegen(ctx, mapId, art, mx, my, jetzt, verteilt: true,
                gruppeId: gruppe ? erster.NpcId : 0);
            px = mx; py = my;
        }
        Log.Info($"Karte {mapId}: Editor setzt {gesetzt}x {(NpcArt)art} bei ({x}, {y}){(gruppe ? $" als Gruppe #{erster.NpcId}" : "")}.");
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
    // Arten gleichverteilt.
    [SpacetimeDB.Reducer]
    public static void NpcsMassenSpawnen(ReducerContext ctx, uint mapId, uint anzahl)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        anzahl = Math.Min(anzahl, 10000u);
        long jetzt = KartenJetzt(ctx, mapId);

        uint gesetzt = 0;
        for (int versuch = 0; gesetzt < anzahl && versuch < anzahl * 20; versuch++)
        {
            int x = ctx.Rng.Next(WELT_BREITE), y = ctx.Rng.Next(WELT_HOEHE);
            if (!IstBegehbar(ctx, mapId, x, y)) continue;
            byte art = (byte)ctx.Rng.Next(NPC_ARTEN);
            NpcEinfuegen(ctx, mapId, art, (short)x, (short)y, jetzt, verteilt: true,
                gruendetGruppe: NPC_VERHALTEN[art].GruppeMax > 1);
            gesetzt++;
        }
        Log.Info($"NpcsMassenSpawnen: {gesetzt} NPCs auf Karte {mapId} gesetzt.");
    }
}
