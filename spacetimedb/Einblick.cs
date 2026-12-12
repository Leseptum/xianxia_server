using SpacetimeDB;
using System;
using System.Collections.Generic;

// Beobachtung für den Editor: was ein einzelner NPC gerade tut (NpcEinblick), die statischen
// Verhaltensprofile der Arten (NpcProfil) und ein Bestandsverlauf pro Minute (OekoVerlauf).
// Gleiche partielle Klasse wie Lib.cs/Npcs.cs.
//
// NpcZustand ist privat und ändert sich fast jeden Tick - ihn öffentlich zu machen, hieße
// hunderte Zeilen-Updates pro Sekunde an jeden Client. Stattdessen schreibt der NpcTick nur
// für die NPCs, die gerade jemand im Editor ausgewählt hat, eine Einblick-Zeile.
public static partial class Module
{
    // Was NpcHandeln in diesem Tick entschieden hat (nur für den Einblick, keine Spiellogik).
    private enum Aktion : byte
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
        Herausfordern    = 18, // Herrscher fordert das Oberhaupt einer fremden Familie heraus (Herrschaft.cs)
    }

    private enum Ausdauer : byte
    {
        KeinSprint = 0,
        Erholt     = 1,
        Sprintet   = 2,
        Erschoepft = 3,
    }

    // Eine Zeile pro Beobachter (Editor-Tab) - wählt er einen anderen NPC, wird sie überschrieben.
    [SpacetimeDB.Table(Accessor = "NpcEinblick", Public = true)]
    public partial struct NpcEinblick
    {
        [PrimaryKey] public Identity Beobachter;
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

    // Spiegel von NPC_VERHALTEN, damit der Editor die Profile anzeigen kann. Wird vom Editor
    // per NpcProfileAbgleichen geschrieben (nach einem Publish ändern sich nur die Konstanten).
    [SpacetimeDB.Table(Accessor = "NpcProfil", Public = true)]
    public partial struct NpcProfil
    {
        [PrimaryKey] public byte Art;
        public bool   WandertBeiLeerlauf;
        public float  WanderChance;
        public byte   Wahrnehmungsradius;
        public ushort BeuteMaske;
        public ushort BedrohungMaske;
        public bool   FliehtVorSpielern;
        public byte   Ernaehrung;
        public byte   SprintSchritte;
        public int    SprintDauerS;
        public int    ErholungS;
        public ushort Schaden;
        public ushort HpMaximum;
        public float  Masse;
        public float  SpawnGewicht;
        public int    HungrigNachS;
        public int    VerhungertNachS;
        public int    LebensdauerS;
        public int    ErwachsenAbS;
        public int    ReproCooldownS;
        public byte   Wurfgroesse;
        public byte   GruppeMin;
        public byte   GruppeMax;
        public bool   GreiftSpielerAn;
    }

    // Etwa eine Zeile pro Minute und Karte; Zählerarrays indiziert nach NpcArt, jeweils seit
    // der vorigen Zeile. Ältere Zeilen als VERLAUF_DAUER_S werden gelöscht.
    [SpacetimeDB.Table(Accessor = "OekoVerlauf", Public = true)]
    public partial struct OekoVerlauf
    {
        [PrimaryKey] [AutoInc] public ulong Id;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public long      ZeitUs;
        public List<int> Bestand;
        public List<int> Geboren;
        public List<int> Verhungert;
        public List<int> Altersschwach;
        public List<int> Gerissen;     // von NPCs getötet (auch Verteidigungs-Kills)
        public List<int> DurchSpieler; // von Spielern getötet
    }

    private const long VERLAUF_DAUER_S = 12 * 3600;

    // ---------------------------------------------------------------- Zähler für den Verlauf

    // Nur Statistik, keine Spiellogik - deshalb im Modulspeicher statt in einer Tabelle (wie
    // vorher GERISSEN): ein Rollback oder eine zweite Modulinstanz verfälscht höchstens die
    // Zählung. Nach einem Publish beginnen die Zähler bei 0.
    private sealed class OekoZaehler
    {
        public readonly int[] Geboren = new int[NPC_ARTEN];
        public readonly int[] Verhungert = new int[NPC_ARTEN];
        public readonly int[] Altersschwach = new int[NPC_ARTEN];
        public readonly int[] Gerissen = new int[NPC_ARTEN];
        public readonly int[] DurchSpieler = new int[NPC_ARTEN];
    }

    private static readonly Dictionary<uint, OekoZaehler> OEKO_ZAEHLER = new();

    private static OekoZaehler Zaehler(uint mapId)
    {
        if (!OEKO_ZAEHLER.TryGetValue(mapId, out var z)) OEKO_ZAEHLER[mapId] = z = new OekoZaehler();
        return z;
    }

    // Minute (seit Epoche) der letzten Verlaufszeile pro Karte. Früher `Sekunde % 60 < 5`: der
    // frühere OekoTick lief nicht exakt alle 5 s, so fiel ab und zu keiner oder ein zweiter Tick in das
    // Fenster (Lücken, doppelte Zeilen). Nach einem Publish wird die erste angebrochene Minute
    // nicht geschrieben, weil ihre Zähler unvollständig sind.
    private static readonly Dictionary<uint, long> LETZTE_VERLAUFSMINUTE = new();

    private static bool NeueVerlaufsMinute(uint mapId, long jetzt)
    {
        long minute = jetzt / (60 * US_PRO_S);
        if (!LETZTE_VERLAUFSMINUTE.TryGetValue(mapId, out var letzte))
        {
            LETZTE_VERLAUFSMINUTE[mapId] = minute;
            return false;
        }
        if (minute == letzte) return false;
        LETZTE_VERLAUFSMINUTE[mapId] = minute;
        return true;
    }

    // Karte ohne NPCs (KarteTicken lädt nichts): hatte sie seit dem Publish Verlaufszeilen, zur nächsten
    // Minutengrenze genau eine Zeile mit Bestand 0 schreiben - mit den Toden seit der letzten Zeile. Sonst endete
    // der Verlauf beim letzten Bestand > 0, und das Aussterben der letzten Art (typisch: die Wölfe nach den
    // Hasen) tauchte weder im Editor noch in scripts/oeko_log.py auf. Danach ruht der Verlauf, bis wieder
    // NPCs da sind (deren erste angebrochene Minute wird wie nach einem Publish übersprungen).
    private static void LetzteVerlaufszeileLeer(ReducerContext ctx, uint mapId, long jetzt)
    {
        if (!LETZTE_VERLAUFSMINUTE.ContainsKey(mapId) || !NeueVerlaufsMinute(mapId, jetzt)) return;
        VerlaufSchreiben(ctx, new KartenZustand { MapId = mapId }, jetzt);
        LETZTE_VERLAUFSMINUTE.Remove(mapId);
    }

    private static void Zaehlen(int[] zaehler, byte art)
    {
        if (art < NPC_ARTEN) zaehler[art]++;
    }

    private static int Summe(int[] a)
    {
        int s = 0;
        foreach (var v in a) s += v;
        return s;
    }

    // Aus OekoKarte, etwa einmal pro Minute: Zeile schreiben, Zähler zurücksetzen, Altes löschen.
    private static void VerlaufSchreiben(ReducerContext ctx, KartenZustand k, long jetzt)
    {
        var z = Zaehler(k.MapId);
        VerhaltenLoggen(k);
        KultivierungLoggen(k);
        HerrschaftLoggen(k);
        RudelzieleAufraeumen(jetzt);
        BauzieleAufraeumen(jetzt);
        UmwegeAufraeumen(jetzt);
        Log.Info($"Oeko Karte {k.MapId}: {k.Lebend} NPCs [{string.Join(",", k.ArtAnzahl)}], " +
                 $"+{Summe(z.Geboren)} geboren, -{Summe(z.Verhungert)} verhungert, -{Summe(z.Altersschwach)} Alter, " +
                 $"{Summe(z.Gerissen)} gerissen, {Summe(z.DurchSpieler)} durch Spieler seit letztem Log");

        ctx.Db.OekoVerlauf.Insert(new OekoVerlauf
        {
            Id            = 0, // AutoInc
            MapId         = k.MapId,
            ZeitUs        = jetzt,
            Bestand       = new List<int>(k.ArtAnzahl),
            Geboren       = new List<int>(z.Geboren),
            Verhungert    = new List<int>(z.Verhungert),
            Altersschwach = new List<int>(z.Altersschwach),
            Gerissen      = new List<int>(z.Gerissen),
            DurchSpieler  = new List<int>(z.DurchSpieler),
        });
        OEKO_ZAEHLER[k.MapId] = new OekoZaehler();

        var alt = new List<ulong>();
        foreach (var v in ctx.Db.OekoVerlauf.MapId.Filter(k.MapId))
            if (v.ZeitUs < jetzt - VERLAUF_DAUER_S * US_PRO_S) alt.Add(v.Id);
        foreach (var id in alt) ctx.Db.OekoVerlauf.Id.Delete(id);
    }

    // ---------------------------------------------------------------- Verhaltensstatistik

    // Pro Karte und Minute: was die NPCs jeder Art getan haben und wie Jagden verliefen - die
    // Zeile "Verhalten Karte N" neben "Oeko Karte N" erklärt, WARUM sich ein Bestand ändert
    // (z. B. hungrige Jäger, die nichts tun, oder Jagden ohne Annäherung). Nur Modulspeicher,
    // wie OekoZaehler. Auswertung über die Zeit: scripts/oeko_log.py.
    private const int AKTIONEN = 19; // Anzahl Werte in Aktion

    private sealed class VerhaltenZaehler
    {
        public int Ticks;                                           // gezählte NpcTicks
        public readonly int[] NpcTicks     = new int[NPC_ARTEN];    // Summe über Ticks = ø Anzahl × Ticks
        public readonly int[] Hungrig      = new int[NPC_ARTEN];
        public readonly int[] HungrigLeer  = new int[NPC_ARTEN];    // hungrig und dabei "nichts"/"wandert"
        public readonly int[] Aktionen     = new int[NPC_ARTEN * AKTIONEN];
        public readonly int[] JagdSprint   = new int[NPC_ARTEN];    // Jagdticks mit mehr als einem Schritt
        public readonly int[] JagdErholt   = new int[NPC_ARTEN];    // Jagdtick beginnt erholt (startet ein Sprintfenster)
        public readonly int[] JagdErschoepft = new int[NPC_ARTEN];  // Jagdtick beginnt erschöpft (nur 1 Feld)
        public readonly long[] JagdVorher  = new long[NPC_ARTEN];   // Summe Abstand zur Beute vor dem Schritt
        public readonly long[] JagdNachher = new long[NPC_ARTEN];   // ... und danach (Beute zieht erst danach)
        public readonly int[] JagdDran     = new int[NPC_ARTEN];    // danach in Angriffsreichweite
        public readonly int[] Risse        = new int[NPC_ARTEN];    // erlegte Beute (macht satt), nach Jäger
        public readonly int[] PaarungGeprueft = new int[NPC_ARTEN]; // Fortpflanzungsprüfungen (FORTPFLANZUNG_TAKT)
        public readonly int[] PaarungBereit   = new int[NPC_ARTEN]; // ... davon selbst bereit (satt, erwachsen, Cooldown vorbei)
        public readonly int[] PaarungHungrig  = new int[NPC_ARTEN]; // ... nicht bereit: hungrig
        public readonly int[] PaarungJung     = new int[NPC_ARTEN]; // ... nicht bereit: noch nicht erwachsen
        public readonly int[] PaarungCooldown = new int[NPC_ARTEN]; // ... nicht bereit: Cooldown läuft
        public readonly int[] PaarungOhneBau  = new int[NPC_ARTEN]; // ... bereit, aber die Gruppe hat keinen Bau
        public readonly int[] PaarungNichtAmBau = new int[NPC_ARTEN]; // ... bereit, aber nicht in BAU_RADIUS des Baus
        public readonly int[] PaarungPartner  = new int[NPC_ARTEN]; // ... davon mit bereitem Gruppenmitglied am Bau
        public readonly int[] Teilungen       = new int[NPC_ARTEN]; // Gruppen ab TeilenAb geteilt (RudelTeilen)
        public readonly int[] BaueGegraben    = new int[NPC_ARTEN];
        public readonly int[] BaueVerfallen   = new int[NPC_ARTEN]; // Gruppe ausgestorben (oder Kachel übermalt)
        public readonly int[] Kinder          = new int[NPC_ARTEN]; // geborene Junge
        public readonly int[] Beitritte    = new int[NPC_ARTEN];    // Gruppenbildung: Wechsel in eine Gruppe (GRUPPEN_TAKT)
        public readonly int[] UmwegGefunden = new int[NPC_ARTEN];   // Gelände versperrte den Weg, A* fand einen Umweg
        public readonly int[] UmwegKeiner   = new int[NPC_ARTEN];   // ... fand keinen (unerreichbar oder zu weit)
        public readonly long[] UmwegKnoten  = new long[NPC_ARTEN];  // dafür untersuchte A*-Knoten
        public readonly int[] Blockiert     = new int[NPC_ARTEN];   // Schritt nur von anderen NPCs versperrt (wartet)
    }

    private static readonly Dictionary<uint, VerhaltenZaehler> VERHALTEN_ZAEHLER = new();

    private static VerhaltenZaehler Verhalten(uint mapId)
    {
        if (!VERHALTEN_ZAEHLER.TryGetValue(mapId, out var v)) VERHALTEN_ZAEHLER[mapId] = v = new VerhaltenZaehler();
        return v;
    }

    private static readonly string[] AKTION_KURZ =
    {
        "?", "nichts", "wandert", "verteidigt", "alarmflucht", "flucht", "jagd", "frisst", "futtersuche",
        "streifzug", "zusammenhalt", "rudeljagd", "zumbau", "bausuche", "meditiert", "spendet", "heilt",
        "kampfsammeln", "fordert",
    };

    // Am Ende von KarteTicken (NPC-Teil), einmal pro Tick und Karte.
    private static void VerhaltenZaehlen(KartenZustand k, long jetzt)
    {
        var v = Verhalten(k.MapId);
        v.Ticks++;
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i]) continue;
            byte art = k.Npcs[i].Art;
            if (art >= NPC_ARTEN) continue;
            byte akt = k.Aktionen[i] < AKTIONEN ? k.Aktionen[i] : (byte)0;
            v.NpcTicks[art]++;
            v.Aktionen[art * AKTIONEN + akt]++;
            if (IstHungrig(ProfilVon(k, i), k.Zustand[i], jetzt))
            {
                v.Hungrig[art]++;
                if (akt == (byte)Aktion.Nichts || akt == (byte)Aktion.Wandern) v.HungrigLeer[art]++;
            }
        }
    }

    // Im Jagdzweig von NpcHandeln, nach dem Laufen (vorher = Abstand vor dem Schritt).
    private static void JagdZaehlen(KartenZustand k, int i, int vorher, short vonX, short vonY, int beuteIndex, Ausdauer ausdauerVorher)
    {
        var v = Verhalten(k.MapId);
        var n = k.Npcs[i];
        if (n.Art >= NPC_ARTEN) return;
        if (ausdauerVorher == Ausdauer.Erholt) v.JagdErholt[n.Art]++;
        else if (ausdauerVorher == Ausdauer.Erschoepft) v.JagdErschoepft[n.Art]++;
        if (Cheb(n.PosX, n.PosY, vonX, vonY) > 1) v.JagdSprint[n.Art]++;
        int nachher = vorher;
        if (beuteIndex >= 0) nachher = Cheb(n.PosX, n.PosY, k.Npcs[beuteIndex].PosX, k.Npcs[beuteIndex].PosY);
        v.JagdVorher[n.Art] += vorher;
        v.JagdNachher[n.Art] += nachher;
        if (nachher <= NPC_ANGRIFF_REICHWEITE) v.JagdDran[n.Art]++;
    }

    private static void VerhaltenLoggen(KartenZustand k)
    {
        var v = Verhalten(k.MapId);
        VERHALTEN_ZAEHLER[k.MapId] = new VerhaltenZaehler();
        if (v.Ticks == 0) return;

        var teile = new List<string>();
        for (int a = 0; a < NPC_ARTEN; a++)
        {
            int n = v.NpcTicks[a];
            if (n == 0) continue;
            var sb = new System.Text.StringBuilder();
            sb.Append($"{(NpcArt)a} ø{(n + v.Ticks / 2) / v.Ticks} hungrig {Prozent(v.Hungrig[a], n)}% leer {Prozent(v.HungrigLeer[a], n)}% [");
            bool erste = true;
            for (int x = 1; x < AKTIONEN; x++)
            {
                int c = v.Aktionen[a * AKTIONEN + x];
                if (c * 100 < n) continue; // < 1 %
                sb.Append(erste ? "" : " ").Append($"{AKTION_KURZ[x]} {Prozent(c, n)}");
                erste = false;
            }
            sb.Append(']');
            int jagd = v.Aktionen[a * AKTIONEN + (int)Aktion.Jagd];
            if (jagd > 0)
                sb.Append($" jagd {jagd} sprint {Prozent(v.JagdSprint[a], jagd)}% erholt {Prozent(v.JagdErholt[a], jagd)}% erschöpft {Prozent(v.JagdErschoepft[a], jagd)}% abstand {(double)v.JagdVorher[a] / jagd:F1}>{(double)v.JagdNachher[a] / jagd:F1} dran {v.JagdDran[a]}");
            if (v.Risse[a] > 0) sb.Append($" risse {v.Risse[a]}");
            if (v.Beitritte[a] > 0) sb.Append($" beitritte {v.Beitritte[a]}");
            if (v.UmwegGefunden[a] + v.UmwegKeiner[a] + v.Blockiert[a] > 0)
                sb.Append($" umweg {v.UmwegGefunden[a]} kein {v.UmwegKeiner[a]} knoten {v.UmwegKnoten[a]} blockiert {v.Blockiert[a]}");
            if (v.PaarungGeprueft[a] > 0)
                sb.Append($" paarung {v.PaarungGeprueft[a]}>{v.PaarungBereit[a]}>{v.PaarungPartner[a]} kinder {v.Kinder[a]}" +
                          $" (hungrig {v.PaarungHungrig[a]} jung {v.PaarungJung[a]} cooldown {v.PaarungCooldown[a]}" +
                          $" ohne bau {v.PaarungOhneBau[a]} nicht am bau {v.PaarungNichtAmBau[a]})");
            int baue = 0;
            foreach (var b in k.Baue.Values) if (b.Art == a) baue++;
            sb.Append($" baue {baue} +{v.BaueGegraben[a]} -{v.BaueVerfallen[a]} teilungen {v.Teilungen[a]}");
            teile.Add(sb.ToString());
        }
        Log.Info($"Verhalten Karte {k.MapId} ({v.Ticks} Ticks): {string.Join(" ; ", teile)}");
    }

    private static int Prozent(long teil, long ganz) => ganz == 0 ? 0 : (int)Math.Round(100.0 * teil / ganz);

    // ---------------------------------------------------------------- Einblick

    // Am Ende von KarteTicken: für jeden beobachteten NPC dieser Karte die Werte des Ticks
    // schreiben. Meist gibt es keine oder eine Zeile.
    private static void EinblickeSchreiben(ReducerContext ctx, KartenZustand k, long jetzt)
    {
        List<NpcEinblick>? zeilen = null;
        foreach (var e in ctx.Db.NpcEinblick.Iter())
            if (e.MapId == k.MapId) (zeilen ??= new()).Add(e);
        if (zeilen == null) return;

        foreach (var e in zeilen)
        {
            if (!k.IndexVonId.TryGetValue(e.NpcId, out int i) || k.Tot[i]) continue;
            int gruppe = k.Zustand[i].GruppeId != 0 && k.Gruppen.TryGetValue(k.Zustand[i].GruppeId, out var g) ? g.Anzahl : 0;
            // ProfilVon statt Artprofil: Charakterzüge und Auren verschieben Hunger- und Fortpflanzungszeiten.
            var neu = EinblickBerechnen(e.Beobachter, k.Npcs[i], k.Zustand[i], ProfilVon(k, i), jetzt, (Aktion)k.Aktionen[i],
                k.AktZielGesetzt[i], k.AktZielX[i], k.AktZielY[i], gruppe);
            ctx.Db.NpcEinblick.Beobachter.Update(neu);
        }
    }

    // Ausdauerzustand wie in Laufen (festes Fenster: Sprint, dann Erholung), Rest = bis zum Wechsel.
    private static Ausdauer AusdauerJetzt(in NpcVerhalten p, in NpcZustand z, long jetzt, out long restUs)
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

    private static NpcEinblick EinblickBerechnen(Identity beobachter, in Npc npc, in NpcZustand z, in NpcVerhalten p,
        long jetzt, Aktion aktion, bool hatZiel, short zielX, short zielY, int gruppenGroesse)
    {
        var ausdauer = AusdauerJetzt(p, z, jetzt, out long ausdauerRestUs);

        long reproRestUs = z.LetzteFortpflanzungUs + p.ReproCooldownS * US_PRO_S - jetzt;
        long alarmRestUs = z.FeindBisUs - jetzt;

        return new NpcEinblick
        {
            Beobachter       = beobachter,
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

    // Editor: NPC zur Beobachtung auswählen (npcId = 0 beendet sie). Die Zeile wird sofort mit
    // dem gespeicherten Zustand gefüllt; Aktion/Ziel/Gruppengröße liefert der nächste NpcTick.
    [SpacetimeDB.Reducer]
    public static void NpcBeobachten(ReducerContext ctx, ulong npcId)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");

        var npc = npcId == 0 ? null : ctx.Db.Npc.NpcId.Find(npcId);
        var zustand = npcId == 0 ? null : ctx.Db.NpcZustand.NpcId.Find(npcId);
        if (npc == null || zustand == null)
        {
            ctx.Db.NpcEinblick.Beobachter.Delete(ctx.Sender);
            return;
        }

        // Außerhalb des Ticks gibt es kein Profil pro NPC - Artprofil, der nächste NpcTick schreibt die angepassten Werte.
        var zeile = EinblickBerechnen(ctx.Sender, npc.Value, zustand.Value, NPC_VERHALTEN[npc.Value.Art],
            KartenJetzt(ctx, npc.Value.MapId), Aktion.Unbekannt, false, 0, 0, 0);
        if (ctx.Db.NpcEinblick.Beobachter.Find(ctx.Sender) != null) ctx.Db.NpcEinblick.Beobachter.Update(zeile);
        else ctx.Db.NpcEinblick.Insert(zeile);
    }

    // Editor: NpcProfil mit den aktuell kompilierten NPC_VERHALTEN-Konstanten abgleichen.
    [SpacetimeDB.Reducer]
    public static void NpcProfileAbgleichen(ReducerContext ctx)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        ProfileSchreiben(ctx);
    }

    // Modulspeicher: nach jedem Publish leer, also gleicht der erste NpcTick die Profile ab - sonst
    // fehlte eine neue Art im Editor, bis er neu geladen wird (er zeigte dann "unsterblich").
    private static bool PROFILE_ABGEGLICHEN;

    private static void ProfileAbgleichenEinmal(ReducerContext ctx)
    {
        if (PROFILE_ABGEGLICHEN) return;
        ProfileSchreiben(ctx);
        PROFILE_ABGEGLICHEN = true;
    }

    private static void ProfileSchreiben(ReducerContext ctx)
    {
        for (byte art = 0; art < NPC_ARTEN; art++)
        {
            var p = NPC_VERHALTEN[art];
            var zeile = new NpcProfil
            {
                Art                 = art,
                WandertBeiLeerlauf  = p.WandertBeiLeerlauf,
                WanderChance        = p.WanderChance,
                Wahrnehmungsradius  = p.Wahrnehmungsradius,
                BeuteMaske          = p.BeuteMaske,
                BedrohungMaske      = p.BedrohungMaske,
                FliehtVorSpielern   = p.FliehtVorSpielern,
                Ernaehrung          = (byte)p.Ernaehrung,
                SprintSchritte      = p.SprintSchritte,
                SprintDauerS        = p.SprintDauerS,
                ErholungS           = p.ErholungS,
                Schaden             = p.Schaden,
                HpMaximum           = NPC_HP[art],
                Masse               = p.Masse,
                SpawnGewicht        = p.SpawnGewicht,
                HungrigNachS        = p.HungrigNachS,
                VerhungertNachS     = p.VerhungertNachS,
                LebensdauerS        = p.LebensdauerS,
                ErwachsenAbS        = p.LebensdauerS > 0 ? (int)(p.LebensdauerS * ERWACHSEN_ANTEIL) : 60,
                ReproCooldownS      = p.ReproCooldownS,
                Wurfgroesse         = p.Wurfgroesse,
                GruppeMin           = p.GruppeMin,
                GruppeMax           = p.GruppeMax,
                GreiftSpielerAn     = p.GreiftSpielerAn,
            };
            if (ctx.Db.NpcProfil.Art.Find(art) != null) ctx.Db.NpcProfil.Art.Update(zeile);
            else ctx.Db.NpcProfil.Insert(zeile);
        }
    }
}

