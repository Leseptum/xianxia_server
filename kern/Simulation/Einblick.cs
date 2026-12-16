namespace Xianxia.Simulation;

// Was NpcHandeln in diesem Tick entschieden hat (Einblick, Statistik - keine Spiellogik). Der Editor spiegelt
// die Werte von Hand (AKTION_NAMEN in editorInfo.ts); eine neue Aktion braucht auch AKTIONEN und AKTION_KURZ.
public enum Aktion : byte
{
    Unbekannt        = 0, // noch kein Tick seit Beginn der Beobachtung
    Nichts           = 1,
    Wandern          = 2,
    AlarmAngriff     = 3, // Gruppe/selbst angegriffen -> Angreifer stellen
    AlarmFlucht      = 4,
    Flucht           = 5, // vor Bedrohung (BedrohungMaske/Spieler)
    Jagd             = 6,
    Fressen          = 7,
    FutterSuche      = 8,
    Streifzug        = 9,
    Zusammenhalt     = 10,
    Rudeljagd        = 11, // läuft auf die Beute eines jagenden Rudelmitglieds mit
    ZumBau           = 12, // paarungsbereit: geht zum Bau der Gruppe bzw. wartet dort
    BauSuchen        = 13, // Gruppe ohne Bau: zieht zu einem freien Bauplatz und gräbt
    Meditieren       = 14, // sammelfähiger Mensch, satt und untätig: sammelt Qi (Kultivierung.cs)
    QiSpenden        = 15, // geht zu einem Menschen ohne Sammelfähigkeit und spendet ihm Qi
    Heilen           = 16, // Fürsorger heilt einen verletzten Menschen mit Qi (Charakterzuege.cs)
    KampfSammeln     = 17, // Gruppe kämpft, Feind außer Reichweite: rückt zur Gruppenmitte auf (KampfSammeln)
    Herausfordern    = 18, // Herrscher fordert das Oberhaupt einer fremden Familie heraus, seine Familie kämpft mit (Herrschaft.cs)
    Patrouille       = 19, // Held ab Stufe 3: zieht zwischen den Langhäusern seiner Familie/Herrschaft (Charakterzuege.cs)
    NeuesLand        = 20, // Familie eines Entdeckers ab Stufe 5 zieht in neues Land
    Versammeln       = 21, // Mensch geht zum Jedermann seiner Familie/Herrschaft (Gemeinschaft)
}

public enum Ausdauer : byte
{
    KeinSprint = 0,
    Erholt     = 1,
    Sprintet   = 2,
    Erschoepft = 3,
}

// Werte einer Einblick-Zeile (Tabelle NpcEinblick ohne den Beobachter).
public struct EinblickDaten
{
    public ulong  NpcId;
    public uint   MapId;
    public byte   Aktion;          // Aktion
    public bool   HatZiel;
    public short  ZielX;
    public short  ZielY;
    public bool   Hungrig;
    public int    SattSeitS;       // Sekunden seit der letzten Mahlzeit
    public int    AlterS;
    public bool   Erwachsen;
    public byte   Ausdauer;        // Ausdauer
    public int    AusdauerRestS;   // bis Sprint endet bzw. Erholung abgeschlossen ist
    public ulong  GruppeId;        // 0 = Einzelgänger, sonst NpcId des Gründers
    public int    GruppenGroesse;
    public ulong  FeindNpcId;
    public ulong  FeindSpielerId;
    public int    AlarmRestS;      // 0 = kein Alarm
    public short  StreifzielX;     // NpcZustand.ZielX/ZielY, (0, 0) = kein Streifzug
    public short  StreifzielY;
    public int    FortpflanzungInS;// Cooldown-Rest (0 = abgelaufen; Hunger/Alter separat)
    public long   StandUs;         // Zeitpunkt der Werte
}

public static class Einblick
{
    public const int AKTIONEN = 22; // Anzahl Werte in Aktion

