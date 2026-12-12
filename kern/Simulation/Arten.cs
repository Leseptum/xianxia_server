namespace Xianxia.Simulation;

// Indiziert NPC_VERHALTEN und NPC_HP. Die übrigen Arten (Tiger, Menschen samt Sippen,
// Fabelwesen) wurden am 07.12.2026 entfernt; Menschen kamen am 10.12.2026 als Familien mit
// Langhaus zurück (nutzen das Bau-System, keine Sippen/Siedlungen/Gebäude).
// Clients spiegeln die Werte von Hand (NPC_ART_NAMES/NPC_FARBEN in npc.ts, NPC_ART_FARBEN in editorInfo.ts).
public enum NpcArt : byte
{
    Hase   = 0,
    Wolf   = 1,
    Mensch = 2,
}

public enum Ernaehrung : byte
{
    Keine    = 0, // wird nie hungrig
    Pflanzen = 1, // frisst Kräuter von Kacheln
    Fleisch  = 2, // jagt Beute (BeuteMaske)
    Alles    = 3  // jagt, wenn Beute in Sicht, sonst Kräuter
}

// Statisches Verhaltensprofil pro NpcArt - reine Balancing-Daten, der NpcTick liest
// sie generisch für jeden NPC aus. Beute-/BedrohungMaske sind Bitmasken über NpcArt.
// Alle Zeiten in Sekunden; Raten (WanderChance) gelten pro NpcTick (1 s).
public struct NpcVerhalten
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

public static class Arten
{
    public const int NPC_ARTEN = 3;

    public static readonly ushort[] NPC_HP = { 20, 40, 50 }; // Hase, Wolf, Mensch

    // Stoffwechsel nach Körpermasse M (kg, fiktiv pro Art) - siehe MitStoffwechsel:
    //   Hungrig nach   HUNGER_BASIS_S * M^0.25  (Kleiber: Umsatz ~ M^0.75, pro kg ~ M^-0.25)
    //   Verhungert nach FASTEN_BASIS_S * M^0.44 (Fastenausdauer, Lindstedt & Boyce 1985)
    public const double HUNGER_BASIS_S = 40;
    public const double FASTEN_BASIS_S = 240;

    public const float ERWACHSEN_ANTEIL = 0.1f; // Anteil der Lebensdauer bis zur Fortpflanzungsfähigkeit

    public static ushort Maske(params NpcArt[] arten)
    {
        ushort m = 0;
        foreach (var a in arten) m |= (ushort)(1 << (byte)a);
        return m;
    }

    // Indiziert direkt per (byte)NpcArt.
    public static readonly NpcVerhalten[] NPC_VERHALTEN = MitStoffwechsel(new NpcVerhalten[]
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
    internal static NpcVerhalten[] MitStoffwechsel(NpcVerhalten[] profile)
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

    // Ein Bau belegt die Kacheln Bau.X .. Bau.X + Breite - 1 in Zeile Bau.Y: Hasen-/Wolfsbau eine,
    // das Langhaus der Menschen zwei (2x1). Die Tabelle Bau speichert nur die linke Kachel.
    public static int BauBreite(byte art) => art < NPC_ARTEN ? Math.Max(1, (int)NPC_VERHALTEN[art].BauBreite) : 1;

    // Alter, ab dem ein NPC erwachsen (fortpflanzungsfähig) ist.
    public static int ErwachsenAbS(in NpcVerhalten p) => p.LebensdauerS > 0 ? (int)(p.LebensdauerS * ERWACHSEN_ANTEIL) : 60;
}
