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

    // Fähigkeits-Bits pro NPC im Tick (KartenZustand.Faehig, aus ZuegeAnwenden): ab der Mindeststufe des Zugs.
    public const ushort FAEHIG_HILFT_ALLEN      = 1;
    public const ushort FAEHIG_BESCHUETZT       = 2;
    public const ushort FAEHIG_HEILT            = 4;
    public const ushort FAEHIG_OHNE_ZUSAMMENHALT = 8;
    public const ushort FAEHIG_QI_ORTE          = 16;
    public const ushort FAEHIG_UNBERECHENBAR    = 32;
    public const ushort FAEHIG_TRENNT_SICH      = 64;
    public const ushort FAEHIG_STREIFZUG        = 128; // StreifzugFaktor != 1 (Entdecker)
    public const ushort FAEHIG_HERRSCHT         = 256; // Herrscher: führt seine Familie, fordert heraus (Herrschaft.cs)
    public const ushort FAEHIG_PASST_SICH_AN    = 512; // Jedermann: fügt sich ohne Kampf in eine Herrschaft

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
                    Lehren, Spassmacher, Perspektivwechsel, Unberechenbar, TiereVertrauen, Herrscht, PasstSichAn;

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
        weiser.Lehren = 1;

        ref var magier = ref w[(int)Charakterzug.Magier];
        magier.DurchbruchBonus = 0.15f; magier.SpiritSteinFaktor = 2;

        ref var fuersorger = ref w[(int)Charakterzug.Fuersorger];
        fuersorger.SpendeAbstandFaktor = 0.5f; fuersorger.SpendeAbAnteil = 0.25f;
        fuersorger.Beschuetzt = 1; fuersorger.Heilt = 1;

        ref var held = ref w[(int)Charakterzug.Held];
        held.HpFaktor = 1.5f; held.SchadenFaktor = 1.5f; held.HilftAllen = 1;

        ref var entdecker = ref w[(int)Charakterzug.Entdecker];
        entdecker.WahrnehmungPlus = 2; entdecker.StreifzugFaktor = 2;
        entdecker.OhneZusammenhalt = 1; entdecker.FindetQiOrte = 1;

        w[(int)Charakterzug.Rebell].TrenntSich = 1;

        ref var liebender = ref w[(int)Charakterzug.Liebender];
        liebender.ReproFaktor = 0.5f; liebender.KinderQiBegabtChance = 0.05;

        ref var jedermann = ref w[(int)Charakterzug.Jedermann];
        jedermann.HungerFaktor = 1.5f; jedermann.SpendeZiel = SpendeZiel.Aermste; jedermann.PasstSichAn = 1;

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

    public static bool Faehig(KartenZustand k, int i, ushort bit) => k.Faehig.Length > 0 && (k.Faehig[i] & bit) != 0;

    public static bool AuraHat(KartenZustand k, int i, ushort bit) => k.Aura.Length > 0 && (k.Aura[i] & bit) != 0;

    public static ushort HpMaximumFuer(byte art, in KultivierungDaten q) =>
        (ushort)Math.Round(NPC_HP[art] * (q.Charakterzug != 0 ? Wirkung(q).HpFaktor : 1f));

    // ---------------------------------------------------------------- Aufbau pro Tick (aus KultivierungLaden)

    // Profile, HP des Helden, Rebellen, Vertrauen der Tiere und Auren der erwachten Menschen dieser Karte.
    public static void ZuegeAnwenden(KartenZustand k)
    {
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

            ushort faehig = 0;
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
            if (faehig != 0)
            {
                if (k.Faehig.Length == 0) k.Faehig = new ushort[k.Npcs.Length];
                k.Faehig[i] = faehig;
            }

            // Rebell: trennt sich von seiner Familie und führt eine eigene (andere dürfen ihm beitreten).
            if ((faehig & FAEHIG_TRENNT_SICH) != 0 && k.Zustand[i].GruppeId != n.NpcId)
                GruppeWechseln(k, i, n.NpcId);

            if (Hat(w.TiereVertrauen, q))
            {
                if (k.Vertraut.Length == 0) k.Vertraut = new bool[k.Npcs.Length];
                k.Vertraut[i] = true;
            }

            ushort bits = 0;
            if (Hat(w.Lehren, q)) bits |= AURA_LEHREN;
            if (Hat(w.Spassmacher, q)) bits |= AURA_SPASS;
            if (Hat(w.Perspektivwechsel, q)) bits |= AURA_PERSPEKTIVE;
            if (bits == 0) continue;
            if (k.Aura.Length == 0) k.Aura = new ushort[k.Npcs.Length];
            // Direkte Zellschleifen statt Raster.Umgebung (yield-Iterator, im Interpreter teuer) - läuft für jeden
            // Weisen und Narren in jedem Tick.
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
        }

        // Spaßmacher: die höhere Hungerschwelle gehört ins Profil, damit Handeln, Paarungsprüfung, Beuteteilen
        // und Statistik dieselbe Schwelle sehen (vorher nur in NpcHandeln: der Mensch lief "satt" zum Langhaus,
        // die Paarungsprüfung zählte ihn als hungrig). Erst nach der Schleife - die Aura-Bits sind dann vollständig.
        if (k.Aura.Length == 0) return;
        for (int j = 0; j < k.Aura.Length; j++)
        {
            if ((k.Aura[j] & AURA_SPASS) == 0) continue;
            var p = ProfilVon(k, j); // Kopie, wird verändert
            p.HungrigNachS = (int)(p.HungrigNachS * SPASS_HUNGER_FAKTOR);
            ProfilSetzen(k, j, p);
        }
    }

    public static bool IstRebell(KartenZustand k, int i) => Faehig(k, i, FAEHIG_TRENNT_SICH);

    // ---------------------------------------------------------------- Verhalten (aus NpcHandeln)

    // Held: ohne eigenen Alarm übernimmt er den Feind eines angegriffenen Menschen in ALARM_RADIUS. Geprüft werden
    // nur die Menschen mit aktivem Alarm (k.Angegriffen, meist leer) statt aller Menschen im Umkreis.
    public static Ziel HeldenAlarm(KartenZustand k, int i, long jetzt)
    {
        var keins = Ziel.Keins;
        if (k.Angegriffen.Count == 0 || !Faehig(k, i, FAEHIG_HILFT_ALLEN)) return keins;
        var n = k.Npcs[i];
        foreach (int j in k.Angegriffen)
        {
            if (j == i || k.Tot[j]) continue;
            if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > ALARM_RADIUS) continue;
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
        if (hungrig || !Faehig(k, i, FAEHIG_UNBERECHENBAR | FAEHIG_QI_ORTE)) return false;
        var n = k.Npcs[i];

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

    // Chance auf ein Qi-begabtes Kind: Liebende als Elternteil heben sie an.
    public static double KindQiBegabtChance(KartenZustand k, int elter, int partner)
    {
        double chance = QI_BEGABT_CHANCE;
        foreach (int e in new[] { elter, partner })
            if (e >= 0 && ZugVon(k, e, out var q)) chance = Math.Max(chance, Wirkung(q).KinderQiBegabtChance);
        return chance;
    }
}
