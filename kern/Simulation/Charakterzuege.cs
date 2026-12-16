namespace Xianxia.Simulation;

// Die 12 Archetypen (notiz.txt). Clients spiegeln die Namen in npc.ts (CHARAKTERZUG_NAMEN).
public enum Charakterzug : byte
{
    Keiner       = 0, // noch nicht erwacht
    Unschuldiger = 1,
    Jedermann    = 2,
    Held         = 3,
    Fuersorger   = 4,
    Entdecker    = 5,
    Rebell       = 6,
    Liebender    = 7,
    Schoepfer    = 8,
    Narr         = 9,
    Weiser       = 10,
    Magier       = 11,
    Herrscher    = 12,
}

// Wirkungen der Charakterzüge (seit 12.12.2026). Festgelegt mit dem Nutzer Typ für Typ, siehe
// CHARAKTERZUEGE.md; hier steht Phase B = alle Stufe-1-Wirkungen (Herrscher: Herrschaft.cs,
// Schöpfer: wartet auf Ressourcen).
//
// Daten statt Code: ZUG_WIRKUNG[] hält pro Charakterzug Faktoren und Fähigkeiten (jeweils mit der Stufe,
// ab der sie gilt). Daraus entstehen im Tick
//   - ein Profil pro erwachtem Menschen (ProfilVon: Artprofil mit angepasster Wahrnehmung, Hunger,
//     Fortpflanzungs-Wartezeit, Schaden) - alle tickbezogenen Stellen lesen ProfilVon statt NPC_VERHALTEN,
//   - Auren (k.Aura): Bits für Menschen im Umkreis eines Erwachten (Lehren, Spaßmacher, Perspektivwechsel),
//   - Sonderverhalten (Held hilft allen, Fürsorger beschützt und heilt, Entdecker zieht allein umher und
//     sucht Qi-Orte, Rebell trennt sich, Narr ist unberechenbar, Hasen vertrauen dem Unschuldigen).
public static class Charakterzuege
{
    public const int CHARAKTERZUEGE = 12;

    // ---------------------------------------------------------------- Konstanten

    public const int    AURA_RADIUS         = 4;     // Tschebyschew um den Erwachten
    public const ushort AURA_LEHREN         = 1;     // Weiser: Nicht-Sammler erwachen leichter
    public const ushort AURA_SPASS          = 2;     // Narr: langsamer hungrig
    public const ushort AURA_PERSPEKTIVE    = 4;     // Narr: bessere Durchbruchchance
    public const double LEHREN_BONUS        = 0.10;  // Prozentpunkte auf die Durchbruchchance
    public const double PERSPEKTIVE_BONUS   = 0.10;
    public const double SPASS_HUNGER_FAKTOR = 1.25;  // Hungerschwelle der Erheiterten
    public const int    HEIL_RADIUS         = 2;
    public const ushort HEILUNG_HP          = 2;     // pro Stufe und Heilung, kostet gleich viel Qi
    public const long   HEIL_TAKT_S         = 5;     // höchstens so oft pro Heiler
    public const double NARR_ZUFALL         = 0.3;   // Anteil der Leerlauf-Ticks mit zufälligem Schritt
    public const double ENTDECKER_ERKUNDEN  = 0.5;   // Anteil der Leerlauf-Ticks, in denen er umherzieht
    public const int    QI_ORT_PROBEN       = 3;     // Kacheln pro Tick, die der Entdecker auf Spirit Stones prüft
    public const int    QI_ORT_WEITE        = 20;    // so weit geht er zu einem gemerkten Qi-Ort

    // Höhere Stufen (Phase C, 16.12.2026, Zahlen mit dem Nutzer abgestimmt):
    public const ushort AURA_MUT            = 8;     // Held 5: Menschen in der Nähe kämpfen stärker und helfen jedem
    public const ushort AURA_WISSEN         = 16;    // Weiser 5: wer hier erwacht, bekommt eher einen ruhigen Zug
    public const ushort AURA_PAARE          = 32;    // Liebender 3: kürzere Wartezeit für Kinder
    public const ushort AURA_SCHOENHEIT     = 64;    // Liebender 5: ruhigere Meditation
    public const ushort AURA_GEMEINSCHAFT   = 128;   // Jedermann 3: Beute teilen, öfter spenden
    public const double MUT_SCHADEN_FAKTOR  = 1.25;
    public const double PAARE_REPRO_FAKTOR  = 0.75;
    public const double SCHOENHEIT_MEDITATION = 1.25;
    public const int    HELD_ALARM_RADIUS   = 12;    // Held ab Stufe 3 (behütet sein Gebiet): hilft aus größerer Entfernung
    public const double PATROUILLE_CHANCE   = 0.05;  // pro Leerlauf-Tick am Ziel: zum nächsten Langhaus aufbrechen
    public const int    PATROUILLE_NAEHE    = 3;     // so nah am Langhaus gilt eine Etappe als geschafft
    public const long   PATROUILLE_S        = 120;   // längste Dauer einer Etappe
    public const double WISSEN_CHANCE       = 0.5;   // Erwachen unter der Aura des Weisen: so oft ein ruhiger Zug
    public static readonly Charakterzug[] RUHIGE_ZUEGE = { Charakterzug.Weiser, Charakterzug.Unschuldiger, Charakterzug.Fuersorger };
    public const int    WECKEN_TAKT         = 300;   // Weiser 10: so oft (Spielsekunden) ein Versuch ...
    public const double WECKEN_CHANCE       = 0.2;   // ... mit dieser Chance: der Begabteste in Sicht wird Qi-begabt
    public const int    ZAUBER_REICHWEITE   = 3;     // Magier 5: Angriff mit Qi aus so vielen Feldern ...
    public const ulong  ZAUBER_QI           = 2;     // ... für so viel Qi pro Angriff (ohne Qi: Nahkampf)
    public const int    STEINE_TAKT         = 600;   // Magier 10: so oft ein Spirit Stone ...
    public const double STEINE_AB_ANTEIL    = 0.5;   // ... wenn sein Qi mindestens so voll ist ...
    public const double STEINE_KOSTEN_ANTEIL = 0.25; // ... für diesen Anteil seines Qi-Maximums
    public const byte   STEINE_MAX          = 5;     // mehr Spirit Stones pro Kachel erzeugt auch der Kartengenerator nicht
    public const int    KARTIERT_FAKTOR     = 2;     // Entdecker 3: so viel mehr Kandidaten bei Streifzug und Bauplatzsuche
    public const int    NEUES_LAND_ETAPPEN  = 3;     // Entdecker 5: so viele Etappen zieht die neue Familie umher ...
    public const int    NEUES_LAND_MIN      = 30;    // ... je so weit ...
    public const int    NEUES_LAND_MAX      = 50;
    public const int    NEUES_LAND_LEER_RADIUS = 10; // ... zur Stelle mit den wenigsten Langhäusern in diesem Umkreis
    public const int    NEUES_LAND_NAEHE    = 2;
    public const long   NEUES_LAND_S        = 900;   // spätestens dann wird gesiedelt
    public const double GEMEINSCHAFT_SPENDE_FAKTOR = 0.5; // Jedermann 3: Spender in der Nähe spenden doppelt so oft
    public const int    VERSAMMELN_NAEHE    = 3;     // so nah sammeln sich Menschen um den Jedermann ...
    public const int    VERSAMMELN_WEITE    = 12;    // ... aus höchstens dieser Entfernung

