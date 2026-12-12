using SpacetimeDB;
using System;
using System.Collections.Generic;

// Wirkungen der Charakterzüge (seit 12.12.2026). Gleiche partielle Klasse wie Lib.cs/Npcs.cs.
// Festgelegt mit dem Nutzer Typ für Typ, siehe CHARAKTERZUEGE.md; hier steht Phase B = alle Stufe-1-
// Wirkungen (außer Herrscher: Herrschaft folgt, Schöpfer: wartet auf Ressourcen).
//
// Daten statt Code: ZUG_WIRKUNG[] hält pro Charakterzug Faktoren und Fähigkeiten (jeweils mit der Stufe,
// ab der sie gilt). Daraus entstehen im Tick
//   - ein Profil pro erwachtem Menschen (ProfilVon: Artprofil mit angepasster Wahrnehmung, Hunger,
//     Fortpflanzungs-Wartezeit, Schaden) - alle tickbezogenen Stellen lesen ProfilVon statt NPC_VERHALTEN,
//   - Auren (k.Aura): Bits für Menschen im Umkreis eines Erwachten (Lehren, Spaßmacher, Perspektivwechsel),
//   - Sonderverhalten (Held hilft allen, Fürsorger beschützt und heilt, Entdecker zieht allein umher und
//     sucht Qi-Orte, Rebell trennt sich, Narr ist unberechenbar, Hasen vertrauen dem Unschuldigen).
public static partial class Module
{
    // ---------------------------------------------------------------- Konstanten

    private const int    AURA_RADIUS         = 4;     // Tschebyschew um den Erwachten
    private const ushort AURA_LEHREN         = 1;     // Weiser: Nicht-Sammler erwachen leichter
    private const ushort AURA_SPASS          = 2;     // Narr: langsamer hungrig
    private const ushort AURA_PERSPEKTIVE    = 4;     // Narr: bessere Durchbruchchance
    private const double LEHREN_BONUS        = 0.10;  // Prozentpunkte auf die Durchbruchchance
    private const double PERSPEKTIVE_BONUS   = 0.10;
    private const double SPASS_HUNGER_FAKTOR = 1.25;  // Hungerschwelle der Erheiterten
    private const int    HEIL_RADIUS         = 2;
    private const ushort HEILUNG_HP          = 2;     // pro Stufe und Heilung, kostet gleich viel Qi
    private const long   HEIL_TAKT_S         = 5;     // höchstens so oft pro Heiler
    private const double NARR_ZUFALL         = 0.3;   // Anteil der Leerlauf-Ticks mit zufälligem Schritt
    private const double ENTDECKER_ERKUNDEN  = 0.5;   // Anteil der Leerlauf-Ticks, in denen er umherzieht
    private const int    QI_ORT_PROBEN       = 3;     // Kacheln pro Tick, die der Entdecker auf Spirit Stones prüft
    private const int    QI_ORT_WEITE        = 20;    // so weit geht er zu einem gemerkten Qi-Ort

    // Fähigkeits-Bits pro NPC im Tick (KartenZustand.Faehig, aus ZuegeAnwenden): ab der Mindeststufe des Zugs.
    private const ushort FAEHIG_HILFT_ALLEN      = 1;
    private const ushort FAEHIG_BESCHUETZT       = 2;
    private const ushort FAEHIG_HEILT            = 4;
    private const ushort FAEHIG_OHNE_ZUSAMMENHALT = 8;
    private const ushort FAEHIG_QI_ORTE          = 16;
    private const ushort FAEHIG_UNBERECHENBAR    = 32;
    private const ushort FAEHIG_TRENNT_SICH      = 64;
    private const ushort FAEHIG_STREIFZUG        = 128; // StreifzugFaktor != 1 (Entdecker)
    private const ushort FAEHIG_HERRSCHT         = 256; // Herrscher: führt seine Familie, fordert heraus (Herrschaft.cs)
    private const ushort FAEHIG_PASST_SICH_AN    = 512; // Jedermann: fügt sich ohne Kampf in eine Herrschaft

    private enum SpendeZiel : byte
    {
        NaechsterDurchbruch = 0, // wer seinem Durchbruch am nächsten ist (Standard)
        Begabteste          = 1, // Weiser
        Aermste             = 2, // Jedermann: wer am wenigsten Qi hat
    }

