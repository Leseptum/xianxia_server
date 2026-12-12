namespace Xianxia.Simulation;

// Takte, Reichweiten und Zeiten der NPC-Simulation sowie die Grundprädikate (hungrig, erwachsen,
// paarungsbereit). Die Werte stammen fast alle aus Gehege-Versuchen, siehe PLAN.md §2 und
// ../versuche/README.md - vor einer Änderung einen Versuch wiederholen (scripts/oeko_log.py --verhalten).
public static class Regeln
{
    // Takte in Ticks (= Sekunden Spielzeit), pro NPC über die NpcId gestaffelt (ImTakt).
    public const int  TOD_TAKT           = 5;   // Verhungern/Altersschwäche prüfen
    public const int  GRUPPEN_TAKT       = 10;  // Gruppenbildung
    public const int  FORTPFLANZUNG_TAKT = 30;  // Paarung (jede Prüfung mit erfüllten Bedingungen zeugt Nachwuchs)

    public const ushort NPC_ANGRIFF_SCHADEN    = 15;   // Spieler -> NPC (Reducer Angreifen)
    public const int    NPC_ANGRIFF_REICHWEITE = 1;    // Tschebyschew, = 8 Nachbarfelder (Client: ANGRIFF_REICHWEITE in combat.ts)
    public const int    BAU_RADIUS             = 2;    // "am Bau": so nah (Tschebyschew) müssen beide Partner am Bau stehen
    public const int    BAUSUCHE_VERSUCHE      = 16;   // Zufallskandidaten pro Bauplatzsuche (plus die eigene Kachel)
    public const long   BAUZIEL_S              = 120;  // so lange gilt ein gewählter Bauplatz, dann neu suchen
    public const long   BAUSUCHE_PAUSE_S       = 10;   // nichts gefunden: so lange normal weiterleben, dann neu suchen
    public const int    WALD_SICHT             = 2;    // Deckung: Beute im Wald sehen Jäger erst aus so vielen Feldern
    public const int    FUTTER_SUCHRADIUS      = 3;
    public const long   NACHWACHS_S            = 120;  // pro Ressourceneinheit und Kachel (Holz) ...
    public const long   NACHWACHS_STREUUNG_S   = 15;   // ... plus 0-15 s Zufall (NachwachsFaellig)
    public const double KRAEUTER_NACHWACHS_CHANCE = 0.25; // Kräuter wachsen nur bei jedem 4. fälligen Nachwachsen -> ~510 s pro Einheit
    public const long   ERDE_ERHOLUNG_S        = 1800; // so lange nach dem Kahlfressen wird Erde wieder Gras
    public const float  ALTERSTOD_CHANCE       = 0.2f; // pro Prüfung (TOD_TAKT) ab Erreichen der Lebensdauer
    public const int    UMWEG_KNOTEN_MAX       = 4000;  // A*-Knoten pro Umwegsuche (~ein 60x60-Feld um den NPC) ...
    public const int    UMWEG_BUDGET_TICK      = 40000; // ... und pro Karte und Tick; danach wartet der NPC einen Tick
    public const int    UMWEG_ZIEL_TOLERANZ    = 3;     // gespeicherter Umweg gilt weiter, solange das Ziel so wenig wandert (Beute, Gruppenmitte)
    public const long   KEIN_WEG_S             = 10;    // kein Weg gefunden: so lange nicht erneut suchen
    public const int    GRUPPEN_RADIUS         = 4;    // weiter weg vom Gruppenmittelpunkt -> zurück zur Gruppe
    public const int    KAMPF_GRUPPEN_RADIUS   = 2;    // kämpfende Gruppe: so eng rücken Kämpfer ohne Feind in Sicht zusammen
    public const int    ALARM_RADIUS           = 8;    // so weit reagieren Gruppenmitglieder auf einen Angreifer
    public const long   ALARM_S                = 15;   // so lange bleibt ein Angreifer "Feind" der Gruppe
    public const int    RUDEL_RADIUS           = 8;    // Rudeljagd: so weit laufen Mitglieder mit; auch Radius fürs Teilen der Beute
    public const long   RUDELJAGD_S            = 3;    // so lange gilt die Beute eines Mitglieds als Rudelziel
    public const int    STREIFZUG_MIN          = 12;   // hungrige NPCs ohne Futter in Sicht ziehen so weit los ...
    public const int    STREIFZUG_MAX          = 24;   // ... höchstens so weit
    public const int    STREIFZUG_SICHT        = 3;    // Pflanzenfresser bewerten Streifzugziele nach den Kräutern im 7x7 darum
    public const ushort SPIELER_HP_REGEN       = 2;    // pro OekoTick (5 s echte Zeit)

    public static bool IstHungrig(in NpcVerhalten p, in NpcZustandDaten z, long jetzt) =>
        p.Ernaehrung != Ernaehrung.Keine && jetzt - z.LetzteMahlzeitUs > p.HungrigNachS * US_PRO_S;