    // Fähigkeits-Bits pro NPC im Tick (KartenZustand.Faehig, aus ZuegeAnwenden): ab der Mindeststufe des Zugs.
    public const uint FAEHIG_HILFT_ALLEN      = 1;
    public const uint FAEHIG_BESCHUETZT       = 2;
    public const uint FAEHIG_HEILT            = 4;
    public const uint FAEHIG_OHNE_ZUSAMMENHALT = 8;
    public const uint FAEHIG_QI_ORTE          = 16;
    public const uint FAEHIG_UNBERECHENBAR    = 32;
    public const uint FAEHIG_TRENNT_SICH      = 64;
    public const uint FAEHIG_STREIFZUG        = 128; // StreifzugFaktor != 1 (Entdecker)
    public const uint FAEHIG_HERRSCHT         = 256; // Herrscher: führt seine Familie, fordert heraus (Herrschaft.cs)
    public const uint FAEHIG_PASST_SICH_AN    = 512; // Jedermann: fügt sich ohne Kampf in eine Herrschaft
    public const uint FAEHIG_PATROUILLE       = 1024;  // Held 3: patrouilliert zwischen den Langhäusern
    public const uint FAEHIG_ZAUBERKAMPF      = 2048;  // Magier 5: Fernangriff mit Qi
    public const uint FAEHIG_STEINE           = 4096;  // Magier 10: erschafft Spirit Stones
    public const uint FAEHIG_WECKT_BEGABUNG   = 8192;  // Weiser 10: macht Menschen Qi-begabt
    public const uint FAEHIG_KARTIERT         = 16384; // Entdecker 3 - gesetzt bei allen Menschen seiner Familie/Herrschaft
    public const uint FAEHIG_NEUES_LAND       = 32768; // Entdecker 5: führt eine abgespaltene Familie in neues Land

    public enum SpendeZiel : byte
    {
        NaechsterDurchbruch = 0, // wer seinem Durchbruch am nächsten ist (Standard)
        Begabteste          = 1, // Weiser
        Aermste             = 2, // Jedermann: wer am wenigsten Qi hat
    }

    // Wirkung eines Charakterzugs. Fähigkeiten: Stufe, ab der sie gilt (0 = hat er nicht).
    public struct ZugWirkung
    {
        public float      MeditationFaktor;
        public float      SpiritSteinFaktor;
        public float      DurchbruchBonus;       // Prozentpunkte (0.15 = +15)
        public float      FehlschlagVerlust;     // Anteil des Qi, den ein Fehlschlag kostet
        public float      SpendeAbstandFaktor;
        public float      SpendeAbAnteil;
        public SpendeZiel SpendeZiel;
        public float      HpFaktor;
        public float      SchadenFaktor;
        public float      StreifzugFaktor;
        public float      ReproFaktor;           // Wartezeit für Kinder
        public float      HungerFaktor;          // Hunger- und Fastenzeit (größer = genügsamer)
        public int        WahrnehmungPlus;
        public double     KinderQiBegabtChance;  // 0 = Standard (QI_BEGABT_CHANCE)
        public byte HilftAllen, Beschuetzt, Heilt, OhneZusammenhalt, FindetQiOrte, TrenntSich,
                    Lehren, Spassmacher, Perspektivwechsel, Unberechenbar, TiereVertrauen, Herrscht, PasstSichAn,
                    BehuetetGebiet, Ermutigt, WissenWeitergeben, BegabungWecken, Zauberkampf, SteineErschaffen,
                    Kartiert, NeuesLand, PaareRingsum, Schoenheit, Gemeinschaft;

        public static ZugWirkung Standard() => new ZugWirkung
        {
            MeditationFaktor = 1, SpiritSteinFaktor = 1, FehlschlagVerlust = 0.5f, SpendeAbstandFaktor = 1,
            SpendeAbAnteil = (float)SPENDE_AB_ANTEIL, HpFaktor = 1, SchadenFaktor = 1, StreifzugFaktor = 1,
            ReproFaktor = 1, HungerFaktor = 1,
        };
    }

    // Indiziert nach Charakterzug (0 = keiner: Standard). Werte aus CHARAKTERZUEGE.md.
    public static readonly ZugWirkung[] ZUG_WIRKUNG = ZugWirkungenBauen();

    private static ZugWirkung[] ZugWirkungenBauen()
    {
        var w = new ZugWirkung[CHARAKTERZUEGE + 1];
        for (int i = 0; i < w.Length; i++) w[i] = ZugWirkung.Standard();

        ref var weiser = ref w[(int)Charakterzug.Weiser];
        weiser.MeditationFaktor = 1.5f; weiser.SpendeZiel = SpendeZiel.Begabteste; weiser.FehlschlagVerlust = 0.25f;
        weiser.Lehren = 1; weiser.WissenWeitergeben = 5; weiser.BegabungWecken = 10;

        ref var magier = ref w[(int)Charakterzug.Magier];
        magier.DurchbruchBonus = 0.15f; magier.SpiritSteinFaktor = 2;
        magier.Zauberkampf = 5; magier.SteineErschaffen = 10;

        ref var fuersorger = ref w[(int)Charakterzug.Fuersorger];
        fuersorger.SpendeAbstandFaktor = 0.5f; fuersorger.SpendeAbAnteil = 0.25f;
        fuersorger.Beschuetzt = 1; fuersorger.Heilt = 1;

        ref var held = ref w[(int)Charakterzug.Held];
        held.HpFaktor = 1.5f; held.SchadenFaktor = 1.5f; held.HilftAllen = 1;
        held.BehuetetGebiet = 3; held.Ermutigt = 5;

        ref var entdecker = ref w[(int)Charakterzug.Entdecker];
        entdecker.WahrnehmungPlus = 2; entdecker.StreifzugFaktor = 2;
        entdecker.OhneZusammenhalt = 1; entdecker.FindetQiOrte = 1;
        entdecker.Kartiert = 3; entdecker.NeuesLand = 5;

        w[(int)Charakterzug.Rebell].TrenntSich = 1;

        ref var liebender = ref w[(int)Charakterzug.Liebender];
        liebender.ReproFaktor = 0.5f; liebender.KinderQiBegabtChance = 0.05;
        liebender.PaareRingsum = 3; liebender.Schoenheit = 5;

        ref var jedermann = ref w[(int)Charakterzug.Jedermann];
        jedermann.HungerFaktor = 1.5f; jedermann.SpendeZiel = SpendeZiel.Aermste; jedermann.PasstSichAn = 1;
        jedermann.Gemeinschaft = 3;

        w[(int)Charakterzug.Herrscher].Herrscht = 1; // Herrschaft.cs

        ref var narr = ref w[(int)Charakterzug.Narr];
        narr.Spassmacher = 1; narr.Perspektivwechsel = 1; narr.Unberechenbar = 1;

        ref var unschuldiger = ref w[(int)Charakterzug.Unschuldiger];
        unschuldiger.FehlschlagVerlust = 0; unschuldiger.TiereVertrauen = 3;

        // Schöpfer (Ressourcen) folgt - bis dahin ohne Wirkung.
        return w;
    }