    // Wirkung eines Charakterzugs. Fähigkeiten: Stufe, ab der sie gilt (0 = hat er nicht).
    private struct ZugWirkung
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
    private static readonly ZugWirkung[] ZUG_WIRKUNG = ZugWirkungenBauen();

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
    private static ref readonly ZugWirkung Wirkung(in Kultivierung q) =>
        ref ZUG_WIRKUNG[q.Charakterzug <= CHARAKTERZUEGE ? q.Charakterzug : 0];

    // Hat ein Mensch diese Fähigkeit (Mindeststufe aus ZugWirkung) auf seiner Stufe?
    private static bool Hat(byte mindeststufe, in Kultivierung q) =>
        mindeststufe > 0 && q.Charakterzug != 0 && q.Stufe >= mindeststufe;

    // Kultivierungszeile eines erwachten Menschen im Tick (false für Tiere, Nicht-Erwachte, Fehlende).
    private static bool ZugVon(KartenZustand k, int i, out Kultivierung q)
    {
        q = default;
        return k.Npcs[i].Art == (byte)NpcArt.Mensch && k.Qi.TryGetValue(k.Npcs[i].NpcId, out q) && q.Charakterzug != 0;
    }

    // Verhaltensprofil eines NPCs in diesem Tick: für erwachte Menschen und Menschen unter einer Aura angepasst
    // (ZuegeAnwenden), sonst das Artprofil. Referenz - wer es ändern will, kopiert es (var p = ProfilVon(...)).
    private static ref readonly NpcVerhalten ProfilVon(KartenZustand k, int i)
    {
        if (k.HatProfil.Length > 0 && k.HatProfil[i]) return ref k.Profile[i];     // unter einer Aura angepasst
        if (k.Zug.Length > 0 && k.Zug[i] != 0) return ref MENSCH_ZUG_PROFIL![k.Zug[i]]; // erwacht: Profil seines Zugs
        return ref NPC_VERHALTEN[k.Npcs[i].Art];
    }

    // Menschenprofil je Charakterzug - hängt nur vom Zug ab, nicht von der Stufe, also einmal statt pro Mensch und
    // Tick. Erst beim ersten Gebrauch gebaut: statische Felder verschiedener Dateien einer partiellen Klasse haben
    // keine feste Initialisierungsreihenfolge (NPC_VERHALTEN, ZUG_WIRKUNG).
    private static NpcVerhalten[]? MENSCH_ZUG_PROFIL;

    private static NpcVerhalten[] MenschZugProfile()
    {
        if (MENSCH_ZUG_PROFIL != null) return MENSCH_ZUG_PROFIL;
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
        return MENSCH_ZUG_PROFIL = profile;
    }

    private static void ProfilSetzen(KartenZustand k, int i, in NpcVerhalten p)
    {
        if (k.HatProfil.Length == 0) { k.Profile = new NpcVerhalten[k.Npcs.Length]; k.HatProfil = new bool[k.Npcs.Length]; }
        k.Profile[i] = p;
        k.HatProfil[i] = true;
    }

    private static bool Faehig(KartenZustand k, int i, ushort bit) => k.Faehig.Length > 0 && (k.Faehig[i] & bit) != 0;

    private static bool AuraHat(KartenZustand k, int i, ushort bit) => k.Aura.Length > 0 && (k.Aura[i] & bit) != 0;

    private static ushort HpMaximumFuer(byte art, in Kultivierung q) =>
        (ushort)Math.Round(NPC_HP[art] * (q.Charakterzug != 0 ? Wirkung(q).HpFaktor : 1f));

    // ---------------------------------------------------------------- Aufbau pro Tick (aus KultivierungLaden)

    // Profile, HP des Helden, Rebellen, Vertrauen der Tiere und Auren der erwachten Menschen dieser Karte.
    private static void ZuegeAnwenden(KartenZustand k)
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
                MenschZugProfile();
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
            int cy1 = NpcRaster.Zy(n.PosY + AURA_RADIUS), cx1 = NpcRaster.Zx(n.PosX + AURA_RADIUS);
            for (int cy = NpcRaster.Zy(n.PosY - AURA_RADIUS); cy <= cy1; cy++)
            for (int cx = NpcRaster.Zx(n.PosX - AURA_RADIUS); cx <= cx1; cx++)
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

    private static bool IstRebell(KartenZustand k, int i) => Faehig(k, i, FAEHIG_TRENNT_SICH);

    // ---------------------------------------------------------------- Verhalten (aus NpcHandeln)

