namespace Xianxia.Simulation;

// Kultivierung der NPC-Menschen (seit 11.12.2026).
//
// Jeder Mensch hat eine Kultivierungszeile: Qi, Stufe, eine zufällige Sammelbegabung und ab
// Stufe 1 einen Charakterzug. Sammeln kann nur, wer Qi-begabt geboren ist (QI_BEGABT_CHANCE, 1:100)
// oder Stufe 1 erreicht hat. Sammelnde Menschen meditieren, wenn sie satt und untätig sind, und
// spenden gezielt Qi an Menschen, die selbst nicht sammeln können - mit genug gespendetem Qi schafft
// auch ein gewöhnlicher Mensch den Durchbruch. Stufe 1 = Erwachen: das Bewusstsein öffnet sich für den
// Weg zur Göttlichkeit, der Mensch bekommt einen der 12 Archetypen als Charakterzug (Wirkungen: Charakterzuege.cs).
//
// Die Sammelrate (QiFaktor: Begabung und Stufe) gilt auch für Spieler (SpielerRegeln), ebenso
// die Durchbruch-Chancen.
public static class Kultivierung
{
    // ---------------------------------------------------------------- Konstanten

    public const double QI_BEGABT_CHANCE   = 0.01; // Anteil der Menschen, die sammelfähig geboren werden
    public const double QI_FAKTOR_BASIS    = 50;   // Begabung 50 auf Stufe 0 = Faktor 1
    public const double QI_NPC_PRO_S       = 0.1;  // Qi pro Meditations-Tick (1 s Spielzeit) bei Faktor 1
    public const double QI_SPIRIT_STEIN    = 0.25; // +25 % Sammelrate je Spirit Stone auf der Kachel
    public const ulong  QI_MAXIMUM_START   = 100;  // wie bei Spielern
    // QiMaximum pro Stufe (QiMaximumFuerStufe): ×1,5 je Stufe. Die Sammelrate wächst linear mit der Stufe
    // (QiFaktor: 1 + Stufe) - der Bedarf muss schneller wachsen, sonst wird jede Stufe leichter als die vorige.
    // Am 12.12.2026 kurz ×1,1 (aus einer Rechnung ohne Begabungsspitzen, Weise, Spirit Stones): die besten Menschen
    // stiegen dann alle ~4 Spielminuten eine Stufe, bis Stufe 30 in einer Stunde. Gemessen und hochgerechnet mit ×1,5:
    // Spitzenbegabte Stufe 10 nach ~3, Stufe 20 nach ~75 Spielstunden; Durchschnitt (Begabung 50) Stufe 5 nach ~6 h.
    public const double QI_MAXIMUM_FAKTOR  = 1.5;
    public const double SPENDE_AB_ANTEIL   = 0.5;  // gespendet wird erst ab diesem Anteil des eigenen Maximums ...
    public const ulong  QI_SPENDE_MENGE    = 20;   // ... so viel auf einmal ...
    public const long   SPENDE_ABSTAND_S   = 600;  // ... höchstens alle 600 s Spielzeit pro Spender
    public const long   SPENDEZIEL_S       = 60;   // so lange gilt ein gewählter Empfänger
    // Kultivierung verlängert das Leben: Lebensdauer × (1 + LEBEN_PRO_STUFE · Stufe), also +100 % pro Stufe
    // (Stufe 1: 2×, Stufe 4: 5×, Stufe 9: 10×). Clients spiegeln den Wert (LEBEN_PRO_STUFE in npc.ts).
    public const double LEBEN_PRO_STUFE    = 1.0;
    // Meditation wird pro Tick exakt in SimSpeicher.QiPuffer angespart und nur alle MEDITATION_BLOCK Ticks (gestaffelt
    // pro NPC) bzw. sofort bei vollem Qi gutgeschrieben - gleiche Qi-Menge, aber ~10x weniger Kultivierung-Updates
    // (vorher ~900 pro Tick bei 3.650 Menschen, jedes geht an alle Abonnenten und in den Commitlog).
    public const int    MEDITATION_BLOCK   = 10;