    // Referenz statt Kopie: die Struktur ist groß, und die Zweige fragen sie für jeden Menschen mehrfach ab.
    public static ref readonly ZugWirkung Wirkung(in KultivierungDaten q) =>
        ref ZUG_WIRKUNG[q.Charakterzug <= CHARAKTERZUEGE ? q.Charakterzug : 0];

    // Hat ein Mensch diese Fähigkeit (Mindeststufe aus ZugWirkung) auf seiner Stufe?
    public static bool Hat(byte mindeststufe, in KultivierungDaten q) =>
        mindeststufe > 0 && q.Charakterzug != 0 && q.Stufe >= mindeststufe;

    // Kultivierungszeile eines erwachten Menschen im Tick (false für Tiere, Nicht-Erwachte, Fehlende).
    public static bool ZugVon(KartenZustand k, int i, out KultivierungDaten q)
    {
        q = default;
        return k.Npcs[i].Art == (byte)NpcArt.Mensch && k.Qi.TryGetValue(k.Npcs[i].NpcId, out q) && q.Charakterzug != 0;
    }

    // Verhaltensprofil eines NPCs in diesem Tick: für erwachte Menschen und Menschen unter einer Aura angepasst
    // (ZuegeAnwenden), sonst das Artprofil. Referenz - wer es ändern will, kopiert es (var p = ProfilVon(...)).
    public static ref readonly NpcVerhalten ProfilVon(KartenZustand k, int i)
    {
        if (k.HatProfil.Length > 0 && k.HatProfil[i]) return ref k.Profile[i];     // unter einer Aura angepasst
        if (k.Zug.Length > 0 && k.Zug[i] != 0) return ref MENSCH_ZUG_PROFIL[k.Zug[i]]; // erwacht: Profil seines Zugs
        return ref NPC_VERHALTEN[k.Npcs[i].Art];
    }

    // Menschenprofil je Charakterzug - hängt nur vom Zug ab, nicht von der Stufe, also einmal statt pro Mensch und
    // Tick. Steht hinter ZUG_WIRKUNG: Feldinitialisierer einer Klasse laufen in Textreihenfolge.
    public static readonly NpcVerhalten[] MENSCH_ZUG_PROFIL = MenschZugProfile();

    private static NpcVerhalten[] MenschZugProfile()
    {
        var profile = new NpcVerhalten[CHARAKTERZUEGE + 1];
        for (int zug = 0; zug <= CHARAKTERZUEGE; zug++)
        {
            ref readonly var w = ref ZUG_WIRKUNG[zug];
            var p = NPC_VERHALTEN[(int)NpcArt.Mensch];
            p.Wahrnehmungsradius = (byte)Math.Clamp(p.Wahrnehmungsradius + w.WahrnehmungPlus, 1, 255);
            p.HungrigNachS       = (int)Math.Round(p.HungrigNachS * w.HungerFaktor);
            p.VerhungertNachS    = (int)Math.Round(p.VerhungertNachS * w.HungerFaktor);
            p.ReproCooldownS     = (int)Math.Round(p.ReproCooldownS * w.ReproFaktor);
            p.Schaden            = (ushort)Math.Round(p.Schaden * w.SchadenFaktor);
            profile[zug] = p;
        }
        return profile;
    }

    public static void ProfilSetzen(KartenZustand k, int i, in NpcVerhalten p)
    {
        if (k.HatProfil.Length == 0) { k.Profile = new NpcVerhalten[k.Npcs.Length]; k.HatProfil = new bool[k.Npcs.Length]; }
        k.Profile[i] = p;
        k.HatProfil[i] = true;
    }

    public static bool Faehig(KartenZustand k, int i, uint bit) => k.Faehig.Length > 0 && (k.Faehig[i] & bit) != 0;

    public static bool AuraHat(KartenZustand k, int i, ushort bit) => k.Aura.Length > 0 && (k.Aura[i] & bit) != 0;

    public static ushort HpMaximumFuer(byte art, in KultivierungDaten q) =>
        (ushort)Math.Round(NPC_HP[art] * (q.Charakterzug != 0 ? Wirkung(q).HpFaktor : 1f));

    // ---------------------------------------------------------------- Aufbau pro Tick (aus KultivierungLaden)