    public static bool IstErwachsen(in NpcVerhalten p, in NpcZustandDaten z, long jetzt)
    {
        long schwelle = p.LebensdauerS > 0 ? (long)(p.LebensdauerS * ERWACHSEN_ANTEIL) : 60;
        return jetzt - z.GeburtUs >= schwelle * US_PRO_S;
    }

    public static bool Fortpflanzungsbereit(in NpcVerhalten p, in NpcZustandDaten z, long jetzt) =>
        p.Wurfgroesse > 0
        && !IstHungrig(p, z, jetzt)
        && IstErwachsen(p, z, jetzt)
        && jetzt - z.LetzteFortpflanzungUs >= p.ReproCooldownS * US_PRO_S;

    // Anfangszustand eines neuen NPCs. verteilt: zufälliges Alter (bis zur halben Lebensdauer) und Hunger -
    // sonst altern Editor-Tiere im Gleichschritt und sterben alle in derselben Minute (Insel-Versuch).
    public static NpcZustandDaten ZustandInitial(Random rng, ulong npcId, uint mapId, byte art, long jetzt, bool verteilt,
        ulong gruppeId = 0)
    {
        var p = NPC_VERHALTEN[art];
        long alterUs   = verteilt && p.LebensdauerS > 0 ? (long)(rng.NextDouble() * p.LebensdauerS * 0.5 * US_PRO_S) : 0;
        long hungerUs  = verteilt && p.HungrigNachS > 0 ? (long)(rng.NextDouble() * p.HungrigNachS * US_PRO_S) : 0;
        return new NpcZustandDaten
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

    // KartePausieren beim Fortsetzen: alle zeitabhängigen Felder um dauer verschieben - für die Tiere ist
    // keine Zeit vergangen. 0 heißt "nie"/"erholt" und bleibt.
    public static NpcZustandDaten ZeitenVerschoben(NpcZustandDaten z, long dauer)
    {
        z.GeburtUs += dauer;
        z.LetzteMahlzeitUs += dauer;
        if (z.LetzteFortpflanzungUs != 0) z.LetzteFortpflanzungUs += dauer;
        if (z.SprintSeitUs != 0) z.SprintSeitUs += dauer;
        if (z.FeindBisUs != 0) z.FeindBisUs += dauer;
        return z;
    }

    // Nächste Fälligkeit des Nachwachsens: NACHWACHS_S plus 0..NACHWACHS_STREUUNG_S Zufall. Ohne Streuung blieben
    // gleichzeitig fällige Kacheln für immer im Gleichschritt (alter 15-Tick-Takt: jeder 15. Tick
    // hatte Tausende fällige Kacheln, die übrigen fast keine). Im Mittel ~127 s - so viel wie früher
    // mit der durchschnittlichen Verspätung durch den 15-Tick-Takt, das Nachwachstempo bleibt gleich.
    public static long NachwachsFaellig(Random rng, long jetzt) =>
        jetzt + NACHWACHS_S * US_PRO_S + (long)(rng.NextDouble() * NACHWACHS_STREUUNG_S * US_PRO_S);

    // Eine fällige Nachwachs-Zeile: Holz wächst um eine Einheit, Kräuter nur mit KRAEUTER_NACHWACHS_CHANCE
    // (bis zum Maximum des Bodens). KRAEUTER_MAX ist nur ein Vorrat - wie viele Pflanzenfresser eine Fläche
    // ernährt, bestimmt dieses Tempo. Rückgabe: ob sich etwas geändert hat; kraeuterGewachsen/kraeuterVoll für
    // Terrain-Cache und Schonung, fertig = nichts mehr nachzuwachsen (Zeile löschen statt neu planen).
    public static bool Nachwachsen(Random rng, byte boden, ref byte kraeuter, ref byte holz,
        out bool kraeuterGewachsen, out bool kraeuterVoll, out bool fertig)
    {
        byte maxK = KraeuterMax(boden);
        byte maxH = HolzMax(boden);
        bool geaendert = false;
        kraeuterGewachsen = false;
        kraeuterVoll = false;
        if (kraeuter < maxK && rng.NextDouble() < KRAEUTER_NACHWACHS_CHANCE)
        {
            kraeuter++;
            geaendert = true;
            kraeuterGewachsen = true;
            kraeuterVoll = kraeuter == maxK; // einmal voll: Schonung vorbei
        }
        if (holz < maxH) { holz++; geaendert = true; }
        fertig = !(kraeuter < maxK || holz < maxH);
        return geaendert;
    }

    // OekoTick (Spieler leben in echter Zeit): langsame Regeneration.
    public static ushort SpielerHpNachRegeneration(ushort hp, ushort hpMaximum) =>
        (ushort)Math.Min(hp + SPIELER_HP_REGEN, hpMaximum);
}