    public static readonly float[] DURCHBRUCH_CHANCEN = { 0.85f, 0.60f, 0.35f, 0.15f }; // nach Stufe
    public const float DURCHBRUCH_CHANCE_DANACH = 0.10f;

    // ---------------------------------------------------------------- Formeln

    // Sammelrate relativ zur Grundrate - für NPCs und Spieler.
    public static double QiFaktor(byte begabung, byte stufe) => begabung / QI_FAKTOR_BASIS * (1 + stufe);

    // Qi-Maximum auf einer Stufe - für NPC-Menschen und Spieler gleich.
    public static ulong QiMaximumFuerStufe(byte stufe) => QI_MAXIMUM_TABELLE[stufe];

    // Einmal berechnet statt Math.Pow pro Mensch und Tick (Aufbereiten gleicht jeden Tick alle Zeilen ab).
    private static readonly ulong[] QI_MAXIMUM_TABELLE = QiMaximumTabelle();

    private static ulong[] QiMaximumTabelle()
    {
        var t = new ulong[256];
        for (int s = 0; s < t.Length; s++) t[s] = (ulong)Math.Round(QI_MAXIMUM_START * Math.Pow(QI_MAXIMUM_FAKTOR, s));
        return t;
    }

    public static float DurchbruchChance(byte stufe) =>
        stufe < DURCHBRUCH_CHANCEN.Length ? DURCHBRUCH_CHANCEN[stufe] : DURCHBRUCH_CHANCE_DANACH;

    public static byte BegabungWuerfeln(Random rng) => (byte)rng.Next(1, 101);

    public static bool KannSammeln(in KultivierungDaten q) => q.QiBegabt || q.Stufe >= 1;

    // Lebensdauer eines NPCs im Tick: für Menschen um ihre Kultivierungsstufe verlängert (Alterstod in OekoKarte).
    public static long LebensdauerUs(KartenZustand k, int i, in NpcVerhalten p)
    {
        double faktor = k.Qi.TryGetValue(k.Npcs[i].NpcId, out var q) ? 1 + LEBEN_PRO_STUFE * q.Stufe : 1;
        return (long)(p.LebensdauerS * faktor * US_PRO_S);
    }

    public static KultivierungDaten KultivierungInitial(Random rng, ulong npcId, uint mapId,
        double qiBegabtChance = QI_BEGABT_CHANCE) => new KultivierungDaten
    {
        NpcId        = npcId,
        MapId        = mapId,
        Qi           = 0,
        QiMaximum    = QI_MAXIMUM_START,
        Stufe        = 0,
        Begabung     = BegabungWuerfeln(rng),
        QiBegabt     = rng.NextDouble() < qiBegabtChance,
        Charakterzug = 0,
    };

    // ---------------------------------------------------------------- Aufbau pro Tick