    // Profile, HP des Helden, Rebellen, Vertrauen der Tiere, Auren, "kartiert" (Entdecker), Versammlungspunkte
    // (Jedermann) der erwachten Menschen dieser Karte; zuletzt die Takte von Weiser und Magier ab Stufe 10.
    public static void ZuegeAnwenden(KartenZustand k)
    {
        List<int>? takte = null;                              // Weiser/Magier 10 mit fälligem Takt
        HashSet<ulong>? kartFamilien = null, kartHerren = null; // Familien/Herrschaften eines Entdeckers ab Stufe 3
        foreach (var q in k.Qi.Values)
        {
            if (!k.IndexVonId.TryGetValue(q.NpcId, out int i)) continue;
            var n = k.Npcs[i];

            // Held: mehr HP. Auch für Nicht-Erwachte prüfen: nach einem Zugwechsel im Editor zurück auf den Grundwert.
            ushort hpMax = HpMaximumFuer(n.Art, q);
            if (n.HpMaximum != hpMax)
            {
                int hp = n.Hp + Math.Max(0, hpMax - n.HpMaximum);
                k.Npcs[i].HpMaximum = hpMax;
                k.Npcs[i].Hp = (ushort)Math.Clamp(hp, 1, hpMax);
                k.NpcGeaendert[i] = true;
            }
            if (q.Charakterzug == 0) continue;
            ref readonly var w = ref Wirkung(q);

            // Profil: festes Profil seines Zugs (MenschZugProfile), ProfilVon liest es über k.Zug.
            if (q.Charakterzug <= CHARAKTERZUEGE)
            {
                if (k.Zug.Length == 0) k.Zug = new byte[k.Npcs.Length];
                k.Zug[i] = q.Charakterzug;
            }

            uint faehig = 0;
            if (Hat(w.HilftAllen, q)) faehig |= FAEHIG_HILFT_ALLEN;
            if (Hat(w.Beschuetzt, q)) faehig |= FAEHIG_BESCHUETZT;
            if (Hat(w.Heilt, q)) faehig |= FAEHIG_HEILT;
            if (Hat(w.OhneZusammenhalt, q)) faehig |= FAEHIG_OHNE_ZUSAMMENHALT;
            if (Hat(w.FindetQiOrte, q)) faehig |= FAEHIG_QI_ORTE;
            if (Hat(w.Unberechenbar, q)) faehig |= FAEHIG_UNBERECHENBAR;
            if (Hat(w.TrenntSich, q)) faehig |= FAEHIG_TRENNT_SICH;
            if (w.StreifzugFaktor != 1f) faehig |= FAEHIG_STREIFZUG;
            if (Hat(w.Herrscht, q)) faehig |= FAEHIG_HERRSCHT;
            if (Hat(w.PasstSichAn, q)) faehig |= FAEHIG_PASST_SICH_AN;
            if (Hat(w.BehuetetGebiet, q)) faehig |= FAEHIG_PATROUILLE;
            if (Hat(w.Zauberkampf, q)) faehig |= FAEHIG_ZAUBERKAMPF;
            if (Hat(w.SteineErschaffen, q)) faehig |= FAEHIG_STEINE;
            if (Hat(w.BegabungWecken, q)) faehig |= FAEHIG_WECKT_BEGABUNG;
            if (Hat(w.NeuesLand, q)) faehig |= FAEHIG_NEUES_LAND;
            if (Hat(w.Kartiert, q))
            {
                faehig |= FAEHIG_KARTIERT; // er selbst, auch ohne Familie; seine Familie/Herrschaft nach der Schleife
                ulong gid = k.Zustand[i].GruppeId;
                if (gid != 0) (kartFamilien ??= new()).Add(gid);
                ulong herr = HerrscherVon(k, i);
                if (herr != 0) (kartHerren ??= new()).Add(herr);
            }
            if (faehig != 0)
            {
                if (k.Faehig.Length == 0) k.Faehig = new uint[k.Npcs.Length];
                k.Faehig[i] = faehig;
            }
            if (((faehig & FAEHIG_WECKT_BEGABUNG) != 0 && ImTakt(n.NpcId, k.Tick, WECKEN_TAKT))
                || ((faehig & FAEHIG_STEINE) != 0 && ImTakt(n.NpcId, k.Tick, STEINE_TAKT)))
                (takte ??= new()).Add(i);

            // Rebell: trennt sich von seiner Familie und führt eine eigene (andere dürfen ihm beitreten).
            if ((faehig & FAEHIG_TRENNT_SICH) != 0 && k.Zustand[i].GruppeId != n.NpcId)
                GruppeWechseln(k, i, n.NpcId);

            if (Hat(w.TiereVertrauen, q))
            {
                if (k.Vertraut.Length == 0) k.Vertraut = new bool[k.Npcs.Length];
                k.Vertraut[i] = true;
            }

            // Jedermann: Versammlungspunkt für seine Familie und seine Herrschaft (Versammeln).
            if (Hat(w.Gemeinschaft, q))
            {
                ulong gid = k.Zustand[i].GruppeId;
                if (gid != 0) VersammlerEintragen(k.VersammlerFamilie ??= new(), gid, i);
                ulong herr = HerrscherVon(k, i);
                if (herr != 0) VersammlerEintragen(k.VersammlerHerrschaft ??= new(), herr, i);
            }

            ushort bits = 0;
            if (Hat(w.Lehren, q)) bits |= AURA_LEHREN;
            if (Hat(w.Spassmacher, q)) bits |= AURA_SPASS;
            if (Hat(w.Perspektivwechsel, q)) bits |= AURA_PERSPEKTIVE;
            if (Hat(w.Ermutigt, q)) bits |= AURA_MUT;
            if (Hat(w.WissenWeitergeben, q)) bits |= AURA_WISSEN;
            if (Hat(w.PaareRingsum, q)) bits |= AURA_PAARE;
            if (Hat(w.Schoenheit, q)) bits |= AURA_SCHOENHEIT;
            if (Hat(w.Gemeinschaft, q)) bits |= AURA_GEMEINSCHAFT;
            if (bits == 0) continue;
            if (k.Aura.Length == 0) k.Aura = new ushort[k.Npcs.Length];
            // Direkte Zellschleifen statt Raster.Umgebung (yield-Iterator, im Interpreter teuer) - läuft für jeden
            // Erwachten mit Aura in jedem Tick.
            int cy1 = Raster.Zy(n.PosY + AURA_RADIUS), cx1 = Raster.Zx(n.PosX + AURA_RADIUS);
            for (int cy = Raster.Zy(n.PosY - AURA_RADIUS); cy <= cy1; cy++)
            for (int cx = Raster.Zx(n.PosX - AURA_RADIUS); cx <= cx1; cx++)
            {
                var zelle = k.Raster.Zelle(cx, cy);
                if (zelle == null) continue;
                for (int t = 0; t < zelle.Count; t++)
                {
                    int j = zelle[t];
                    if (j == i || k.Tot[j] || k.Npcs[j].Art != (byte)NpcArt.Mensch) continue;
                    if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > AURA_RADIUS) continue;
                    k.Aura[j] |= bits;
                }
            }
            if ((bits & AURA_GEMEINSCHAFT) != 0) k.Aura[i] |= AURA_GEMEINSCHAFT; // der Jedermann gehört selbst dazu
        }

        if (kartFamilien != null || kartHerren != null) KartiertSetzen(k, kartFamilien, kartHerren);

        // Auren, die das Verhaltensprofil ändern, gehören ins Profil, damit Handeln, Paarungsprüfung, Beuteteilen
        // und Statistik dieselben Werte sehen (Spaßmacher: vorher nur in NpcHandeln - der Mensch lief "satt" zum
        // Langhaus, die Paarungsprüfung zählte ihn als hungrig). Erst nach der Schleife - die Aura-Bits sind dann
        // vollständig.
        if (k.Aura.Length > 0)
            for (int j = 0; j < k.Aura.Length; j++)
            {
                ushort a = (ushort)(k.Aura[j] & (AURA_SPASS | AURA_MUT | AURA_PAARE));
                if (a == 0) continue;
                var p = ProfilVon(k, j); // Kopie, wird verändert
                if ((a & AURA_SPASS) != 0) p.HungrigNachS = (int)(p.HungrigNachS * SPASS_HUNGER_FAKTOR);
                if ((a & AURA_MUT) != 0) p.Schaden = (ushort)Math.Round(p.Schaden * MUT_SCHADEN_FAKTOR);
                if ((a & AURA_PAARE) != 0) p.ReproCooldownS = (int)Math.Round(p.ReproCooldownS * PAARE_REPRO_FAKTOR);
                ProfilSetzen(k, j, p);
            }