    // Held: ohne eigenen Alarm übernimmt er den Feind eines angegriffenen Menschen in ALARM_RADIUS. Geprüft werden
    // nur die Menschen mit aktivem Alarm (k.Angegriffen, meist leer) statt aller Menschen im Umkreis.
    private static Ziel HeldenAlarm(KartenZustand k, int i, long jetzt)
    {
        var keins = new Ziel { NpcIndex = -1, SpielerIndex = -1 };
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
    private static bool Beschuetzen(ReducerContext ctx, KartenZustand k, int i, Ziel feind, long jetzt)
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
            Laufen(ctx, k, i, (s.PosX + feind.X) / 2, (s.PosY + feind.Y) / 2, weg: false, sprint: true, jetzt);
        ZielAngreifenWennNah(ctx, k, i, feind, jetzt);
        return true;
    }

    // Letzte Heilung pro Heiler (Modulspeicher; nach einem Publish darf er eben einmal früher heilen).
    private static readonly Dictionary<ulong, long> LETZTE_HEILUNG = new();

    // Fürsorger, satt: sucht einen verletzten Menschen in Sichtweite (Familie zuerst, dann der schwerste Fall) -
    // sich selbst eingeschlossen (gewollt, Nutzer 12.12.2026),
    // geht hin und heilt ihn aus HEIL_RADIUS mit eigenem Qi - HEILUNG_HP pro Stufe, höchstens alle HEIL_TAKT_S.
    private static bool Heilen(ReducerContext ctx, KartenZustand k, int i, bool hungrig, long jetzt)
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
            Laufen(ctx, k, i, t.PosX, t.PosY, weg: false, sprint: false, jetzt);
            return true;
        }
        if (LETZTE_HEILUNG.TryGetValue(n.NpcId, out long zuletzt) && jetzt - zuletzt < HEIL_TAKT_S * US_PRO_S) return true; // wartet beim Verletzten

        int menge = Math.Min(HEILUNG_HP * q.Stufe, Math.Min(t.HpMaximum - t.Hp, (int)Math.Min(q.Qi, (ulong)int.MaxValue)));
        if (menge <= 0) return false;
        k.Npcs[ziel].Hp = (ushort)(t.Hp + menge);
        k.NpcGeaendert[ziel] = true;
        q.Qi -= (ulong)menge;
        QiSchreiben(k, q);
        LETZTE_HEILUNG[n.NpcId] = jetzt;
        KultZaehler(k.MapId).Geheilt += menge;
        return true;
    }

    private static bool OhneZusammenhalt(KartenZustand k, int i) => Faehig(k, i, FAEHIG_OHNE_ZUSAMMENHALT);

    private static float StreifzugFaktor(KartenZustand k, int i) =>
        Faehig(k, i, FAEHIG_STREIFZUG) && ZugVon(k, i, out var q) ? Wirkung(q).StreifzugFaktor : 1f;

    // Gemerkter Qi-Ort pro Entdecker (Modulspeicher): Kachel mit den meisten Spirit Stones, die er gesehen hat.
    private static readonly Dictionary<ulong, (short X, short Y, byte Steine)> QI_ORTE = new();

    // Leerlauf eines Erwachten mit eigenem Verhalten (vor dem Meditieren): Narr zufällig, Entdecker zieht umher
    // und merkt sich Qi-Orte. true = Aktion gesetzt.
    private static bool ZugLeerlauf(ReducerContext ctx, KartenZustand k, int i, bool hungrig, long jetzt)
    {
        if (hungrig || !Faehig(k, i, FAEHIG_UNBERECHENBAR | FAEHIG_QI_ORTE)) return false;
        var n = k.Npcs[i];

        if (Faehig(k, i, FAEHIG_UNBERECHENBAR) && ctx.Rng.NextDouble() < NARR_ZUFALL
            && ZufaelligerSchritt(ctx, k.Boeden, k.Belegt, n.PosX, n.PosY, out short zx, out short zy))
        {
            k.Aktionen[i] = (byte)Aktion.Wandern;
            Bewegen(k, i, zx, zy);
            return true;
        }

        if (!Faehig(k, i, FAEHIG_QI_ORTE)) return false;
        QiOrteAbtasten(ctx, k, i);
        if (ctx.Rng.NextDouble() < ENTDECKER_ERKUNDEN && Streifzug(ctx, k, i, jetzt))
        {
            k.Aktionen[i] = (byte)Aktion.Streifzug;
            return true;
        }
        return false;
    }

    // Entdecker: ein paar Kacheln in Sichtweite auf Spirit Stones prüfen (Steine-Cache), die beste merken.
    private static void QiOrteAbtasten(ReducerContext ctx, KartenZustand k, int i)
    {
        var n = k.Npcs[i];
        int r = ProfilVon(k, i).Wahrnehmungsradius;
        QI_ORTE.TryGetValue(n.NpcId, out var ort);
        for (int s = 0; s < QI_ORT_PROBEN; s++)
        {
            int x = n.PosX + ctx.Rng.Next(-r, r + 1), y = n.PosY + ctx.Rng.Next(-r, r + 1);
            if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE || !Begehbar(k.Boeden, x, y)) continue;
            byte steine = k.Steine.Length > 0 ? k.Steine[x + y * WELT_BREITE] : (byte)0;
            if (steine > ort.Steine) ort = ((short)x, (short)y, steine);
        }
        if (ort.Steine > 0) QI_ORTE[n.NpcId] = ort;
    }

    // Vor dem Meditieren: ein Entdecker mit gemerktem, besserem Qi-Ort in Reichweite geht erst dorthin.
    private static bool ZumQiOrt(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        if (!Faehig(k, i, FAEHIG_QI_ORTE)) return false;
        var n = k.Npcs[i];
        if (!QI_ORTE.TryGetValue(n.NpcId, out var ort)) return false;
        int dist = Cheb(n.PosX, n.PosY, ort.X, ort.Y);
        if (dist == 0 || dist > QI_ORT_WEITE) return false;
        byte hier = k.Steine.Length > 0 ? k.Steine[n.PosX + n.PosY * WELT_BREITE] : (byte)0;
        if (hier >= ort.Steine) return false;
        Laufen(ctx, k, i, ort.X, ort.Y, weg: false, sprint: false, jetzt, betreten: true);
        k.Aktionen[i] = (byte)Aktion.Meditieren;
        return true;
    }

    // Chance auf ein Qi-begabtes Kind: Liebende als Elternteil heben sie an.
    private static double KindQiBegabtChance(KartenZustand k, int elter, int partner)
    {
        double chance = QI_BEGABT_CHANCE;
        foreach (int e in new[] { elter, partner })
            if (e >= 0 && ZugVon(k, e, out var q)) chance = Math.Max(chance, Wirkung(q).KinderQiBegabtChance);
        return chance;
    }

    private static void ZugVergessen(ulong npcId)
    {
        LETZTE_HEILUNG.Remove(npcId);
        QI_ORTE.Remove(npcId);
        HerrschaftVergessen(npcId);
    }

    // ---------------------------------------------------------------- Editor

    // Editor: Charakterzug und Stufe eines Menschen setzen (zum Testen und Beobachten - Erwachen ist selten).
    // Qi-Maximum folgt der Stufe, Qi wird 0; HP, Rebellen-Trennung und Auren zieht der nächste Tick nach.
    [SpacetimeDB.Reducer]
    public static void MenschZugSetzen(ReducerContext ctx, ulong npcId, byte charakterzug, byte stufe)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        if (charakterzug > CHARAKTERZUEGE) throw new Exception($"Unbekannter Charakterzug {charakterzug}.");
        if (stufe > 30) throw new Exception("Stufe höchstens 30.");
        if (charakterzug == 0 && stufe > 0) throw new Exception("Ab Stufe 1 braucht ein Mensch einen Charakterzug.");
        if (charakterzug != 0 && stufe == 0) throw new Exception("Einen Charakterzug gibt es erst ab Stufe 1.");
        var zeile = ctx.Db.Kultivierung.NpcId.Find(npcId);
        if (zeile == null)
        {
            var npc = ctx.Db.Npc.NpcId.Find(npcId);
            if (npc == null || npc.Value.Art != (byte)NpcArt.Mensch) throw new Exception($"NPC #{npcId} ist kein Mensch.");
            zeile = KultivierungInitial(ctx, npcId, npc.Value.MapId);
            ctx.Db.Kultivierung.Insert(zeile.Value);
        }
        var q = zeile.Value;
        q.Charakterzug = charakterzug;
        q.Stufe = stufe;
        q.QiMaximum = QiMaximumFuerStufe(stufe);
        q.Qi = 0;
        ctx.Db.Kultivierung.NpcId.Update(q);
        QI_PUFFER.Remove(npcId); // angespartes Meditations-Qi gehört zum alten Stand
        Log.Info($"Karte {q.MapId}: Editor setzt Mensch #{npcId} auf Stufe {stufe}, {(Charakterzug)charakterzug}.");
    }
}