    public static readonly string[] AKTION_KURZ =
    {
        "?", "nichts", "wandert", "verteidigt", "alarmflucht", "flucht", "jagd", "frisst", "futtersuche",
        "streifzug", "zusammenhalt", "rudeljagd", "zumbau", "bausuche", "meditiert", "spendet", "heilt",
        "kampfsammeln", "fordert", "patrouille", "neuesland", "versammelt",
    };

    // Ausdauerzustand wie in Laufen (festes Fenster: Sprint, dann Erholung), Rest = bis zum Wechsel.
    public static Ausdauer AusdauerJetzt(in NpcVerhalten p, in NpcZustandDaten z, long jetzt, out long restUs)
    {
        restUs = 0;
        if (p.SprintSchritte <= 1) return Ausdauer.KeinSprint;
        long ende = z.SprintSeitUs + p.SprintDauerS * US_PRO_S;
        long erholt = ende + p.ErholungS * US_PRO_S;
        if (z.SprintSeitUs == 0 || jetzt >= erholt) return Ausdauer.Erholt;
        if (jetzt < ende) { restUs = ende - jetzt; return Ausdauer.Sprintet; }
        restUs = erholt - jetzt;
        return Ausdauer.Erschoepft;
    }

    public static EinblickDaten EinblickBerechnen(in NpcDaten npc, in NpcZustandDaten z, in NpcVerhalten p,
        long jetzt, Aktion aktion, bool hatZiel, short zielX, short zielY, int gruppenGroesse)
    {
        var ausdauer = AusdauerJetzt(p, z, jetzt, out long ausdauerRestUs);

        long reproRestUs = z.LetzteFortpflanzungUs + p.ReproCooldownS * US_PRO_S - jetzt;
        long alarmRestUs = z.FeindBisUs - jetzt;

        return new EinblickDaten
        {
            NpcId            = npc.NpcId,
            MapId            = npc.MapId,
            Aktion           = (byte)aktion,
            HatZiel          = hatZiel,
            ZielX            = zielX,
            ZielY            = zielY,
            Hungrig          = IstHungrig(p, z, jetzt),
            SattSeitS        = (int)((jetzt - z.LetzteMahlzeitUs) / US_PRO_S),
            AlterS           = (int)((jetzt - z.GeburtUs) / US_PRO_S),
            Erwachsen        = IstErwachsen(p, z, jetzt),
            Ausdauer         = (byte)ausdauer,
            AusdauerRestS    = (int)((ausdauerRestUs + US_PRO_S - 1) / US_PRO_S),
            GruppeId         = z.GruppeId,
            GruppenGroesse   = gruppenGroesse,
            FeindNpcId       = alarmRestUs > 0 ? z.FeindNpcId : 0,
            FeindSpielerId   = alarmRestUs > 0 ? z.FeindSpielerId : 0,
            AlarmRestS       = alarmRestUs > 0 ? (int)((alarmRestUs + US_PRO_S - 1) / US_PRO_S) : 0,
            StreifzielX      = z.ZielX,
            StreifzielY      = z.ZielY,
            FortpflanzungInS = reproRestUs > 0 ? (int)((reproRestUs + US_PRO_S - 1) / US_PRO_S) : 0,
            StandUs          = jetzt,
        };
    }

    // Einblick eines NPCs am Ende des Ticks (ProfilVon statt Artprofil: Charakterzüge und Auren verschieben
    // Hunger- und Fortpflanzungszeiten). null = tot oder nicht auf dieser Karte.
    public static EinblickDaten? EinblickImTick(KartenZustand k, ulong npcId)
    {
        if (!k.IndexVonId.TryGetValue(npcId, out int i) || k.Tot[i]) return null;
        int gruppe = k.Zustand[i].GruppeId != 0 && k.Gruppen.TryGetValue(k.Zustand[i].GruppeId, out var g) ? g.Anzahl : 0;
        return EinblickBerechnen(k.Npcs[i], k.Zustand[i], ProfilVon(k, i), k.Jetzt, (Aktion)k.Aktionen[i],
            k.AktZielGesetzt[i], k.AktZielX[i], k.AktZielY[i], gruppe);
    }
}