    // Nachdem das Modul die Kultivierungs- und Lehen-Zeilen der Karte in k.Qi/k.LehenVon geladen hat (nur auf
    // Karten mit Menschen): Maxima angleichen, Charakterzüge anwenden, Empfänger und Angegriffene vorberechnen,
    // Herrschaft aufbauen.
    public static void Aufbereiten(KartenZustand k)
    {
        // Bestand von vor der Balance-Änderung (Maximum ×1,5 pro Stufe): auf den Stufenwert angleichen.
        List<KultivierungDaten>? anzugleichen = null;
        foreach (var q in k.Qi.Values)
            if (q.QiMaximum != QiMaximumFuerStufe(q.Stufe)) (anzugleichen ??= new()).Add(q);
        if (anzugleichen != null)
            foreach (var q in anzugleichen)
            {
                var neu = q;
                neu.QiMaximum = QiMaximumFuerStufe(q.Stufe);
                neu.Qi = Math.Min(neu.Qi, neu.QiMaximum);
                QiSchreiben(k, neu);
            }
        ZuegeAnwenden(k); // Charakterzüge: Profile, HP, Rebellen, Auren (Charakterzuege.cs)
        k.Sp.Messung.Punkt($"laden_zuege K{k.MapId}");

        // Einmal pro Tick statt pro Mensch: wer Qi empfangen kann (die Spender suchen nur in dieser Liste - es sind
        // meist wenige) und wer gerade angegriffen wird (HeldenAlarm). Empfänger, die im Tick voll werden, filtert
        // Empfaengt beim Suchen; neue Empfänger entstehen im Tick nicht (Sammelfähigkeit geht nie verloren).
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Npcs[i].Art != (byte)NpcArt.Mensch) continue;
            if (Empfaengt(k, i)) k.Empfaenger.Add(i);
            var z = k.Zustand[i];
            if (z.FeindBisUs > k.Jetzt
                || (z.GruppeId != 0 && k.Gruppen.TryGetValue(z.GruppeId, out var g) && g.FeindBisUs > k.Jetzt))
                k.Angegriffen.Add(i);
        }
        HerrschaftAufbauen(k); // Oberhäupter, neue Herrschaften, Herausforderungen (Herrschaft.cs)
    }

    public static void QiSchreiben(KartenZustand k, in KultivierungDaten q)
    {
        k.Qi[q.NpcId] = q;
        if (!k.QiNeu.Contains(q.NpcId)) k.QiGeaendert.Add(q.NpcId);
    }

    // ---------------------------------------------------------------- Verhalten (aus NpcHandeln)

    // Sammelfähiger, satter Mensch mit genug Qi: zu einem Empfänger gehen und dort spenden. Läuft vor dem
    // Gruppenzusammenhalt, sonst zöge der Zusammenhalt den Spender auf dem Weg wieder zurück.
    public static bool KultivierungSpenden(KartenZustand k, int i, bool hungrig, long jetzt)
    {
        var n = k.Npcs[i];
        // Volles Qi ohne Sammelfähigkeit (z. B. im Editor gesetzt): Durchbruch versuchen.
        if (n.Art == (byte)NpcArt.Mensch && k.Qi.TryGetValue(n.NpcId, out var voll) && voll.Qi >= voll.QiMaximum && !KannSammeln(voll))
            NpcDurchbruch(k, n.NpcId);
        if (hungrig || !SammelnderMensch(k, i, out var q)) return false;
        if (!QiSpenden(k, i, q, jetzt)) return false;
        k.Aktionen[i] = (byte)Aktion.QiSpenden;
        return true;
    }

    // Sammelfähiger, satter Mensch ohne anderes zu tun (nach dem Zusammenhalt, statt zu wandern): meditieren.
    public static bool KultivierungMeditieren(KartenZustand k, int i, bool hungrig)
    {
        if (hungrig || !SammelnderMensch(k, i, out var q)) return false;
        if (ZumQiOrt(k, i)) return true; // Entdecker: erst zum gemerkten Qi-Ort
        Meditieren(k, i, q);
        k.Aktionen[i] = (byte)Aktion.Meditieren;
        return true;
    }

    private static bool SammelnderMensch(KartenZustand k, int i, out KultivierungDaten q)
    {
        q = default;
        var n = k.Npcs[i];
        return n.Art == (byte)NpcArt.Mensch && k.Qi.TryGetValue(n.NpcId, out q) && KannSammeln(q);
    }

    // Qi += Rate (Begabung, Stufe, Spirit Stones der Kachel), exakt angespart im QiPuffer; gutgeschrieben werden
    // die ganzen Einheiten im Meditationsblock des NPCs oder sobald sie das Qi füllen (Durchbruch ohne Verzögerung).
    internal static void Meditieren(KartenZustand k, int i, KultivierungDaten q)
    {
        if (q.Qi >= q.QiMaximum) { NpcDurchbruch(k, q.NpcId); return; }
        var n = k.Npcs[i];
        var puffer_ = k.Sp.QiPuffer;
        ref readonly var w = ref Wirkung(q); // Weiser schneller, Magier doppelter Spirit-Stone-Bonus
        byte steine = k.Steine.Length > 0 ? k.Steine[n.PosX + n.PosY * WELT_BREITE] : (byte)0;
        double rate = QI_NPC_PRO_S * QiFaktor(q.Begabung, q.Stufe) * w.MeditationFaktor
                      * (1 + QI_SPIRIT_STEIN * steine * w.SpiritSteinFaktor)
                      * (AuraHat(k, i, AURA_SCHOENHEIT) ? SCHOENHEIT_MEDITATION : 1.0); // Liebender 5 in der Nähe
        puffer_.TryGetValue(q.NpcId, out double puffer);
        puffer += rate;
        double ganz = Math.Floor(puffer);
        bool fuellt = q.Qi + (ulong)ganz >= q.QiMaximum;
        if (ganz < 1 || !(fuellt || ImTakt(q.NpcId, k.Tick, MEDITATION_BLOCK)))
        {
            puffer_[q.NpcId] = puffer;
            return;
        }
        q.Qi = Math.Min(q.Qi + (ulong)ganz, q.QiMaximum);
        QiSchreiben(k, q);
        if (fuellt)
        {
            puffer_.Remove(q.NpcId); // was über das Maximum ginge, verfällt (wie vorher beim Kappen)
            NpcDurchbruch(k, q.NpcId);
        }
        else puffer_[q.NpcId] = puffer - ganz;
    }

    // Kann j Qi empfangen? Ein Mensch, der selbst nicht sammeln kann und noch Platz hat.
    internal static bool Empfaengt(KartenZustand k, int j)
    {
        var n = k.Npcs[j];
        return n.Art == (byte)NpcArt.Mensch && k.Qi.TryGetValue(n.NpcId, out var q) && !KannSammeln(q) && q.Qi < q.QiMaximum;
    }

    private static bool QiSpenden(KartenZustand k, int i, KultivierungDaten q, long jetzt)
    {
        var n = k.Npcs[i];
        var sp = k.Sp;
        ref readonly var w = ref Wirkung(q); // Fürsorger: öfter und schon ab 25 %
        if (q.Qi < Math.Max(1UL, (ulong)(q.QiMaximum * w.SpendeAbAnteil))) { sp.Spendeziele.Remove(n.NpcId); return false; }
        double abstand = SPENDE_ABSTAND_S * w.SpendeAbstandFaktor
                         * (AuraHat(k, i, AURA_GEMEINSCHAFT) ? GEMEINSCHAFT_SPENDE_FAKTOR : 1.0); // Jedermann 3 in der Nähe
        if (sp.LetzteSpende.TryGetValue(n.NpcId, out long zuletzt) && jetzt - zuletzt < (long)(abstand * US_PRO_S)) return false;

        int e = SpendeEmpfaenger(k, i, jetzt);
        if (e < 0) { sp.Spendeziele.Remove(n.NpcId); return false; }
        var en = k.Npcs[e];
        if (Cheb(n.PosX, n.PosY, en.PosX, en.PosY) > 1)
        {
            Laufen(k, i, en.PosX, en.PosY, weg: false, sprint: false);
            return true;
        }

        var eq = k.Qi[en.NpcId];
        ulong menge = Math.Min(QI_SPENDE_MENGE, Math.Min(q.Qi, eq.QiMaximum - eq.Qi));
        k.AktZielGesetzt[i] = true; k.AktZielX[i] = en.PosX; k.AktZielY[i] = en.PosY;
        sp.Spendeziele.Remove(n.NpcId);
        sp.LetzteSpende[n.NpcId] = jetzt;
        if (menge == 0) return true;
        q.Qi -= menge;
        QiSchreiben(k, q);
        eq.Qi += menge;
        QiSchreiben(k, eq);
        KultZaehler(k).Spenden++;
        if (eq.Qi >= eq.QiMaximum) NpcDurchbruch(k, eq.NpcId);
        return true;
    }

    // Empfänger in Wahrnehmungsweite: Familie vor Fremden, dann wer seinem Durchbruch am nächsten ist
    // (die Spenden sammeln sich bei einem, statt sich dünn zu verteilen), dann der nächste. Der gewählte
    // Empfänger bleibt SPENDEZIEL_S lang, damit der Spender nicht zwischen zweien pendelt.
    private static int SpendeEmpfaenger(KartenZustand k, int i, long jetzt)
    {
        var n = k.Npcs[i];
        var sp = k.Sp;
        if (sp.Spendeziele.TryGetValue(n.NpcId, out var ziel) && ziel.BisUs > jetzt
            && k.IndexVonId.TryGetValue(ziel.Empfaenger, out int alt) && !k.Tot[alt] && Empfaengt(k, alt))
            return alt;

        ulong gid = k.Zustand[i].GruppeId;
        int r = ProfilVon(k, i).Wahrnehmungsradius;
        var spendeZiel = k.Qi.TryGetValue(n.NpcId, out var spender) ? Wirkung(spender).SpendeZiel : SpendeZiel.NaechsterDurchbruch;
        int beste = -1, besteDist = int.MaxValue;
        bool besteFamilie = false;
        double besteAnteil = double.MinValue;
        foreach (int j in k.Empfaenger) // vorberechnet (Aufbereiten) - statt die ganze Sichtweite abzusuchen
        {
            if (j == i || k.Tot[j] || !Empfaengt(k, j)) continue;
            var m = k.Npcs[j];
            int dist = Cheb(n.PosX, n.PosY, m.PosX, m.PosY);
            if (dist > r) continue;
            bool familie = gid != 0 && k.Zustand[j].GruppeId == gid;
            var eq = k.Qi[m.NpcId];
            // Je größer, desto lieber: Standard = am nächsten am Durchbruch, Weiser = am begabtesten,
            // Jedermann = am wenigsten Qi.
            double anteil = spendeZiel switch
            {
                SpendeZiel.Begabteste => eq.Begabung,
                SpendeZiel.Aermste    => -(double)eq.Qi,
                _                     => (double)eq.Qi / Math.Max(1UL, eq.QiMaximum),
            };
            bool besser = beste < 0
                || (familie && !besteFamilie)
                || (familie == besteFamilie && (anteil > besteAnteil || (anteil == besteAnteil && dist < besteDist)));
            if (!besser) continue;
            beste = j; besteDist = dist; besteFamilie = familie; besteAnteil = anteil;
        }
        if (beste >= 0) sp.Spendeziele[n.NpcId] = (k.Npcs[beste].NpcId, jetzt + SPENDEZIEL_S * US_PRO_S);
        return beste;
    }

    // Qi voll: Durchbruch versuchen (Chancen wie bei Spielern). Erfolg: Stufe+1, QiMaximumFuerStufe, Qi 0 -
    // beim ersten Erreichen von Stufe 1 erwacht der Mensch und bekommt einen Charakterzug. Fehlschlag:
    // ein Teil des Qi geht verloren (Standard die Hälfte).
    public static void NpcDurchbruch(KartenZustand k, ulong npcId)
    {
        var q = k.Qi[npcId];
        if (q.Qi < q.QiMaximum) return;
        var z = KultZaehler(k);
        z.Versuche++;
        ref readonly var w = ref Wirkung(q);
        int i = k.IndexVonId.TryGetValue(npcId, out int idx) ? idx : -1;
        double chance = DurchbruchChance(q.Stufe) + w.DurchbruchBonus;                    // Magier
        if (i >= 0 && AuraHat(k, i, AURA_PERSPEKTIVE)) chance += PERSPEKTIVE_BONUS;        // Narr in der Nähe
        if (i >= 0 && !KannSammeln(q) && AuraHat(k, i, AURA_LEHREN)) chance += LEHREN_BONUS; // Weiser lehrt
        if (k.Rng.NextDouble() < chance)
        {
            z.Erfolge++;
            q.Stufe++;
            q.QiMaximum = QiMaximumFuerStufe(q.Stufe);
            q.Qi = 0;
            if (q.Charakterzug == 0)
            {
                // Weiser ab Stufe 5 in der Nähe (Wissen weitergeben): oft ein ruhiger Zug statt eines zufälligen.
                if (i >= 0 && AuraHat(k, i, AURA_WISSEN) && k.Rng.NextDouble() < WISSEN_CHANCE)
                {
                    q.Charakterzug = (byte)RUHIGE_ZUEGE[k.Rng.Next(RUHIGE_ZUEGE.Length)];
                    z.Weitergegeben++;
                }
                else q.Charakterzug = (byte)k.Rng.Next(1, CHARAKTERZUEGE + 1);
                z.Erwacht++;
                k.Sp.Log.Info($"Karte {k.MapId}: Mensch #{npcId} erwacht (Stufe {q.Stufe}, {(Charakterzug)q.Charakterzug}).");
            }
            else
            {
                k.Sp.Log.Info($"Karte {k.MapId}: Mensch #{npcId} Durchbruch auf Stufe {q.Stufe}.");
            }
        }
        else
        {
            // Fehlschlag kostet einen Teil des Qi: Standard die Hälfte, Weiser ein Viertel, Unschuldiger nichts.
            q.Qi = (ulong)Math.Round(q.QiMaximum * (1.0 - w.FehlschlagVerlust));
            if (q.Qi >= q.QiMaximum && q.QiMaximum > 0) q.Qi = q.QiMaximum - 1; // sonst sofort der nächste Versuch
        }
        QiSchreiben(k, q);
    }

    // Einmal pro Spielminute (Statistik.MinuteAbschliessen), nur für Karten mit Menschen.
    internal static void KultivierungLoggen(KartenZustand k)
    {
        if (k.Qi.Count == 0) return;
        int begabt = 0, sammeln = 0;
        var stufen = new List<int>();
        var zuege = new int[CHARAKTERZUEGE + 1];
        foreach (var q in k.Qi.Values)
        {
            if (!k.Lebt(q.NpcId)) continue;
            if (q.Charakterzug <= CHARAKTERZUEGE) zuege[q.Charakterzug]++;
            if (q.QiBegabt) begabt++;
            if (KannSammeln(q)) sammeln++;
            while (stufen.Count <= q.Stufe) stufen.Add(0);
            stufen[q.Stufe]++;
        }
        var z = KultZaehler(k);
        k.Sp.Log.Info($"Kultivierung Karte {k.MapId}: begabt {begabt}, sammeln {sammeln}, stufen [{string.Join(",", stufen)}], " +
                 $"spenden {z.Spenden}, durchbrueche {z.Erfolge}/{z.Versuche}, erwacht {z.Erwacht}, geheilt {z.Geheilt} seit letztem Log, " +
                 $"zuege [{string.Join(",", new ArraySegment<int>(zuege, 1, CHARAKTERZUEGE))}], " +
                 $"hoehere stufen: patrouillen {z.Patrouillen}, fernangriffe {z.Fernangriffe}, steine {z.Steine}, " +
                 $"geweckt {z.Geweckt}, weitergegeben {z.Weitergegeben}, neues land {z.NeuesLand}, mitgegessen {z.Mitgegessen}, " +
                 $"versammelt {z.Versammelt}");
        k.Sp.KultivierungsZaehler[k.MapId] = new KultivierungsZaehler();
    }
}

