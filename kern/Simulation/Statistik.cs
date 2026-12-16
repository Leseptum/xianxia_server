namespace Xianxia.Simulation;

// Zähler und Logzeilen pro Karte und Spielminute: Bestand und Tode (Zeile "Oeko Karte N" und die Tabelle
// OekoVerlauf), Verhalten (Zeile "Verhalten Karte N": was die NPCs jeder Art getan haben, warum Paarungen
// scheitern), Kultivierung und Herrschaft. Nur Statistik, keine Spiellogik - deshalb im SimSpeicher statt in
// einer Tabelle: ein Rollback verfälscht höchstens die Zählung, nach einem Publish beginnen die Zähler bei 0.
// Auswertung über die Zeit: scripts/oeko_log.py.
public static class Statistik
{
    public const long VERLAUF_DAUER_S = 12 * 3600; // ältere OekoVerlauf-Zeilen löscht das Modul

    public static OekoZaehler Zaehler(KartenZustand k) => Zaehler(k.Sp, k.MapId);
    public static OekoZaehler Zaehler(SimSpeicher sp, uint mapId)
    {
        if (!sp.OekoZaehler.TryGetValue(mapId, out var z)) sp.OekoZaehler[mapId] = z = new OekoZaehler();
        return z;
    }

    public static VerhaltenZaehler Verhalten(KartenZustand k)
    {
        if (!k.Sp.VerhaltenZaehler.TryGetValue(k.MapId, out var v)) k.Sp.VerhaltenZaehler[k.MapId] = v = new VerhaltenZaehler();
        return v;
    }

    public static KultivierungsZaehler KultZaehler(KartenZustand k)
    {
        if (!k.Sp.KultivierungsZaehler.TryGetValue(k.MapId, out var z)) k.Sp.KultivierungsZaehler[k.MapId] = z = new KultivierungsZaehler();
        return z;
    }

    public static HerrschaftsZaehler HerrZaehler(KartenZustand k)
    {
        if (!k.Sp.HerrschaftsZaehler.TryGetValue(k.MapId, out var z)) k.Sp.HerrschaftsZaehler[k.MapId] = z = new HerrschaftsZaehler();
        return z;
    }

    public static void Zaehlen(int[] zaehler, byte art)
    {
        if (art < NPC_ARTEN) zaehler[art]++;
    }

    public static int Summe(int[] a)
    {
        int s = 0;
        foreach (var v in a) s += v;
        return s;
    }

    public static int Prozent(long teil, long ganz) => ganz == 0 ? 0 : (int)Math.Round(100.0 * teil / ganz);

    // ---------------------------------------------------------------- Minutenzeilen

    // Minute (seit Epoche) der letzten Verlaufszeile pro Karte. Früher `Sekunde % 60 < 5`: der
    // frühere OekoTick lief nicht exakt alle 5 s, so fiel ab und zu keiner oder ein zweiter Tick in das
    // Fenster (Lücken, doppelte Zeilen). Nach einem Publish wird die erste angebrochene Minute
    // nicht geschrieben, weil ihre Zähler unvollständig sind.
    public static bool NeueVerlaufsMinute(SimSpeicher sp, uint mapId, long jetzt)
    {
        long minute = jetzt / (60 * US_PRO_S);
        if (!sp.LetzteVerlaufsminute.TryGetValue(mapId, out var letzte))
        {
            sp.LetzteVerlaufsminute[mapId] = minute;
            return false;
        }
        if (minute == letzte) return false;
        sp.LetzteVerlaufsminute[mapId] = minute;
        return true;
    }

    // Einmal pro Spielminute und Karte: Logzeilen schreiben, abgelaufenes Gedächtnis aufräumen, Zähler
    // zurücksetzen. Rückgabe = Inhalt der OekoVerlauf-Zeile, die das Modul einfügt.
    public static VerlaufDaten MinuteAbschliessen(KartenZustand k, long jetzt)
    {
        var sp = k.Sp;
        var z = Zaehler(k);
        VerhaltenLoggen(k);
        KultivierungLoggen(k);
        HerrschaftLoggen(k);
        RudelzieleAufraeumen(sp, jetzt);
        BauzieleAufraeumen(sp, jetzt);
        UmwegeAufraeumen(sp, jetzt);
        ZugGedaechtnisAufraeumen(sp, jetzt);
        sp.Log.Info($"Oeko Karte {k.MapId}: {k.Lebend} NPCs [{string.Join(",", k.ArtAnzahl)}], " +
                 $"+{Summe(z.Geboren)} geboren, -{Summe(z.Verhungert)} verhungert, -{Summe(z.Altersschwach)} Alter, " +
                 $"{Summe(z.Gerissen)} gerissen, {Summe(z.DurchSpieler)} durch Spieler seit letztem Log");

        var zeile = new VerlaufDaten
        {
            MapId         = k.MapId,
            ZeitUs        = jetzt,
            Bestand       = new List<int>(k.ArtAnzahl),
            Geboren       = new List<int>(z.Geboren),
            Verhungert    = new List<int>(z.Verhungert),
            Altersschwach = new List<int>(z.Altersschwach),
            Gerissen      = new List<int>(z.Gerissen),
            DurchSpieler  = new List<int>(z.DurchSpieler),
        };
        sp.OekoZaehler[k.MapId] = new OekoZaehler();
        return zeile;
    }