        // Weiser/Magier ab Stufe 10: nach der Schleife (sie ändern Kultivierungszeilen, k.Qi wird oben durchlaufen)
        // und vor Aufbereiten's Empfängerliste (ein frisch Qi-begabter Mensch empfängt nicht mehr).
        if (takte != null)
            foreach (int i in takte)
            {
                ulong id = k.Npcs[i].NpcId;
                if (Faehig(k, i, FAEHIG_WECKT_BEGABUNG) && ImTakt(id, k.Tick, WECKEN_TAKT)) BegabungWecken(k, i);
                if (Faehig(k, i, FAEHIG_STEINE) && ImTakt(id, k.Tick, STEINE_TAKT)) SteineErschaffen(k, i);
            }
    }

    private static void VersammlerEintragen(Dictionary<ulong, List<int>> d, ulong schluessel, int i)
    {
        if (!d.TryGetValue(schluessel, out var liste)) d[schluessel] = liste = new List<int>(1);
        liste.Add(i);
    }

    // Entdecker ab Stufe 3 (kartiert): alle Menschen seiner Familie und seiner Herrschaft finden Futter und Bauplatz
    // schneller (mehr Kandidaten in Streifzug und BauSuchen). Ein Durchlauf über die Karte, nur wenn es ihn gibt.
    private static void KartiertSetzen(KartenZustand k, HashSet<ulong>? familien, HashSet<ulong>? herren)
    {
        for (int j = 0; j < k.Npcs.Length; j++)
        {
            if (k.Tot[j] || k.Npcs[j].Art != (byte)NpcArt.Mensch) continue;
            ulong gid = k.Zustand[j].GruppeId;
            if (gid == 0) continue;
            bool ja = familien != null && familien.Contains(gid);
            if (!ja && herren != null && k.LehenVon.TryGetValue(gid, out ulong herr)) ja = herren.Contains(herr);
            if (!ja) continue;
            if (k.Faehig.Length == 0) k.Faehig = new uint[k.Npcs.Length];
            k.Faehig[j] |= FAEHIG_KARTIERT;
        }
    }

    public static bool IstRebell(KartenZustand k, int i) => Faehig(k, i, FAEHIG_TRENNT_SICH);

    // ---------------------------------------------------------------- Verhalten (aus NpcHandeln)

    // Held: ohne eigenen Alarm übernimmt er den Feind eines angegriffenen Menschen in ALARM_RADIUS (ab Stufe 3, wenn
    // er sein Gebiet behütet: HELD_ALARM_RADIUS). Menschen unter seiner Aura (Ermutigt, Stufe 5) tun dasselbe in
    // ALARM_RADIUS. Geprüft werden nur die Menschen mit aktivem Alarm (k.Angegriffen, meist leer).
    public static Ziel HeldenAlarm(KartenZustand k, int i, long jetzt)
    {
        var keins = Ziel.Keins;
        if (k.Angegriffen.Count == 0 || !(Faehig(k, i, FAEHIG_HILFT_ALLEN) || AuraHat(k, i, AURA_MUT))) return keins;
        var n = k.Npcs[i];
        int radius = Faehig(k, i, FAEHIG_PATROUILLE) ? HELD_ALARM_RADIUS : ALARM_RADIUS;
        foreach (int j in k.Angegriffen)
        {
            if (j == i || k.Tot[j]) continue;
            if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > radius) continue;
            var ziel = AlarmZiel(k, j, jetzt);
            if (ziel.Gefunden && ziel.NpcIndex != i) return ziel;
        }
        return keins;
    }

    // Fürsorger im Alarm: stellt sich zwischen den Angreifer und das schwächste Familienmitglied (zuerst Kinder,
    // dann der niedrigste HP-Anteil) und greift an, sobald der Angreifer neben ihm steht. false = normal kämpfen.
    public static bool Beschuetzen(KartenZustand k, int i, Ziel feind, long jetzt)
    {
        if (!Faehig(k, i, FAEHIG_BESCHUETZT)) return false;
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0) return false;
        var n = k.Npcs[i];
        int schuetzling = -1;
        double besterWert = double.MaxValue;
        foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, ALARM_RADIUS))
        {
            if (j == i || k.Tot[j] || k.Zustand[j].GruppeId != gid) continue;
            var m = k.Npcs[j];
            if (Cheb(m.PosX, m.PosY, n.PosX, n.PosY) > ALARM_RADIUS) continue;
            double wert = (IstErwachsen(NPC_VERHALTEN[m.Art], k.Zustand[j], jetzt) ? 1 : 0) + (double)m.Hp / Math.Max(1, (int)m.HpMaximum);
            if (wert < besterWert) { besterWert = wert; schuetzling = j; }
        }
        if (schuetzling < 0) return false;

        var s = k.Npcs[schuetzling];
        if (Cheb(n.PosX, n.PosY, feind.X, feind.Y) > NPC_ANGRIFF_REICHWEITE)
            Laufen(k, i, (s.PosX + feind.X) / 2, (s.PosY + feind.Y) / 2, weg: false, sprint: true);
        ZielAngreifenWennNah(k, i, feind, jetzt);
        return true;
    }

    // Letzte Heilung pro Heiler: SimSpeicher.LetzteHeilung (nach einem Publish darf er eben einmal früher heilen).

    // Fürsorger, satt: sucht einen verletzten Menschen in Sichtweite (Familie zuerst, dann der schwerste Fall) -
    // sich selbst eingeschlossen (gewollt, Nutzer 12.12.2026),
    // geht hin und heilt ihn aus HEIL_RADIUS mit eigenem Qi - HEILUNG_HP pro Stufe, höchstens alle HEIL_TAKT_S.
    public static bool Heilen(KartenZustand k, int i, bool hungrig, long jetzt)
    {
        if (hungrig || !Faehig(k, i, FAEHIG_HEILT) || !ZugVon(k, i, out var q) || q.Qi == 0) return false;
        var n = k.Npcs[i];
        int sicht = ProfilVon(k, i).Wahrnehmungsradius;
        ulong gid = k.Zustand[i].GruppeId;
        int ziel = -1;
        double besterWert = double.MaxValue;
        foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, sicht))
        {
            if (k.Tot[j] || k.Npcs[j].Art != (byte)NpcArt.Mensch) continue;
            var m = k.Npcs[j];
            if (m.Hp >= m.HpMaximum || Cheb(m.PosX, m.PosY, n.PosX, n.PosY) > sicht) continue;
            double wert = (gid != 0 && k.Zustand[j].GruppeId == gid ? 0 : 1) + (double)m.Hp / Math.Max(1, (int)m.HpMaximum);
            if (wert < besterWert) { besterWert = wert; ziel = j; }
        }
        if (ziel < 0) return false;

        var t = k.Npcs[ziel];
        k.Aktionen[i] = (byte)Aktion.Heilen;
        k.AktZielGesetzt[i] = true; k.AktZielX[i] = t.PosX; k.AktZielY[i] = t.PosY;
        if (Cheb(t.PosX, t.PosY, n.PosX, n.PosY) > HEIL_RADIUS)
        {
            Laufen(k, i, t.PosX, t.PosY, weg: false, sprint: false);
            return true;
        }
        if (k.Sp.LetzteHeilung.TryGetValue(n.NpcId, out long zuletzt) && jetzt - zuletzt < HEIL_TAKT_S * US_PRO_S) return true; // wartet beim Verletzten

        int menge = Math.Min(HEILUNG_HP * q.Stufe, Math.Min(t.HpMaximum - t.Hp, (int)Math.Min(q.Qi, (ulong)int.MaxValue)));
        if (menge <= 0) return false;
        k.Npcs[ziel].Hp = (ushort)(t.Hp + menge);
        k.NpcGeaendert[ziel] = true;
        q.Qi -= (ulong)menge;
        QiSchreiben(k, q);
        k.Sp.LetzteHeilung[n.NpcId] = jetzt;
        KultZaehler(k).Geheilt += menge;
        return true;
    }

    public static bool OhneZusammenhalt(KartenZustand k, int i) => Faehig(k, i, FAEHIG_OHNE_ZUSAMMENHALT);

    public static float StreifzugFaktor(KartenZustand k, int i) =>
        Faehig(k, i, FAEHIG_STREIFZUG) && ZugVon(k, i, out var q) ? Wirkung(q).StreifzugFaktor : 1f;

    // Gemerkter Qi-Ort pro Entdecker (SimSpeicher.QiOrte): Kachel mit den meisten Spirit Stones, die er gesehen hat.

    // Leerlauf eines Erwachten mit eigenem Verhalten (vor dem Meditieren): Narr zufällig, Entdecker zieht umher
    // und merkt sich Qi-Orte. true = Aktion gesetzt.
    public static bool ZugLeerlauf(KartenZustand k, int i, bool hungrig)
    {
        if (hungrig || !Faehig(k, i, FAEHIG_UNBERECHENBAR | FAEHIG_QI_ORTE | FAEHIG_PATROUILLE)) return false;
        var n = k.Npcs[i];

        if (Faehig(k, i, FAEHIG_PATROUILLE) && Patrouillieren(k, i)) return true; // Held ab Stufe 3

        if (Faehig(k, i, FAEHIG_UNBERECHENBAR) && k.Rng.NextDouble() < NARR_ZUFALL
            && ZufaelligerSchritt(k.Rng, k.Boeden, k.Belegt, n.PosX, n.PosY, out short zx, out short zy))
        {
            k.Aktionen[i] = (byte)Aktion.Wandern;
            Bewegen(k, i, zx, zy);
            return true;
        }

        if (!Faehig(k, i, FAEHIG_QI_ORTE)) return false;
        QiOrteAbtasten(k, i);
        if (k.Rng.NextDouble() < ENTDECKER_ERKUNDEN && Streifzug(k, i))
        {
            k.Aktionen[i] = (byte)Aktion.Streifzug;
            return true;
        }
        return false;
    }

    // Entdecker: ein paar Kacheln in Sichtweite auf Spirit Stones prüfen (Steine-Cache), die beste merken.
    public static void QiOrteAbtasten(KartenZustand k, int i)
    {
        var n = k.Npcs[i];
        int r = ProfilVon(k, i).Wahrnehmungsradius;
        k.Sp.QiOrte.TryGetValue(n.NpcId, out var ort);
        for (int s = 0; s < QI_ORT_PROBEN; s++)
        {
            int x = n.PosX + k.Rng.Next(-r, r + 1), y = n.PosY + k.Rng.Next(-r, r + 1);
            if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE || !Begehbar(k.Boeden, x, y)) continue;
            byte steine = k.Steine.Length > 0 ? k.Steine[x + y * WELT_BREITE] : (byte)0;
            if (steine > ort.Steine) ort = ((short)x, (short)y, steine);
        }
        if (ort.Steine > 0) k.Sp.QiOrte[n.NpcId] = ort;
    }

    // Vor dem Meditieren: ein Entdecker mit gemerktem, besserem Qi-Ort in Reichweite geht erst dorthin.
    public static bool ZumQiOrt(KartenZustand k, int i)
    {
        if (!Faehig(k, i, FAEHIG_QI_ORTE)) return false;
        var n = k.Npcs[i];
        if (!k.Sp.QiOrte.TryGetValue(n.NpcId, out var ort)) return false;
        int dist = Cheb(n.PosX, n.PosY, ort.X, ort.Y);
        if (dist == 0 || dist > QI_ORT_WEITE) return false;
        byte hier = k.Steine.Length > 0 ? k.Steine[n.PosX + n.PosY * WELT_BREITE] : (byte)0;
        if (hier >= ort.Steine) return false;
        Laufen(k, i, ort.X, ort.Y, weg: false, sprint: false, betreten: true);
        k.Aktionen[i] = (byte)Aktion.Meditieren;
        return true;
    }

    // ---------------------------------------------------------------- Höhere Stufen (Phase C, 16.12.2026)

    // Held ab Stufe 3 (behütet sein Gebiet): zieht im Leerlauf von Langhaus zu Langhaus seiner Herrschaft (ohne
    // Herrschaft: zum Langhaus seiner Familie). Eine Etappe läuft er durch, auch über den Zusammenhalt hinaus
    // (Patrouilliert); am Ziel rastet er (meditiert) und bricht mit PATROUILLE_CHANCE pro Leerlauf-Tick wieder auf.
    public static bool Patrouillieren(KartenZustand k, int i)
    {
        var n = k.Npcs[i];
        var etappen = k.Sp.Patrouillen;
        bool unterwegs = etappen.TryGetValue(n.NpcId, out var ziel);
        if (unterwegs && (ziel.BisUs <= k.Jetzt || Cheb(n.PosX, n.PosY, ziel.X, ziel.Y) <= PATROUILLE_NAEHE))
        {
            etappen.Remove(n.NpcId);
            unterwegs = false;
        }
        if (!unterwegs)
        {
            if (k.Rng.NextDouble() >= PATROUILLE_CHANCE) return false;
            if (!PatrouillenZiel(k, i, out short x, out short y) || Cheb(n.PosX, n.PosY, x, y) <= PATROUILLE_NAEHE) return false;
            ziel = (x, y, k.Jetzt + PATROUILLE_S * US_PRO_S);
            etappen[n.NpcId] = ziel;
            KultZaehler(k).Patrouillen++;
        }
        k.Aktionen[i] = (byte)Aktion.Patrouille;
        Laufen(k, i, ziel.X, ziel.Y, weg: false, sprint: false);
        return true;
    }

    // Auf einer Etappe unterwegs? Dann zieht ihn der Zusammenhalt nicht zurück (sonst pendelte er am Rand der Familie).
    public static bool Patrouilliert(KartenZustand k, int i) =>
        k.Sp.Patrouillen.Count > 0 && k.Sp.Patrouillen.TryGetValue(k.Npcs[i].NpcId, out var z) && z.BisUs > k.Jetzt;

    private static bool PatrouillenZiel(KartenZustand k, int i, out short x, out short y)
    {
        x = 0; y = 0;
        var haeuser = HerrschaftsHaeuserVon(k, HerrscherVon(k, i));
        if (haeuser != null && haeuser.Count > 0)
        {
            var h = haeuser[k.Rng.Next(haeuser.Count)];
            x = h.X; y = h.Y;
            return true;
        }
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || !k.Baue.TryGetValue(gid, out var bau)) return false;
        x = bau.X; y = bau.Y;
        return true;
    }

    // Weiser ab Stufe 10 (Begabung wecken), alle WECKEN_TAKT s mit WECKEN_CHANCE: der begabteste Mensch in seiner
    // Sichtweite, der nicht sammeln kann, wird Qi-begabt und sammelt fortan selbst.
    private static void BegabungWecken(KartenZustand k, int i)
    {
        if (k.Rng.NextDouble() >= WECKEN_CHANCE) return;
        var n = k.Npcs[i];
        int r = ProfilVon(k, i).Wahrnehmungsradius;
        int beste = -1;
        byte besteBegabung = 0;
        foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, r))
        {
            if (j == i || k.Tot[j] || k.Npcs[j].Art != (byte)NpcArt.Mensch) continue;
            if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > r) continue;
            if (!k.Qi.TryGetValue(k.Npcs[j].NpcId, out var qj) || KannSammeln(qj)) continue;
            if (beste >= 0 && qj.Begabung <= besteBegabung) continue;
            beste = j;
            besteBegabung = qj.Begabung;
        }
        if (beste < 0) return;
        var q = k.Qi[k.Npcs[beste].NpcId];
        q.QiBegabt = true;
        QiSchreiben(k, q);
        KultZaehler(k).Geweckt++;
        k.Sp.Log.Info($"Karte {k.MapId}: Weiser #{n.NpcId} weckt die Begabung von Mensch #{q.NpcId} (Begabung {q.Begabung}).");
    }

    // Magier ab Stufe 10 (Steine erschaffen), alle STEINE_TAKT s: mit mindestens STEINE_AB_ANTEIL seines Qi
    // verwandelt er STEINE_KOSTEN_ANTEIL seines Maximums in einen Spirit Stone auf seiner Kachel (bis STEINE_MAX;
    // nicht auf Wasser/Fels und nicht auf Baue). Geschrieben über WorldTile und k.SteineAendern (Terrain-Cache).
    private static void SteineErschaffen(KartenZustand k, int i)
    {
        var n = k.Npcs[i];
        var q = k.Qi[n.NpcId];
        if (q.Qi < q.QiMaximum * STEINE_AB_ANTEIL) return;
        if (n.PosX < 0 || n.PosX >= WELT_BREITE || n.PosY < 0 || n.PosY >= WELT_HOEHE) return;
        int idx = n.PosX + n.PosY * WELT_BREITE;
        byte boden = k.Boeden[idx];
        if (!BodenBegehbar(boden) || boden == (byte)Boden.Hasenbau || boden == (byte)Boden.Wolfsbau
            || boden == (byte)Boden.Langhaus) return;
        byte steine = k.Steine.Length > 0 ? k.Steine[idx] : (byte)0;
        if (steine >= STEINE_MAX) return;
        var kachel = k.Welt.KachelLesen(KachelId(k.MapId, n.PosX, n.PosY));
        if (kachel == null) return;
        var t = kachel.Value;
        t.SpiritStones = (byte)(steine + 1);
        k.Welt.KachelSchreiben(t);
        k.SteineAendern(idx, t.SpiritStones);
        q.Qi -= Math.Min(q.Qi, (ulong)Math.Round(q.QiMaximum * STEINE_KOSTEN_ANTEIL));
        QiSchreiben(k, q);
        KultZaehler(k).Steine++;
        k.Sp.Log.Info($"Karte {k.MapId}: Magier #{n.NpcId} erschafft einen Spirit Stone auf ({n.PosX},{n.PosY}), jetzt {t.SpiritStones}.");
    }

    // Angriffsreichweite: der Magier ab Stufe 5 (Zauberkampf) greift mit Qi aus ZAUBER_REICHWEITE an, solange er
    // ZAUBER_QI hat; alle anderen aus NPC_ANGRIFF_REICHWEITE.
    public static int AngriffsReichweite(KartenZustand k, int i) =>
        Faehig(k, i, FAEHIG_ZAUBERKAMPF) && k.Qi.TryGetValue(k.Npcs[i].NpcId, out var q) && q.Qi >= ZAUBER_QI
            ? ZAUBER_REICHWEITE : NPC_ANGRIFF_REICHWEITE;

    // Steht das Ziel schon in Fernkampf-Reichweite? Dann bleibt der Magier stehen, statt heranzulaufen (Laufziel nur
    // für den Einblick). Für alle anderen false: ihr Laufen bleibt unverändert, auch das Sprintfenster.
    public static bool AusDerFerne(KartenZustand k, int i, int x, int y)
    {
        if (!Faehig(k, i, FAEHIG_ZAUBERKAMPF)) return false;
        var n = k.Npcs[i];
        int r = AngriffsReichweite(k, i);
        if (r <= NPC_ANGRIFF_REICHWEITE || Cheb(n.PosX, n.PosY, x, y) > r) return false;
        k.AktZielGesetzt[i] = true; k.AktZielX[i] = (short)x; k.AktZielY[i] = (short)y;
        return true;
    }

    // Ein Angriff über NPC_ANGRIFF_REICHWEITE hinaus kostet den Magier ZAUBER_QI.
    internal static void ZauberWirken(KartenZustand k, int i)
    {
        var q = k.Qi[k.Npcs[i].NpcId];
        q.Qi -= Math.Min(q.Qi, ZAUBER_QI);
        QiSchreiben(k, q);
        KultZaehler(k).Fernangriffe++;
    }

    // Entdecker ab Stufe 5 (neues Land), aus RudelTeilen: er führt die abgespaltene Familie (sie verlässt die
    // Herrschaft). Sie zieht NEUES_LAND_ETAPPEN Etappen umher, jede NEUES_LAND_MIN..MAX Felder weit zur Stelle mit
    // dem meisten freien Gras und den wenigsten Langhäusern ringsum, und sucht erst dann einen Bauplatz (BauSuchen
    // um ihre Position). Spätestens nach NEUES_LAND_S wird gesiedelt.
    internal static void NeuesLandBeginnen(KartenZustand k, int entdecker, ulong gid)
    {
        var n = k.Npcs[entdecker];
        if (!NeuesLandEtappe(k, n.PosX, n.PosY, out short x, out short y)) return;
        k.Sp.NeuesLand[gid] = (x, y, (byte)NEUES_LAND_ETAPPEN, k.Jetzt + NEUES_LAND_S * US_PRO_S);
        k.Sp.Bauziele.Remove(gid);
        KultZaehler(k).NeuesLand++;
        k.Sp.Log.Info($"Karte {k.MapId}: Entdecker #{n.NpcId} zieht mit seiner neuen Familie in neues Land.");
    }

    // Familie auf dem Zug in neues Land (vor BauSuchen): der Entdecker läuft die Etappen ab, die anderen folgen ihm.
    public static bool NeuesLandZiehen(KartenZustand k, int i, long jetzt)
    {
        var zuege = k.Sp.NeuesLand;
        if (zuege.Count == 0) return false;
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || !zuege.TryGetValue(gid, out var zug)) return false;
        if (zug.BisUs <= jetzt || k.Baue.ContainsKey(gid) || !k.IndexVonId.TryGetValue(gid, out int f) || k.Tot[f]
            || k.Zustand[f].GruppeId != gid)
        {
            zuege.Remove(gid);
            return false;
        }
        var n = k.Npcs[i];
        if (f != i)
        {
            var fn = k.Npcs[f];
            k.Aktionen[i] = (byte)Aktion.NeuesLand;
            if (Cheb(n.PosX, n.PosY, fn.PosX, fn.PosY) > NEUES_LAND_NAEHE) Laufen(k, i, fn.PosX, fn.PosY, weg: false, sprint: false);
            else { k.AktZielGesetzt[i] = true; k.AktZielX[i] = fn.PosX; k.AktZielY[i] = fn.PosY; }
            return true;
        }
        if (Cheb(n.PosX, n.PosY, zug.X, zug.Y) <= NEUES_LAND_NAEHE)
        {
            if (zug.Etappen <= 1 || !NeuesLandEtappe(k, n.PosX, n.PosY, out short x, out short y))
            {
                zuege.Remove(gid); // angekommen: BauSuchen sucht ab hier
                k.Sp.Bauziele.Remove(gid);
                return false;
            }
            zug = (x, y, (byte)(zug.Etappen - 1), zug.BisUs);
            zuege[gid] = zug;
        }
        k.Aktionen[i] = (byte)Aktion.NeuesLand;
        Laufen(k, i, zug.X, zug.Y, weg: false, sprint: false);
        if (k.Npcs[i].PosX == n.PosX && k.Npcs[i].PosY == n.PosY
            && NeuesLandEtappe(k, n.PosX, n.PosY, out short nx, out short ny))
            zuege[gid] = (nx, ny, zug.Etappen, zug.BisUs); // festgefahren: anderer Wegpunkt, gleiche Etappe
        return true;
    }

    // Bester von 8 Wegpunkten NEUES_LAND_MIN..MAX Felder entfernt (LandWert). false = keiner begehbar.
    private static bool NeuesLandEtappe(KartenZustand k, int vonX, int vonY, out short x, out short y)
    {
        x = 0; y = 0;
        int bester = int.MinValue;
        for (int v = 0; v < 8; v++)
        {
            double winkel = k.Rng.NextDouble() * Math.PI * 2;
            int d = k.Rng.Next(NEUES_LAND_MIN, NEUES_LAND_MAX + 1);
            int cx = vonX + (int)Math.Round(Math.Cos(winkel) * d), cy = vonY + (int)Math.Round(Math.Sin(winkel) * d);
            if (!Begehbar(k.Boeden, cx, cy)) continue;
            int wert = LandWert(k, cx, cy);
            if (wert <= bester) continue;
            bester = wert;
            x = (short)cx; y = (short)cy;
        }
        return bester != int.MinValue;
    }

    // Unbesiedeltes Land: jedes Gras-Feld im Umkreis NEUES_LAND_LEER_RADIUS zählt (dort stehen Langhäuser),
    // jedes Langhaus-Feld kostet viel. Aus dem Boden-Array, kein Tabellenzugriff.
    private static int LandWert(KartenZustand k, int cx, int cy)
    {
        int wert = 0, r = NEUES_LAND_LEER_RADIUS;
        for (int yy = Math.Max(0, cy - r); yy <= Math.Min(WELT_HOEHE - 1, cy + r); yy++)
        for (int xx = Math.Max(0, cx - r); xx <= Math.Min(WELT_BREITE - 1, cx + r); xx++)
        {
            byte b = k.Boeden[xx + yy * WELT_BREITE];
            if (b == (byte)Boden.Gras) wert++;
            else if (b == (byte)Boden.Langhaus) wert -= 50;
        }
        return wert;
    }

    // Jedermann ab Stufe 3 (Gemeinschaft): Menschen seiner Familie und seiner Herrschaft, die sonst wandern würden,
    // sammeln sich um ihn (bis VERSAMMELN_NAEHE, aus höchstens VERSAMMELN_WEITE). Gehört er zu einer anderen Familie,
    // nur solange er im Zusammenhalt der eigenen liegt (sonst zögen Versammeln und Zusammenhalt abwechselnd).
    public static bool Versammeln(KartenZustand k, int i, bool hungrig)
    {
        if (hungrig || (k.VersammlerFamilie == null && k.VersammlerHerrschaft == null)) return false;
        if (k.Npcs[i].Art != (byte)NpcArt.Mensch) return false;
        ulong gid = k.Zustand[i].GruppeId;
        int beste = -1, besteDist = int.MaxValue;
        if (gid != 0 && k.VersammlerFamilie != null && k.VersammlerFamilie.TryGetValue(gid, out var familie))
            NaechsterVersammler(k, i, familie, ref beste, ref besteDist);
        ulong herr = HerrscherVon(k, i);
        if (herr != 0 && k.VersammlerHerrschaft != null && k.VersammlerHerrschaft.TryGetValue(herr, out var herrschaft))
            NaechsterVersammler(k, i, herrschaft, ref beste, ref besteDist);
        if (beste < 0 || besteDist <= VERSAMMELN_NAEHE || besteDist > VERSAMMELN_WEITE) return false;
        var j = k.Npcs[beste];
        if (gid != 0 && k.Zustand[beste].GruppeId != gid && k.Gruppen.TryGetValue(gid, out var g) && g.Anzahl > 1
            && Cheb(g.MitteX, g.MitteY, j.PosX, j.PosY) > GRUPPEN_RADIUS) return false;
        k.Aktionen[i] = (byte)Aktion.Versammeln;
        Laufen(k, i, j.PosX, j.PosY, weg: false, sprint: false);
        KultZaehler(k).Versammelt++;
        return true;
    }

    private static void NaechsterVersammler(KartenZustand k, int i, List<int> liste, ref int beste, ref int besteDist)
    {
        var n = k.Npcs[i];
        foreach (int j in liste)
        {
            if (j == i || k.Tot[j]) continue;
            int d = Cheb(n.PosX, n.PosY, k.Npcs[j].PosX, k.Npcs[j].PosY);
            if (d >= besteDist) continue;
            beste = j;
            besteDist = d;
        }
    }

    // Jedermann ab Stufe 3 (Gemeinschaft): reißt ein Mensch unter seiner Aura Beute, essen die hungrigen Menschen
    // unter der Aura in RUDEL_RADIUS mit (wie ein Rudel: jeder bekommt 1/n, BeuteTeilen).
    internal static void GemeinschaftIsstMit(KartenZustand k, int jaeger, List<int> esser, long jetzt)
    {
        var n = k.Npcs[jaeger];
        int vorher = esser.Count;
        foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, RUDEL_RADIUS))
        {
            if (j == jaeger || k.Tot[j] || !AuraHat(k, j, AURA_GEMEINSCHAFT) || esser.Contains(j)) continue;
            if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > RUDEL_RADIUS) continue;
            if (!IstHungrig(ProfilVon(k, j), k.Zustand[j], jetzt)) continue;
            esser.Add(j);
        }
        KultZaehler(k).Mitgegessen += esser.Count - vorher;
    }

    // Einmal pro Minute: abgelaufene Etappen (Held) und Züge in neues Land (die Familie kann ausgestorben sein).
    internal static void ZugGedaechtnisAufraeumen(SimSpeicher sp, long jetzt)
    {
        List<ulong>? alt = null;
        foreach (var e in sp.Patrouillen) if (e.Value.BisUs <= jetzt) (alt ??= new()).Add(e.Key);
        if (alt != null) foreach (var id in alt) sp.Patrouillen.Remove(id);
        alt = null;
        foreach (var e in sp.NeuesLand) if (e.Value.BisUs <= jetzt) (alt ??= new()).Add(e.Key);
        if (alt != null) foreach (var gid in alt) sp.NeuesLand.Remove(gid);
    }

    // Chance auf ein Qi-begabtes Kind: Liebende als Elternteil heben sie an.
    public static double KindQiBegabtChance(KartenZustand k, int elter, int partner)
    {
        double chance = QI_BEGABT_CHANCE;
        foreach (int e in new[] { elter, partner })
            if (e >= 0 && ZugVon(k, e, out var q)) chance = Math.Max(chance, Wirkung(q).KinderQiBegabtChance);
        return chance;
    }
}