// Regeln für Spieler, die mit der Kultivierung der NPCs übereinstimmen müssen (Reducer QiSammeln/Durchbruch).
public static class SpielerRegeln
{
    public const ulong  QI_PRO_SAMMELN       = 10;  // pro Klick bei QiFaktor 1 (Begabung 50, Stufe 0)
    public const ushort SPIELER_HP_START     = 100;
    public const ushort SPIELER_HP_PRO_STUFE = 20;  // HpMaximum-Zuwachs pro gelungenem Durchbruch

    // Qi pro Klick: Begabung und Stufe bestimmen die Menge (gleiche Formel wie bei NPC-Menschen), mindestens 1.
    public static ulong QiProSammeln(byte begabung, byte stufe) =>
        Math.Max(1UL, (ulong)Math.Round(QI_PRO_SAMMELN * Kultivierung.QiFaktor(begabung, stufe)));

    // Qi-Maximum auf den Wert der Stufe bringen (Bestand von vor der Balance-Änderung am 12.12.2026:
    // ×1,5 statt ×1,1 pro Stufe). true = geändert.
    public static bool QiAngleichen(byte stufe, ref ulong qi, ref ulong qiMaximum)
    {
        ulong soll = Kultivierung.QiMaximumFuerStufe(stufe);
        if (qiMaximum == soll) return false;
        qiMaximum = soll;
        qi = Math.Min(qi, soll);
        return true;
    }
}
