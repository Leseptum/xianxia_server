using SpacetimeDB;
using System;
using System.Collections.Generic;

// NPC-Ökosystem: Tabellen, Verhaltensprofile, Spawn, die beiden Ticks und die NPC-bezogenen
// Reducer. Gleiche partielle Klasse wie Lib.cs - nur zur Übersicht in eine eigene Datei gelegt.
//
// Spieluhr (SimUhr): jeder NpcTick ist SIM_TICK_US Spielzeit; alle NPC-Zeiten (Hunger, Alter,
// Cooldowns, Nachwachsen, Erholung) rechnen mit ihr statt mit der echten Zeit. Der Zeitraffer
// (SimUhr.Faktor, Editor-Reducer ZeitrafferSetzen) bestimmt nur, wie oft der Tick in echter Zeit
// läuft. Schafft der Server das Intervall nicht, läuft die ganze Simulation gleichmäßig langsamer.
// Im NpcTick laufen alle NPC-Teile, jeweils in ihrem Takt (alle n Ticks, pro NPC über die NpcId
// gestaffelt, damit keine Lastspitzen entstehen):
//   jeder Tick: Wahrnehmen -> Fliehen / Jagen+Angreifen / Fressen / Annähern / Wandern
//   TOD_TAKT, GRUPPEN_TAKT, FORTPFLANZUNG_TAKT: gestaffelt pro NPC
//   SIPPEN_TAKT, NACHWACHS_TAKT, ERHOLUNG_TAKT: für die Karte bzw. alle Karten
// OekoTick (5 s echte Zeit): nur noch Spieler-Regeneration - Spieler leben in echter Zeit,
// ebenso die Heilung an Siedlungen (im NpcTick, aber im 5-s-Echtzeittakt).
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
    private const int  SIPPEN_TAKT        = 5;   // Siedlungswirtschaft (Felder, Bauplanung, Abspaltung)
    private const int  GRUPPEN_TAKT       = 10;  // Gruppenbildung
    private const int  NACHWACHS_TAKT     = 15;  // fällige Kräuter/Holz
    private const int  FORTPFLANZUNG_TAKT = 30;  // Paarung (jede Prüfung mit erfüllten Bedingungen zeugt Nachwuchs)
    private const int  ERHOLUNG_TAKT      = 60;  // verödeter Strand -> Ebene

    private const ushort NPC_ANGRIFF_SCHADEN    = 15;   // Spieler -> NPC (Reducer Angreifen)
    private const int    NPC_ANGRIFF_REICHWEITE = 1;    // Tschebyschew, = 8 Nachbarfelder
    private const int    PARTNER_RADIUS         = 3;
    private const int    WALD_SICHT             = 2;  // Deckung: Beute im Wald sehen Jäger erst aus so vielen Feldern
    private const int    FUTTER_SUCHRADIUS      = 3;
    private const long   NACHWACHS_S            = 120;  // pro Ressourceneinheit und Kachel (Holz)
    private const double KRAEUTER_NACHWACHS_CHANCE = 0.25; // Kräuter wachsen nur bei jedem 4. fälligen Nachwachsen -> ~480 s pro Einheit
    private const long   STRAND_ERHOLUNG_S      = 1800; // so lange nach dem Veröden wird kahlgefressener Strand wieder Ebene ...
    private const int    STRAND_WASSER_RADIUS   = 2;    // ... außer in Wassernähe (Tschebyschew): dort bleibt Strand Strand
    private const float  ALTERSTOD_CHANCE       = 0.2f; // pro Prüfung (TOD_TAKT) ab Erreichen der Lebensdauer
    private const float  ERWACHSEN_ANTEIL       = 0.1f; // Anteil der Lebensdauer bis zur Fortpflanzungsfähigkeit
    private const int    RASTER_ZELLE           = 8;    // Kantenlänge einer Rasterzelle in Kacheln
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
    // (Wald = Zielbiom, sonstiges Land = max/3). Strand: keine Kräuter - Endstufe der
    // Überweidung (KraeuterFressen: Wald -> Ebene -> Strand, sobald eine Kachel kahl ist).
    private static readonly byte[] KRAEUTER_MAX = { 0, 0, 2, 8, 2, 0 };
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
        public int        RissBonusS;          // pro gefressener Beute so viele s Cooldown gutgeschrieben, unter den Essern geteilt (0 = aus)
        public int        DichteMax;           // so viele Artgenossen in DichteRadius: keine Fortpflanzung (0 = aus)
        public int        DichteRadius;        // Umkreis für DichteMax (Tschebyschew)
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
            ReproCooldownS = 180, Wurfgroesse = 2, // 60 s: +40 %/min; 120 s: 10.000 Hasen in 20 Spielmin (Tick 5 s); 300 s / 1 Junges: nur Ersatz
            DichteMax = 10, DichteRadius = 5, // Hasendeckel: im Gedränge kein Nachwuchs, nur am Rand - die Population breitet sich aus statt sich zu stapeln (17.000 Hasen ohne)
            GruppeMin = 3, GruppeMax = 5 },
        // Wolf (1): jagt Hasen, flieht vor Tiger und Berggeist.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.05f, Wahrnehmungsradius = 6,
            BeuteMaske = Maske(NpcArt.Hase), BedrohungMaske = Maske(NpcArt.Tiger, NpcArt.Berggeist),
            Ernaehrung = Ernaehrung.Fleisch,
            SprintSchritte = 3, SprintDauerS = 8, ErholungS = 10, Schaden = 20,
            Masse = 40f, SpawnGewicht = 2f, LebensdauerS = 1500,
            // Nachwuchs kostet Beute: 1800 s ohne Risse (länger als ein erwachsenes Leben = kein Wurf), jeder
            // gefressene Hase bringt 200 s (im Rudel geteilt). Einzelwolf mit Riss alle 100 s: alle ~600 s ein Wurf.
            // Vorher fester Cooldown 600 s / Wurf 2: Rudel wuchsen auf 700 Wölfe, fraßen alle Gehege leer, verhungerten.
            ReproCooldownS = 1800, RissBonusS = 200, Wurfgroesse = 2,
            // Revier: ab 6 anderen Wölfen in 20 Feldern kein Nachwuchs (~24 pro 80x80-Gehege). Ohne schwang
            // die Kopplung über Beute zu stark: bis 117 Wölfe pro Gehege, Hasen ausgerottet, Wölfe verhungert.
            DichteMax = 6, DichteRadius = 20,
            GruppeMin = 3, GruppeMax = 4 },
        // Tiger (2): Spitzenprädator, fürchtet nichts.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.04f, Wahrnehmungsradius = 7,
            BeuteMaske = Maske(NpcArt.Hase, NpcArt.Wolf), BedrohungMaske = 0,
            Ernaehrung = Ernaehrung.Fleisch,
            SprintSchritte = 3, SprintDauerS = 6, ErholungS = 12, Schaden = 30,
            Masse = 200f, SpawnGewicht = 1f, LebensdauerS = 2400,
            ReproCooldownS = 400, Wurfgroesse = 1,
            GreiftSpielerAn = true },
        // Wanderer (3): Allesfresser, flieht vor Raubtieren und Räubern.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.05f, Wahrnehmungsradius = 4,
            BeuteMaske = Maske(NpcArt.Hase), BedrohungMaske = Maske(NpcArt.Wolf, NpcArt.Tiger, NpcArt.Raeuber),
            Ernaehrung = Ernaehrung.Alles,
            SprintSchritte = 2, SprintDauerS = 3, ErholungS = 10, Schaden = 8,
            Masse = 60f, SpawnGewicht = 5f, LebensdauerS = 3600,
            ReproCooldownS = 300, Wurfgroesse = 1,
            GruppeMin = 3, GruppeMax = 6 },
        // Einsiedler (4): bleibt an Ort, sammelt Kräuter, meidet Räuber und Besucher.
        new NpcVerhalten { WandertBeiLeerlauf = false, WanderChance = 0f, Wahrnehmungsradius = 3,
            BeuteMaske = 0, BedrohungMaske = Maske(NpcArt.Raeuber),
            FliehtVorSpielern = true, Ernaehrung = Ernaehrung.Pflanzen,
            SprintSchritte = 1, Schaden = 0,
            Masse = 60f, SpawnGewicht = 1f, LebensdauerS = 4000,
            ReproCooldownS = 600, Wurfgroesse = 1 },
        // Raeuber (5): überfällt Menschen und jagt Hasen, pirscht sich an Spieler heran.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.07f, Wahrnehmungsradius = 6,
            BeuteMaske = Maske(NpcArt.Wanderer, NpcArt.Einsiedler, NpcArt.Hase), BedrohungMaske = Maske(NpcArt.Tiger),
            NaehertSichSpielern = true, Ernaehrung = Ernaehrung.Alles,
            SprintSchritte = 2, SprintDauerS = 5, ErholungS = 10, Schaden = 15,
            Masse = 70f, SpawnGewicht = 2f, LebensdauerS = 3000,
            ReproCooldownS = 400, Wurfgroesse = 1,
            GruppeMin = 2, GruppeMax = 3,
            GreiftSpielerAn = true },
        // Fuchsgeist (6): Trickster, jagt Hasen, flieht vor Berggeist.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.06f, Wahrnehmungsradius = 5,
            BeuteMaske = Maske(NpcArt.Hase), BedrohungMaske = Maske(NpcArt.Berggeist),
            Ernaehrung = Ernaehrung.Fleisch,
            SprintSchritte = 3, SprintDauerS = 8, ErholungS = 8, Schaden = 20,
            Masse = 30f, SpawnGewicht = 1.5f, LebensdauerS = 6000,
            ReproCooldownS = 500, Wurfgroesse = 1 },
        // KranichFee (7): scheu, flieht vor fast allem und vor Spielern.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.03f, Wahrnehmungsradius = 6,
            BeuteMaske = 0, BedrohungMaske = Maske(NpcArt.Wolf, NpcArt.Tiger, NpcArt.Raeuber, NpcArt.Fuchsgeist),
            FliehtVorSpielern = true, Ernaehrung = Ernaehrung.Pflanzen,
            SprintSchritte = 2, SprintDauerS = 6, ErholungS = 10, Schaden = 0,
            Masse = 10f, SpawnGewicht = 2f, LebensdauerS = 6000,
            ReproCooldownS = 500, Wurfgroesse = 1,
            GruppeMin = 2, GruppeMax = 3 },
        // Berggeist (8): stoischer Wächter, braucht keine Nahrung, unsterblich, sehr selten Nachwuchs.
        new NpcVerhalten { WandertBeiLeerlauf = true, WanderChance = 0.02f, Wahrnehmungsradius = 4,
            BeuteMaske = 0, BedrohungMaske = 0, Ernaehrung = Ernaehrung.Keine,
            SprintSchritte = 1, Schaden = 0,
            Masse = 500f, SpawnGewicht = 1f, LebensdauerS = 0,
            ReproCooldownS = 1800, Wurfgroesse = 1 },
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

    // Nicht Public: durch Überweidung zu Strand verödete Kacheln abseits des Wassers - werden zum
    // Fälligkeitszeitpunkt wieder Ebene (BodenErholen). Strand in Wassernähe bekommt keinen Eintrag.
    [SpacetimeDB.Table(Accessor = "Erholung")]
    public partial struct Erholung
    {
        [PrimaryKey] public ulong TileId;
        public long FaelligAbUs;
    }

    // Nicht Public: aus verödetem Strand erholte Ebene (BodenErholen). Sie verödet erst wieder, wenn
    // ihre Kräuter einmal ganz nachgewachsen sind - sonst wurde sie beim ersten nachgewachsenen und
    // gleich gefressenen Kraut wieder Strand (Versuch 2026-11-28: Strand wuchs trotz Erholung weiter).
    [SpacetimeDB.Table(Accessor = "Schonung")]
    public partial struct Schonung
    {
        [PrimaryKey] public ulong TileId;
    }

    // Nicht Public: Terrain-Version pro Karte, bei jeder Biom- oder Kräuteränderung erhöht.
    // Der Terrain-Cache (BiomKarte/KraeuterKarte) lädt neu, sobald die Version nicht mehr passt.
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
        var neu = new SimUhr { Id = 0, Tick = 0, ZeitUs = ctx.Timestamp.MicrosecondsSinceUnixEpoch, Faktor = ZEITRAFFER_START };
        ctx.Db.SimUhr.Insert(neu);
        return neu;
    }

    // Aktuelle Spielzeit für Reducer außerhalb des Ticks (Editor, Spielerangriff).
    private static long SimJetzt(ReducerContext ctx) => UhrLesen(ctx).ZeitUs;

    // Gestaffelter Takt: ein NPC kommt in jedem takt-ten Tick dran, verschiedene NPCs in verschiedenen.
    private static bool ImTakt(ulong npcId, ulong tick, int takt) => (npcId + tick) % (ulong)takt == 0;

    // Modulspeicher: letzter 5-s-Echtzeittakt für die Heilung an Siedlungen.
    private static long LETZTER_HEILTAKT = -1;

    // Editor: Zeitraffer = NpcTicks pro echter Sekunde (1 = Echtzeit). Wirkt sofort.
    [SpacetimeDB.Reducer]
    public static void ZeitrafferSetzen(ReducerContext ctx, byte faktor)
    {
        if (!EditorAuthorized(ctx)) return;
        faktor = (byte)Math.Clamp((int)faktor, 1, ZEITRAFFER_MAX);
        var u = UhrLesen(ctx);
        u.Faktor = faktor;
        ctx.Db.SimUhr.Id.Update(u);
        var alt = new List<ulong>();
        foreach (var t in ctx.Db.NpcTickTimer.Iter()) alt.Add(t.ScheduledId);
        foreach (var id in alt) ctx.Db.NpcTickTimer.ScheduledId.Delete(id);
        ctx.Db.NpcTickTimer.Insert(new NpcTickTimer { ScheduledId = 0, ScheduledAt = new ScheduleAt.Interval(TickIntervall(faktor)) });
        Log.Info($"Editor setzt Zeitraffer auf {faktor}x (NpcTick alle {TickIntervall(faktor).TotalMilliseconds} ms).");
    }

    // ---------------------------------------------------------------- Biom-Cache

    // Begehbarkeit ist der teuerste Teil der NPC-Ticks: ein WorldTile-Find pro Nachbarfeld
    // kostet im WASM-Interpreter viel (Lasttest: ~15.000 Finds/Tick bei 3.700 NPCs). Der Cache
    // hält die Biome einer Karte als byte[] im Modulspeicher. Er wird nie direkt verändert,
    // sondern bei abweichender TerrainStand-Version komplett aus der DB neu geladen - dadurch
    // bleibt er auch bei zurückgerollten Transaktionen oder mehreren Modulinstanzen korrekt.
    private const byte BIOM_UNBEKANNT = 255; // Kachel ohne Zeile: gilt wie in IstBegehbar als begehbar

    // Biom und Kräutermenge je Kachel (x + y*WELT_BREITE). Die Arrays eines Eintrags werden nie
    // verändert: Änderungen erzeugen Kopien unter einer neuen Version (TerrainCachePatchen).
    private sealed class BiomCacheEintrag
    {
        public ulong  Version;
        public byte[] Biome = Array.Empty<byte>();
        public byte[] Kraeuter = Array.Empty<byte>();
    }
    private static readonly Dictionary<uint, BiomCacheEintrag> BIOM_CACHE = new();

    private static BiomCacheEintrag TerrainCache(ReducerContext ctx, uint mapId)
    {
        ulong version = ctx.Db.TerrainStand.MapId.Find(mapId)?.Version ?? 0;
        if (BIOM_CACHE.TryGetValue(mapId, out var e) && e.Version == version) return e;

        var biome = new byte[WELT_BREITE * WELT_HOEHE];
        var kraeuter = new byte[WELT_BREITE * WELT_HOEHE];
        Array.Fill(biome, BIOM_UNBEKANNT);
        foreach (var t in ctx.Db.WorldTile.MapId.Filter(mapId))
            if (t.X >= 0 && t.X < WELT_BREITE && t.Y >= 0 && t.Y < WELT_HOEHE)
            {
                biome[t.X + t.Y * WELT_BREITE] = t.BiomTyp;
                kraeuter[t.X + t.Y * WELT_BREITE] = t.KraeuterMenge;
            }
        e = new BiomCacheEintrag { Version = version, Biome = biome, Kraeuter = kraeuter };
        BIOM_CACHE[mapId] = e;
        return e;
    }

    private static byte[] BiomKarte(ReducerContext ctx, uint mapId) => TerrainCache(ctx, mapId).Biome;
    private static byte[] KraeuterKarte(ReducerContext ctx, uint mapId) => TerrainCache(ctx, mapId).Kraeuter;

    private static ulong TerrainVersionErhoehen(ReducerContext ctx, uint mapId)
    {
        var stand = ctx.Db.TerrainStand.MapId.Find(mapId);
        ulong neu = (stand?.Version ?? 0) + 1;
        if (stand == null) ctx.Db.TerrainStand.Insert(new TerrainStand { MapId = mapId, Version = neu });
        else ctx.Db.TerrainStand.MapId.Update(new TerrainStand { MapId = mapId, Version = neu });
        return neu;
    }

    // Biom-Änderung durch die Simulation (Überweidung): sofort im Tick-lokalen Array sichtbar
    // (bei Bedarf vorher kopiert - der Cache selbst wird nie verändert) und für BiomAenderungenSpeichern
    // vorgemerkt. Die WorldTile-Zeile schreibt der Aufrufer.
    private static void BiomAendern(KartenZustand k, int x, int y, byte biom)
    {
        int idx = x + y * WELT_BREITE;
        if (BIOM_CACHE.TryGetValue(k.MapId, out var e) && ReferenceEquals(k.Biome, e.Biome))
            k.Biome = (byte[])k.Biome.Clone();
        k.Biome[idx] = biom;
        k.BiomAenderungen.Add((idx, biom));
    }

    // Kräutermenge durch die Simulation (Fressen, Sippen-Ernte): wie BiomAendern. Die
    // WorldTile-Zeile schreibt der Aufrufer.
    private static void KraeuterAendern(KartenZustand k, int idx, byte menge)
    {
        if (BIOM_CACHE.TryGetValue(k.MapId, out var e) && ReferenceEquals(k.Kraeuter, e.Kraeuter))
            k.Kraeuter = (byte[])k.Kraeuter.Clone();
        k.Kraeuter[idx] = menge;
        k.KraeuterAenderungen.Add((idx, menge));
    }

    // Einmal pro Tick: Terrain-Version erhöhen und den Cache als geänderte Kopie unter der neuen
    // Version ablegen, statt 65.536 Kacheln neu zu laden. Rollt die Transaktion zurück, passt
    // die Version nicht mehr und der nächste Tick lädt komplett neu.
    private static void TerrainAenderungenSpeichern(ReducerContext ctx, KartenZustand k) =>
        TerrainCachePatchen(ctx, k.MapId, k.BiomAenderungen, k.KraeuterAenderungen);

    private static void BiomCachePatchen(ReducerContext ctx, uint mapId, List<(int Idx, byte Biom)> aenderungen) =>
        TerrainCachePatchen(ctx, mapId, aenderungen, null);

    // Die WorldTile-Zeilen sind schon geschrieben: Version erhöhen, Cache-Kopie patchen (nur das
    // geänderte Array wird kopiert). Jede Biom- oder Kräuteränderung muss hier oder über
    // TerrainVersionErhoehen laufen, sonst sehen die NPC-Ticks veraltetes Gelände.
    private static void TerrainCachePatchen(ReducerContext ctx, uint mapId,
        List<(int Idx, byte Biom)>? biomAenderungen, List<(int Idx, byte Menge)>? kraeuterAenderungen)
    {
        bool biomNeu = biomAenderungen != null && biomAenderungen.Count > 0;
        bool kraeuterNeu = kraeuterAenderungen != null && kraeuterAenderungen.Count > 0;
        if (!biomNeu && !kraeuterNeu) return;
        ulong version = TerrainVersionErhoehen(ctx, mapId);
        if (!BIOM_CACHE.TryGetValue(mapId, out var e) || e.Version != version - 1) return; // sonst lädt TerrainCache neu
        var biome = e.Biome;
        if (biomNeu)
        {
            biome = (byte[])biome.Clone();
            foreach (var (idx, biom) in biomAenderungen!) biome[idx] = biom;
        }
        var kraeuter = e.Kraeuter;
        if (kraeuterNeu)
        {
            kraeuter = (byte[])kraeuter.Clone();
            foreach (var (idx, menge) in kraeuterAenderungen!) kraeuter[idx] = menge;
        }
        BIOM_CACHE[mapId] = new BiomCacheEintrag { Version = version, Biome = biome, Kraeuter = kraeuter };
    }

    // Strand in Wassernähe bleibt Strand (Küste), überall sonst wird er wieder Ebene.
    private static bool WasserInNaehe(byte[] biome, int x, int y)
    {
        for (int dy = -STRAND_WASSER_RADIUS; dy <= STRAND_WASSER_RADIUS; dy++)
        for (int dx = -STRAND_WASSER_RADIUS; dx <= STRAND_WASSER_RADIUS; dx++)
        {
            int cx = x + dx, cy = y + dy;
            if (cx < 0 || cx >= WELT_BREITE || cy < 0 || cy >= WELT_HOEHE) continue;
            if (biome[cx + cy * WELT_BREITE] == (byte)Biom.Wasser) return true;
        }
        return false;
    }

    // Alle ERHOLUNG_TAKT Ticks: verödeter Strand, dessen Erholungszeit um ist, wird wieder Ebene (ohne Kräuter,
    // die wachsen danach normal nach) und bleibt geschont (Schonung), bis sie einmal voll ist. Hat der Editor die Kachel inzwischen umgestaltet, verfällt
    // der Eintrag nur.
    private static void BodenErholen(ReducerContext ctx, long jetzt)
    {
        var faellig = new List<Erholung>();
        foreach (var e in ctx.Db.Erholung.Iter())
            if (e.FaelligAbUs <= jetzt) faellig.Add(e);
        if (faellig.Count == 0) return;

        var proKarte = new Dictionary<uint, List<(int Idx, byte Biom)>>();
        foreach (var e in faellig)
        {
            ctx.Db.Erholung.TileId.Delete(e.TileId);
            var tile = ctx.Db.WorldTile.TileId.Find(e.TileId);
            if (tile == null || tile.Value.BiomTyp != (byte)Biom.Strand) continue;
            var t = tile.Value;
            if (WasserInNaehe(BiomKarte(ctx, t.MapId), t.X, t.Y)) continue; // Editor hat Wasser daneben gesetzt
            t.BiomTyp = (byte)Biom.Ebene;
            ctx.Db.WorldTile.TileId.Update(t);
            NachwachsenPlanen(ctx, e.TileId, jetzt);
            if (ctx.Db.Schonung.TileId.Find(e.TileId) == null) ctx.Db.Schonung.Insert(new Schonung { TileId = e.TileId });
            if (!proKarte.TryGetValue(t.MapId, out var liste)) proKarte[t.MapId] = liste = new();
            liste.Add((t.X + t.Y * WELT_BREITE, t.BiomTyp));
        }
        foreach (var (mapId, liste) in proKarte) BiomCachePatchen(ctx, mapId, liste);
    }

    // Gleiche Regel wie IstBegehbar (BiomBegehbar + blockierende Gebäude), nur aus dem Cache
    // bzw. der Tick-lokalen Kopie, in der SippenLaden Gebäude als BIOM_GEBAEUDE markiert.
    private static bool Begehbar(byte[] biome, int x, int y)
    {
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return false;
        byte b = biome[x + y * WELT_BREITE];
        return b == BIOM_UNBEKANNT || (b != BIOM_GEBAEUDE && BiomBegehbar(b));
    }

    // Ein NPC pro Kachel: belegt zählt NPCs je Kachel (x + y*WELT_BREITE, gesättigt bei 255);
    // null = Belegung ignorieren. Spieler zählen nicht. Steht ein NPC schon auf einer belegten
    // Kachel (Altbestand, Editor-Einzelplatzierung), darf er sie verlassen.
    private static bool Frei(byte[] biome, byte[]? belegt, int x, int y) =>
        Begehbar(biome, x, y) && (belegt == null || belegt[x + y * WELT_BREITE] == 0);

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
        public byte[]       Biome = Array.Empty<byte>(); // aus BiomKarte (Cache)
        public List<(int Idx, byte Biom)> BiomAenderungen = new(); // Überweidung in diesem Tick
        public byte[]       Kraeuter = Array.Empty<byte>(); // aus KraeuterKarte (Cache)
        public List<(int Idx, byte Menge)> KraeuterAenderungen = new(); // gefressen/geerntet in diesem Tick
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
            Kraeuter         = KraeuterKarte(ctx, mapId),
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
            if (npc.PosX >= 0 && npc.PosX < WELT_BREITE && npc.PosY >= 0 && npc.PosY < WELT_HOEHE) Belegen(k.Belegt, npc.PosX, npc.PosY);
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
        Freigeben(k.Belegt, npc.PosX, npc.PosY);
        NpcEntfernen(ctx, npc.NpcId);
    }

    // ---------------------------------------------------------------- Spawn

    private static void NpcsPlatzieren(ReducerContext ctx, uint mapId)
    {
        long jetzt = SimJetzt(ctx);
        var biome = BiomKarte(ctx, mapId);
        var belegt = BelegungLaden(ctx, mapId);
        foreach (var tile in ctx.Db.WorldTile.MapId.Filter(mapId))
        {
            if (tile.BiomTyp == (byte)Biom.Wasser || tile.BiomTyp == (byte)Biom.Berg) continue;
            if (belegt[tile.X + tile.Y * WELT_BREITE] != 0) continue;

            float chance = NPC_SPAWN_CHANCE[tile.BiomTyp];
            if (chance <= 0f || ctx.Rng.NextDouble() >= chance) continue;

            var kategorie = KategorieWuerfeln(ctx, NPC_KATEGORIE_GEWICHTE[tile.BiomTyp]);
            byte art = ArtWuerfeln(ctx, kategorie);
            GruppeSpawnen(ctx, biome, belegt, mapId, art, tile.X, tile.Y, jetzt);
        }
    }

    // Einzelgänger oder - bei GruppeMax > 1 - ein Rudel/eine Herde um (x, y) herum.
    private static void GruppeSpawnen(ReducerContext ctx, byte[] biome, byte[] belegt, uint mapId, byte art, short x, short y, long jetzt)
    {
        var p = NPC_VERHALTEN[art];
        byte kategorie = KategorieFuerArt(art);
        Belegen(belegt, x, y);
        if (p.GruppeMax <= 1)
        {
            NpcEinfuegen(ctx, mapId, kategorie, art, x, y, jetzt, verteilt: true);
            return;
        }
        ulong sippeId = art == (byte)NpcArt.Wanderer ? SippeAnlegen(ctx, mapId).SippeId : 0;
        var gruender = NpcEinfuegen(ctx, mapId, kategorie, art, x, y, jetzt, verteilt: true, gruendetGruppe: true, sippeId: sippeId);
        int groesse = ctx.Rng.Next(p.GruppeMin, p.GruppeMax + 1);
        short px = x, py = y;
        for (int m = 1; m < groesse; m++)
        {
            if (!ZufaelligerSchritt(ctx, biome, belegt, px, py, out short mx, out short my)) break;
            Belegen(belegt, mx, my);
            NpcEinfuegen(ctx, mapId, kategorie, art, mx, my, jetzt, verteilt: true, gruppeId: gruender.NpcId, sippeId: sippeId);
            px = mx; py = my;
        }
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
        var uhr = UhrLesen(ctx);
        uhr.Tick++;
        uhr.ZeitUs += SIM_TICK_US;
        ctx.Db.SimUhr.Id.Update(uhr);
        TimerAbgleichen(ctx, timer, uhr.Faktor);
        long jetzt = uhr.ZeitUs;
        ulong tick = uhr.Tick;

        // Etwa alle 30 s echter Zeit die Laufzeit messbar machen: Stopwatch liefert in WASM keine
        // brauchbaren Werte, aber der Host stempelt jede Logzeile mit echter Uhrzeit - die
        // Differenz zwischen "Start" und "Ende" ist die Tick-Dauer (scripts/tick_dauer.sh).
        bool messen = tick % (30UL * Math.Max((byte)1, uhr.Faktor)) == 0;
        if (messen) Log.Info("NpcTick Start");

        long heilTakt = ctx.Timestamp.MicrosecondsSinceUnixEpoch / (long)(OEKO_TICK_INTERVALL.TotalMilliseconds * 1000);
        bool heilen = heilTakt != LETZTER_HEILTAKT;
        LETZTER_HEILTAKT = heilTakt;

        if (tick % NACHWACHS_TAKT == 0) RessourcenNachwachsen(ctx, jetzt);
        if (tick % ERHOLUNG_TAKT == 0) BodenErholen(ctx, jetzt);
        int gesamt = 0;
        foreach (var map in ctx.Db.WorldMeta.Iter())
            gesamt += KarteTicken(ctx, map.MapId, jetzt, tick, heilen);
        if (messen) Log.Info($"NpcTick Ende: {gesamt} NPCs");
    }

    private static int KarteTicken(ReducerContext ctx, uint mapId, long jetzt, ulong tick, bool heilen)
    {
        var k = KarteLaden(ctx, mapId, jetzt);
        if (k == null) return 0;
        for (int i = 0; i < k.Npcs.Length; i++)
            if (!k.Tot[i]) NpcHandeln(ctx, k, i, jetzt);
        VerhaltenZaehlen(k, jetzt);
        OekoKarte(ctx, k, jetzt, tick, heilen);
        ZustandSpeichern(ctx, k);
        TerrainAenderungenSpeichern(ctx, k);
        EinblickeSchreiben(ctx, k, jetzt);
        // Einmal pro Spielminute Bestand loggen und in OekoVerlauf schreiben.
        if (NeueVerlaufsMinute(k.MapId, jetzt)) VerlaufSchreiben(ctx, k, jetzt);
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

        // Rudeljagd: ein Mitglied jagt gerade -> mitlaufen, auch satt (sonst steht der Rest beim
        // Riss zu weit weg, um mitzufressen - Insel-Versuch: zwei von vier Wölfen nie satt).
        if (Rudeljagd(ctx, k, i, p, jetzt)) { k.Aktionen[i] = (byte)Aktion.Rudeljagd; return; }

        if (hungrig && (p.Ernaehrung == Ernaehrung.Pflanzen || p.Ernaehrung == Ernaehrung.Alles))
        {
            if (KraeuterFressen(ctx, k, i, jetzt)) { k.Aktionen[i] = (byte)Aktion.Fressen; return; }
            if (FutterSuchen(k, i, out int fx, out int fy))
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

        // Paarungsbereit (also satt): aktiv auf einen ebenfalls bereiten Artgenossen zugehen.
        // Vorher hingen Wölfe mit 600 s Cooldown fest, weil selten zwei Bereite in PARTNER_RADIUS standen.
        if (Partnersuche(ctx, k, i, p, jetzt)) { k.Aktionen[i] = (byte)Aktion.Partnersuche; return; }

        // Paarungsbereit, aber im Gedränge (DichteMax): vom Schwerpunkt der Artgenossen weg ziehen,
        // bis wieder Platz ist - Ausbreitung statt Warten (Lauf 11: Jungrudel blieben satt neben den
        // Eltern, alle im Gedränge, Wölfe 2 h lang bei 8 pro Gehege; Hasen hockten in einer Ecke).
        if (Abwandern(ctx, k, i, p, jetzt)) { k.Aktionen[i] = (byte)Aktion.Abwandern; return; }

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
            if (ZufaelligerSchritt(ctx, k.Biome, k.Belegt, n.PosX, n.PosY, out short wx, out short wy))
            {
                k.Aktionen[i] = (byte)Aktion.Wandern;
                Bewegen(k, i, wx, wy);
            }
        }
    }

    // Mindestens DichteMax lebende Artgenossen (ohne sich selbst) in DichteRadius?
    private static bool Gedraenge(KartenZustand k, int i, in NpcVerhalten p)
        => Gedraenge(k, i, p, out _, out _);

    // Wie oben, zählt aber alle und liefert ihren Schwerpunkt (nur gültig bei true).
    private static bool Gedraenge(KartenZustand k, int i, in NpcVerhalten p, out int mitteX, out int mitteY)
    {
        var s = k.Npcs[i];
        int anzahl = 0, radius = p.DichteRadius;
        long summeX = 0, summeY = 0;
        int cy1 = NpcRaster.Zy(s.PosY + radius), cx1 = NpcRaster.Zx(s.PosX + radius);
        for (int cy = NpcRaster.Zy(s.PosY - radius); cy <= cy1; cy++)
        for (int cx = NpcRaster.Zx(s.PosX - radius); cx <= cx1; cx++)
        {
            var zelle = k.Raster.Zelle(cx, cy);
            if (zelle == null) continue;
            for (int t = 0; t < zelle.Count; t++)
            {
                int j = zelle[t];
                if (j == i || k.Tot[j] || k.Npcs[j].Art != s.Art) continue;
                if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, s.PosX, s.PosY) > radius) continue;
                anzahl++; summeX += k.Npcs[j].PosX; summeY += k.Npcs[j].PosY;
            }
        }
        mitteX = anzahl > 0 ? (int)(summeX / anzahl) : s.PosX;
        mitteY = anzahl > 0 ? (int)(summeY / anzahl) : s.PosY;
        return anzahl >= p.DichteMax;
    }

    // Gruppenmitglied, dessen Gründer noch führt? Dann folgt es über den Zusammenhalt.
    private static bool FolgtGruender(KartenZustand k, int i)
    {
        var z = k.Zustand[i];
        return z.GruppeId != 0 && z.GruppeId != k.Npcs[i].NpcId && k.IndexVonId.TryGetValue(z.GruppeId, out int gruender)
            && !k.Tot[gruender] && k.Zustand[gruender].GruppeId == z.GruppeId;
    }

    // Paarungsbereit im Gedränge: einen Schritt Richtung "weg vom Schwerpunkt der Artgenossen in
    // DichteRadius". Jeden Tick neu - steht genug Abstand, greift Gedraenge nicht mehr und es endet.
    // Nur Einzelgänger/Gründer, die Gruppe folgt über den Zusammenhalt.
    private static bool Abwandern(ReducerContext ctx, KartenZustand k, int i, in NpcVerhalten p, long jetzt)
    {
        var s = k.Npcs[i];
        if (p.DichteMax <= 0 || s.Art >= NPC_ARTEN || k.Zustand[i].Aufgabe != 0) return false;
        if (!Fortpflanzungsbereit(p, k.Zustand[i], jetzt) || FolgtGruender(k, i)) return false;
        if (!Gedraenge(k, i, p, out int mx, out int my)) return false;

        double dx = s.PosX - mx, dy = s.PosY - my, laenge = Math.Sqrt(dx * dx + dy * dy);
        double winkel = laenge < 0.5 ? ctx.Rng.NextDouble() * Math.PI * 2 : Math.Atan2(dy, dx);
        // Geradeaus, sonst leicht seitlich (Wand/Wasser im Weg).
        for (int versuch = 0; versuch < 5; versuch++)
        {
            double w = winkel + (versuch == 0 ? 0 : (versuch % 2 == 1 ? 1 : -1) * ((versuch + 1) / 2) * Math.PI / 4);
            int zx = s.PosX + (int)Math.Round(Math.Cos(w) * p.DichteRadius);
            int zy = s.PosY + (int)Math.Round(Math.Sin(w) * p.DichteRadius);
            if (zx < 0 || zy < 0 || zx >= WELT_BREITE || zy >= WELT_HOEHE) continue;
            Laufen(ctx, k, i, zx, zy, weg: false, sprint: false, jetzt);
            if (k.Npcs[i].PosX != s.PosX || k.Npcs[i].PosY != s.PosY) return true;
        }
        return false; // eingeklemmt: normales Verhalten (Zusammenhalt, Wandern)
    }

    // Nächster ebenfalls paarungsbereiter Artgenosse in Wahrnehmungsweite: hingehen; steht er schon in
    // PARTNER_RADIUS, stehen bleiben, bis die Fortpflanzungsprüfung (FORTPFLANZUNG_TAKT) greift.
    // false = nicht bereit oder keiner in Sicht (dann normales Verhalten).
    private static bool Partnersuche(ReducerContext ctx, KartenZustand k, int i, in NpcVerhalten p, long jetzt)
    {
        var s = k.Npcs[i];
        if (s.Art >= NPC_ARTEN || !Fortpflanzungsbereit(p, k.Zustand[i], jetzt)) return false;
        if (p.DichteMax > 0 && Gedraenge(k, i, p)) return false; // hier gibt es ohnehin keinen Nachwuchs
        int radius = p.Wahrnehmungsradius;
        int beste = radius + 1, zx = 0, zy = 0;
        int cy1 = NpcRaster.Zy(s.PosY + radius), cx1 = NpcRaster.Zx(s.PosX + radius);
        for (int cy = NpcRaster.Zy(s.PosY - radius); cy <= cy1; cy++)
        for (int cx = NpcRaster.Zx(s.PosX - radius); cx <= cx1; cx++)
        {
            var zelle = k.Raster.Zelle(cx, cy);
            if (zelle == null) continue;
            for (int t = 0; t < zelle.Count; t++)
            {
                int j = zelle[t];
                if (j == i || k.Tot[j] || k.Npcs[j].Art != s.Art) continue;
                int dist = Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, s.PosX, s.PosY);
                if (dist >= beste || !Fortpflanzungsbereit(p, k.Zustand[j], jetzt)) continue;
                beste = dist; zx = k.Npcs[j].PosX; zy = k.Npcs[j].PosY;
            }
        }
        if (beste > radius) return false;
        if (beste > PARTNER_RADIUS) Laufen(ctx, k, i, zx, zy, weg: false, sprint: false, jetzt);
        else { k.AktZielGesetzt[i] = true; k.AktZielX[i] = (short)zx; k.AktZielY[i] = (short)zy; }
        return true;
    }

    // Läuft zum Streifzugziel in ZielX/ZielY (Aufgabe bleibt Keine), wählt bei Ankunft oder
    // Blockade ein neues. Nur für Einzelgänger und Gruppengründer ohne Sippenaufgabe.
    private static bool Streifzug(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        ref var z = ref k.Zustand[i];
        var n = k.Npcs[i];
        if (z.Aufgabe != 0) return false;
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
                int d = ctx.Rng.Next(STREIFZUG_MIN, STREIFZUG_MAX + 1);
                int x = n.PosX + (int)(Math.Cos(winkel) * d), y = n.PosY + (int)(Math.Sin(winkel) * d);
                if (!Begehbar(k.Biome, x, y)) continue;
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
            z.ZielX = 0; z.ZielY = 0; // festgefahren (Wasser/Berg im Weg) -> nächstes Mal neues Ziel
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
        bool deckung = false)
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
            if (!SchrittRichtung(k.Biome, k.Belegt, n.PosX, n.PosY, zx, zy, weg, out short nx, out short ny)) break;
            Bewegen(k, i, nx, ny);
        }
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
        x >= 0 && x < WELT_BREITE && y >= 0 && y < WELT_HOEHE && k.Biome[x + y * WELT_BREITE] == (byte)Biom.Wald;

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
            var p = NPC_VERHALTEN[k.Npcs[j].Art];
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
        }
    }

    // Frisst eine Kräutereinheit von der eigenen Kachel, falls vorhanden; ist eine Ebene danach kahl,
    // verödet sie zu Strand (Wald verödet durch Fressen nicht). Verödeter Strand wird nach
    // STRAND_ERHOLUNG_S wieder Ebene (Erholung/BodenErholen) - die verödet erst wieder, wenn sie
    // einmal voll nachgewachsen ist (Schonung).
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
        // Überweidung: kahlgefressene Ebene wird Strand (dort wächst nichts). Wald nicht - die Bäume
        // bleiben stehen, Wald wird erst Ebene, wenn sein Holz abgeerntet ist (Ernten, Sippen.cs).
        if (t.KraeuterMenge == 0 && t.BiomTyp == (byte)Biom.Ebene && ctx.Db.Schonung.TileId.Find(tileId) == null)
        {
            t.BiomTyp = (byte)Biom.Strand;
            t.Holz = Math.Min(t.Holz, HOLZ_MAX[t.BiomTyp]);
            BiomAendern(k, n.PosX, n.PosY, t.BiomTyp);
            if (t.BiomTyp == (byte)Biom.Strand && !WasserInNaehe(k.Biome, n.PosX, n.PosY))
            {
                var erholung = new Erholung { TileId = tileId, FaelligAbUs = jetzt + STRAND_ERHOLUNG_S * US_PRO_S };
                if (ctx.Db.Erholung.TileId.Find(tileId) == null) ctx.Db.Erholung.Insert(erholung);
                else ctx.Db.Erholung.TileId.Update(erholung);
            }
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
            if (!Frei(k.Biome, k.Belegt, x, y)) continue; // dort frisst schon ein anderer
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
    private static bool SchrittRichtung(byte[] biome, byte[]? belegt, short x, short y, int zielX, int zielY,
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
            if (!Frei(biome, belegt, cx, cy)) continue;

            int bewertung = weg ? distZiel : -distZiel; // größer ist immer besser
            if (!gefunden || bewertung > besteBewertung)
            {
                besteBewertung = bewertung; nx = (short)cx; ny = (short)cy; gefunden = true;
            }
        }
        return gefunden;
    }

    // Zufälliges begehbares Nachbarfeld (Reservoir-Auswahl, ohne Liste).
    private static bool ZufaelligerSchritt(ReducerContext ctx, byte[] biome, byte[]? belegt, short x, short y, out short nx, out short ny)
    {
        nx = x; ny = y;
        int gesehen = 0;
        for (int ndx = -1; ndx <= 1; ndx++)
        for (int ndy = -1; ndy <= 1; ndy++)
        {
            if (ndx == 0 && ndy == 0) continue;
            int cx = x + ndx, cy = y + ndy;
            if (!Frei(biome, belegt, cx, cy)) continue;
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

    private static void OekoKarte(ReducerContext ctx, KartenZustand k, long jetzt, ulong tick, bool heilen)
    {
        uint mapId = k.MapId;
        int n = k.Npcs.Length;
        var zaehler = Zaehler(mapId);
        var vz = Verhalten(mapId);

        // Tod durch Hunger oder Alter.
        for (int i = 0; i < n; i++)
        {
            if (k.Tot[i] || !ImTakt(k.Npcs[i].NpcId, tick, TOD_TAKT)) continue;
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

        GruppenBilden(k, tick);
        if (tick % SIPPEN_TAKT == 0) SippenOeko(ctx, k, jetzt);
        if (heilen) SiedlungenHeilen(ctx, k);

        // Fortpflanzung: satt, erwachsen, Cooldown abgelaufen, Partner gleicher Art in der Nähe -
        // geprüft alle FORTPFLANZUNG_TAKT Ticks pro NPC. Keine Populationsgrenzen - begrenzt wird nur
        // über Nahrung (Kräuter, Beute) und bei Sippen über die Siedlung. Nachwuchs entsteht auf
        // Nachbarkacheln.
        for (int i = 0; i < n; i++)
        {
            if (k.Tot[i] || !ImTakt(k.Npcs[i].NpcId, tick, FORTPFLANZUNG_TAKT)) continue;
            var npc = k.Npcs[i];
            var p = NPC_VERHALTEN[npc.Art];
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
            if (p.DichteMax > 0 && Gedraenge(k, i, p)) { vz.PaarungDichte[npc.Art]++; continue; }

            int partner = -1;
            foreach (int j in k.Raster.Umgebung(npc.PosX, npc.PosY, PARTNER_RADIUS))
            {
                if (j == i || k.Tot[j] || k.Npcs[j].Art != npc.Art) continue;
                if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, npc.PosX, npc.PosY) > PARTNER_RADIUS) continue;
                if (!Fortpflanzungsbereit(p, k.Zustand[j], jetzt)) continue;
                partner = j;
                break;
            }
            if (partner < 0) continue;
            vz.PaarungPartner[npc.Art]++;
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
                if (!ZufaelligerSchritt(ctx, k.Biome, k.Belegt, npc.PosX, npc.PosY, out short kx, out short ky)) break; // kein freies Nachbarfeld: kein (weiteres) Junges
                Belegen(k.Belegt, kx, ky);
                if (abspalten && neueGruppe == 0)
                    neueGruppe = NpcEinfuegen(ctx, mapId, npc.Kategorie, npc.Art, kx, ky, jetzt, verteilt: false, gruendetGruppe: true).NpcId;
                else
                    NpcEinfuegen(ctx, mapId, npc.Kategorie, npc.Art, kx, ky, jetzt, verteilt: false,
                        gruppeId: abspalten ? neueGruppe : gid, sippeId: sippe);
                if (!abspalten && gid != 0 && k.Gruppen.TryGetValue(gid, out var gw)) gw.Anzahl++;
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
    }

    // Gruppenbildung: Herdentiere (GruppeMax > 1, keine Sippe) ohne Gruppe oder in einer Gruppe
    // unter GruppeMin schließen sich der größten Gruppe ihrer Art in Sichtweite an, die noch unter
    // GruppeMax liegt; zwei Einzelgänger gründen zusammen eine. So werden aus versprengten
    // Überlebenden und einzeln (Editor) gesetzten Tieren wieder Rudel/Herden - mit Zusammenhalt,
    // gemeinsamem Alarm und geteilter Beute. Sippen (Wanderer) haben ihre eigene Logik.
    private static void GruppenBilden(KartenZustand k, ulong tick)
    {
        var v = Verhalten(k.MapId);
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i] || !ImTakt(k.Npcs[i].NpcId, tick, GRUPPEN_TAKT)) continue;
            var n = k.Npcs[i];
            if (n.Art >= NPC_ARTEN || n.SippeId != 0) continue;
            var p = NPC_VERHALTEN[n.Art];
            if (p.GruppeMax <= 1) continue;
            int eigene = GruppenGroesse(k, i);
            if (eigene >= Math.Max((int)p.GruppeMin, 2)) continue;

            ulong eigeneGid = k.Zustand[i].GruppeId;
            int bester = -1, besteGroesse = 0, besteDistanz = int.MaxValue;
            foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, p.Wahrnehmungsradius))
            {
                if (j == i || k.Tot[j]) continue;
                var o = k.Npcs[j];
                if (o.Art != n.Art || o.SippeId != 0) continue;
                if (eigeneGid != 0 && k.Zustand[j].GruppeId == eigeneGid) continue;
                int d = Cheb(o.PosX, o.PosY, n.PosX, n.PosY);
                if (d > p.Wahrnehmungsradius) continue;
                int groesse = GruppenGroesse(k, j);
                if (groesse < eigene || groesse >= p.GruppeMax) continue; // nur zur größeren, nicht in volle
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
        if (!k.Gruppen.TryGetValue(neu, out var g)) k.Gruppen[neu] = g = new Gruppe();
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
        ctx.Db.Nachwuchs.Insert(new Nachwuchs { TileId = tileId, FaelligAbUs = jetzt + NACHWACHS_S * US_PRO_S });
    }

    // Fällige Kacheln wachsen um je eine Einheit Holz nach, Kräuter nur mit KRAEUTER_NACHWACHS_CHANCE
    // (bis zum Biom-Maximum).
    private static void RessourcenNachwachsen(ReducerContext ctx, long jetzt)
    {
        var faellig = new List<Nachwuchs>();
        foreach (var nw in ctx.Db.Nachwuchs.Iter())
            if (nw.FaelligAbUs <= jetzt) faellig.Add(nw);

        var proKarte = new Dictionary<uint, List<(int Idx, byte Menge)>>();
        foreach (var nw in faellig)
        {
            var tile = ctx.Db.WorldTile.TileId.Find(nw.TileId);
            if (tile == null) { ctx.Db.Nachwuchs.TileId.Delete(nw.TileId); continue; }

            var t = tile.Value;
            byte maxK = t.BiomTyp < KRAEUTER_MAX.Length ? KRAEUTER_MAX[t.BiomTyp] : (byte)0;
            byte maxH = t.BiomTyp < HOLZ_MAX.Length ? HOLZ_MAX[t.BiomTyp] : (byte)0;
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
                ctx.Db.Nachwuchs.TileId.Update(new Nachwuchs { TileId = nw.TileId, FaelligAbUs = jetzt + NACHWACHS_S * US_PRO_S });
            else
                ctx.Db.Nachwuchs.TileId.Delete(nw.TileId);
        }
        foreach (var (mapId, liste) in proKarte) TerrainCachePatchen(ctx, mapId, null, liste);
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
            z.FeindBisUs = SimJetzt(ctx) + ALARM_S * US_PRO_S;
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

        // verteilt: zufälliges Alter/Hunger wie beim Kartenspawn - sonst altern Editor-Tiere im
        // Gleichschritt und sterben alle in derselben Minute (Insel-Versuch).
        NpcEinfuegen(ctx, mapId, kategorie, art, x, y, SimJetzt(ctx), verteilt: true);
    }

    // Editor: anzahl NPCs einer Art um (x, y) - Herdenarten (GruppeMax > 1) als eine Gruppe
    // (Wanderer als neue Sippe), Einzelgänger-Arten nebeneinander ohne Gruppe.
    [SpacetimeDB.Reducer]
    public static void NpcGruppeErstellen(ReducerContext ctx, uint mapId, byte art, short x, short y, byte anzahl)
    {
        if (!EditorAuthorized(ctx)) return;
        if (ctx.Db.WorldMeta.MapId.Find(mapId) == null) return;
        if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) return;
        if (art > (byte)NpcArt.Berggeist) return;
        int n = Math.Clamp((int)anzahl, 1, 12);

        long jetzt = SimJetzt(ctx);
        var biome = BiomKarte(ctx, mapId);
        var belegt = BelegungLaden(ctx, mapId);
        Belegen(belegt, x, y); // der erste steht, wo geklickt wurde
        byte kategorie = KategorieFuerArt(art);
        bool gruppe = n > 1 && NPC_VERHALTEN[art].GruppeMax > 1;
        ulong sippeId = gruppe && art == (byte)NpcArt.Wanderer ? SippeAnlegen(ctx, mapId).SippeId : 0;
        var erster = NpcEinfuegen(ctx, mapId, kategorie, art, x, y, jetzt, verteilt: true, gruendetGruppe: gruppe, sippeId: sippeId);
        int gesetzt = 1;
        short px = x, py = y;
        for (; gesetzt < n; gesetzt++)
        {
            if (!ZufaelligerSchritt(ctx, biome, belegt, px, py, out short mx, out short my)) break;
            Belegen(belegt, mx, my);
            NpcEinfuegen(ctx, mapId, kategorie, art, mx, my, jetzt, verteilt: true,
                gruppeId: gruppe ? erster.NpcId : 0, sippeId: sippeId);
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
        long jetzt = SimJetzt(ctx);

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