    // Karte ohne NPCs (KarteTicken lädt nichts): hatte sie seit dem Publish Verlaufszeilen, zur nächsten
    // Minutengrenze genau eine Zeile mit Bestand 0 schreiben - mit den Toden seit der letzten Zeile. Sonst endete
    // der Verlauf beim letzten Bestand > 0, und das Aussterben der letzten Art (typisch: die Wölfe nach den
    // Hasen) tauchte weder im Editor noch in scripts/oeko_log.py auf. Danach ruht der Verlauf, bis wieder
    // NPCs da sind (deren erste angebrochene Minute wird wie nach einem Publish übersprungen).
    public static VerlaufDaten? LeereKarteMinute(SimSpeicher sp, uint mapId, long jetzt)
    {
        if (!sp.LetzteVerlaufsminute.ContainsKey(mapId) || !NeueVerlaufsMinute(sp, mapId, jetzt)) return null;
        var zeile = MinuteAbschliessen(KartenZustand.Leer(mapId, sp), jetzt);
        sp.LetzteVerlaufsminute.Remove(mapId);
        return zeile;
    }

    // ---------------------------------------------------------------- Verhalten

    // Am Ende des NPC-Teils eines Ticks, einmal pro Tick und Karte.
    public static void VerhaltenZaehlen(KartenZustand k, long jetzt)
    {
        var v = Verhalten(k);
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
    public static void JagdZaehlen(KartenZustand k, int i, int vorher, short vonX, short vonY, int beuteIndex, Ausdauer ausdauerVorher)
    {
        var v = Verhalten(k);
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
        var v = Verhalten(k);
        k.Sp.VerhaltenZaehler[k.MapId] = new VerhaltenZaehler();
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
        k.Sp.Log.Info($"Verhalten Karte {k.MapId} ({v.Ticks} Ticks): {string.Join(" ; ", teile)}");
    }
}

// Inhalt einer OekoVerlauf-Zeile; Listen indiziert nach NpcArt, jeweils seit der vorigen Zeile.
public struct VerlaufDaten
{
    public uint      MapId;
    public long      ZeitUs;
    public List<int> Bestand;
    public List<int> Geboren;
    public List<int> Verhungert;
    public List<int> Altersschwach;
    public List<int> Gerissen;     // von NPCs getötet (auch Verteidigungs-Kills)
    public List<int> DurchSpieler; // von Spielern getötet
}

public sealed class OekoZaehler
{
    public readonly int[] Geboren = new int[NPC_ARTEN];
    public readonly int[] Verhungert = new int[NPC_ARTEN];
    public readonly int[] Altersschwach = new int[NPC_ARTEN];
    public readonly int[] Gerissen = new int[NPC_ARTEN];
    public readonly int[] DurchSpieler = new int[NPC_ARTEN];
}

public sealed class VerhaltenZaehler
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

// Zähler für die Logzeile "Kultivierung Karte N".
public sealed class KultivierungsZaehler
{
    public int Spenden, Versuche, Erfolge, Erwacht, Geheilt;
    // Höhere Stufen: Etappen (Held 3), Fernangriffe (Magier 5), Spirit Stones (Magier 10), geweckte Begabungen
    // (Weiser 10), ruhige Züge (Weiser 5), Auszüge in neues Land (Entdecker 5), Mitesser (Jedermann 3), Versammeln-Ticks.
    public int Patrouillen, Fernangriffe, Steine, Geweckt, Weitergegeben, NeuesLand, Mitgegessen, Versammelt;
}

// Zähler für die Logzeile "Herrschaft Karte N".
public sealed class HerrschaftsZaehler
{
    public int Herausforderungen, Siege, Kampflos, Nachfolgen, Zerfallen;
    public ulong Tribut;
}
