using SpacetimeDB;
using System;
using System.Collections.Generic;

// Kultivierung der NPC-Menschen (seit 11.12.2026). Gleiche partielle Klasse wie Lib.cs/Npcs.cs.
//
// Jeder Mensch hat eine Zeile in Kultivierung: Qi, Stufe, eine zufällige Sammelbegabung und ab
// Stufe 1 einen Charakterzug. Sammeln kann nur, wer Qi-begabt geboren ist (QI_BEGABT_CHANCE, 1:100)
// oder Stufe 1 erreicht hat. Sammelnde Menschen meditieren, wenn sie satt und untätig sind, und
// spenden gezielt Qi an Menschen, die selbst nicht sammeln können - mit genug gespendetem Qi schafft
// auch ein gewöhnlicher Mensch den Durchbruch. Stufe 1 = Erwachen: das Bewusstsein öffnet sich für den
// Weg zur Göttlichkeit, der Mensch bekommt einen der 12 Archetypen als Charakterzug (Wirkungen: Charakterzuege.cs).
//
// Die Sammelrate (QiFaktor: Begabung und Stufe) gilt auch für Spieler (QiSammeln in Lib.cs), ebenso
// die Durchbruch-Chancen. Eigene Tabelle statt Spalten an Npc: Npc wird bei jedem Schritt geschrieben,
// Qi nur selten - so bleiben Positions-Updates und Commitlog schlank.
public static partial class Module
{
    // ---------------------------------------------------------------- Konstanten

    private const double QI_BEGABT_CHANCE   = 0.01; // Anteil der Menschen, die sammelfähig geboren werden
    private const double QI_FAKTOR_BASIS    = 50;   // Begabung 50 auf Stufe 0 = Faktor 1
    private const double QI_NPC_PRO_S       = 0.1;  // Qi pro Meditations-Tick (1 s Spielzeit) bei Faktor 1
    private const double QI_SPIRIT_STEIN    = 0.25; // +25 % Sammelrate je Spirit Stone auf der Kachel
    private const ulong  QI_MAXIMUM_START   = 100;  // wie bei Spielern
    // QiMaximum pro Stufe (QiMaximumFuerStufe): ×1,5 je Stufe. Die Sammelrate wächst linear mit der Stufe
    // (QiFaktor: 1 + Stufe) - der Bedarf muss schneller wachsen, sonst wird jede Stufe leichter als die vorige.
    // Am 12.12.2026 kurz ×1,1 (aus einer Rechnung ohne Begabungsspitzen, Weise, Spirit Stones): die besten Menschen
    // stiegen dann alle ~4 Spielminuten eine Stufe, bis Stufe 30 in einer Stunde. Gemessen und hochgerechnet mit ×1,5:
    // Spitzenbegabte Stufe 10 nach ~3, Stufe 20 nach ~75 Spielstunden; Durchschnitt (Begabung 50) Stufe 5 nach ~6 h.
    private const double QI_MAXIMUM_FAKTOR  = 1.5;
    private const double SPENDE_AB_ANTEIL   = 0.5;  // gespendet wird erst ab diesem Anteil des eigenen Maximums ...
    private const ulong  QI_SPENDE_MENGE    = 20;   // ... so viel auf einmal ...
    private const long   SPENDE_ABSTAND_S   = 600;  // ... höchstens alle 600 s Spielzeit pro Spender
    private const long   SPENDEZIEL_S       = 60;   // so lange gilt ein gewählter Empfänger
    // Kultivierung verlängert das Leben: Lebensdauer × (1 + LEBEN_PRO_STUFE · Stufe), also +100 % pro Stufe
    // (Stufe 1: 2×, Stufe 4: 5×, Stufe 9: 10×). Clients spiegeln den Wert (LEBEN_PRO_STUFE in npc.ts).
    private const double LEBEN_PRO_STUFE    = 1.0;
    // Meditation wird pro Tick exakt in QI_PUFFER angespart und nur alle MEDITATION_BLOCK Ticks (gestaffelt pro NPC)
    // bzw. sofort bei vollem Qi gutgeschrieben - gleiche Qi-Menge, aber ~10x weniger Kultivierung-Updates (vorher
    // ~900 pro Tick bei 3.650 Menschen, jedes geht an alle Abonnenten und in den Commitlog).
    private const int    MEDITATION_BLOCK   = 10;

    private static readonly float[] DURCHBRUCH_CHANCEN = { 0.85f, 0.60f, 0.35f, 0.15f }; // nach Stufe
    private const float DURCHBRUCH_CHANCE_DANACH = 0.10f;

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
    private const int CHARAKTERZUEGE = 12;

    // ---------------------------------------------------------------- Tabelle

    // Eine Zeile pro Mensch (NpcArt.Mensch), angelegt in NpcEinfuegen, gelöscht in NpcEntfernen.
    // Public: Editor und Spielclient zeigen Qi, Stufe und Charakterzug.
    [SpacetimeDB.Table(Accessor = "Kultivierung", Public = true)]
    public partial struct Kultivierung
    {
        [PrimaryKey] public ulong NpcId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public ulong Qi;
        public ulong QiMaximum;
        public byte  Stufe;
        public byte  Begabung;     // 1-100, zufällig; bestimmt mit der Stufe die Sammelrate (QiFaktor)
        public bool  QiBegabt;     // von Geburt an sammelfähig
        public byte  Charakterzug; // Charakterzug, 0 bis zum Erwachen (Stufe 1)
    }

    // ---------------------------------------------------------------- Formeln

    // Sammelrate relativ zur Grundrate - für NPCs und Spieler.
    private static double QiFaktor(byte begabung, byte stufe) => begabung / QI_FAKTOR_BASIS * (1 + stufe);

    // Qi-Maximum auf einer Stufe - für NPC-Menschen und Spieler gleich.
    private static ulong QiMaximumFuerStufe(byte stufe) => QI_MAXIMUM_TABELLE[stufe];

    // Einmal berechnet statt Math.Pow pro Mensch und Tick (KultivierungLaden gleicht jeden Tick alle Zeilen ab).
    private static readonly ulong[] QI_MAXIMUM_TABELLE = QiMaximumTabelle();

    private static ulong[] QiMaximumTabelle()
    {
        var t = new ulong[256];
        for (int s = 0; s < t.Length; s++) t[s] = (ulong)Math.Round(QI_MAXIMUM_START * Math.Pow(QI_MAXIMUM_FAKTOR, s));
        return t;
    }

    private static float DurchbruchChance(byte stufe) =>
        stufe < DURCHBRUCH_CHANCEN.Length ? DURCHBRUCH_CHANCEN[stufe] : DURCHBRUCH_CHANCE_DANACH;

    private static byte BegabungWuerfeln(ReducerContext ctx) => (byte)ctx.Rng.Next(1, 101);

    private static bool KannSammeln(in Kultivierung q) => q.QiBegabt || q.Stufe >= 1;

    // Lebensdauer eines NPCs im Tick: für Menschen um ihre Kultivierungsstufe verlängert (Alterstod in OekoKarte).
    private static long LebensdauerUs(KartenZustand k, int i, in NpcVerhalten p)
    {
        double faktor = k.Qi.TryGetValue(k.Npcs[i].NpcId, out var q) ? 1 + LEBEN_PRO_STUFE * q.Stufe : 1;
        return (long)(p.LebensdauerS * faktor * US_PRO_S);
    }

    private static Kultivierung KultivierungInitial(ReducerContext ctx, ulong npcId, uint mapId,
        double qiBegabtChance = QI_BEGABT_CHANCE) => new Kultivierung
    {
        NpcId        = npcId,
        MapId        = mapId,
        Qi           = 0,
        QiMaximum    = QI_MAXIMUM_START,
        Stufe        = 0,
        Begabung     = BegabungWuerfeln(ctx),
        QiBegabt     = ctx.Rng.NextDouble() < qiBegabtChance,
        Charakterzug = 0,
    };

    // ---------------------------------------------------------------- Modulspeicher

    // Reiner Simulationszustand, nach einem Publish leer (dann spendet ein Spender eben einmal früher).
    private static readonly Dictionary<ulong, long> LETZTE_SPENDE = new();                        // Spender -> Spielzeit
    private static readonly Dictionary<ulong, (ulong Empfaenger, long BisUs)> SPENDEZIELE = new(); // Spender -> Empfänger
    // Angespartes, noch nicht gutgeschriebenes Meditations-Qi (Bruchteile inklusive). Geht bei Publish/Neustart
    // verloren (höchstens MEDITATION_BLOCK Ticks Meditation) und bei einem zurückgerollten Tick doppelt an.
    private static readonly Dictionary<ulong, double> QI_PUFFER = new();

    // Zähler für die Logzeile "Kultivierung Karte N" (einmal pro Spielminute, VerlaufSchreiben).
    private sealed class KultivierungsZaehler
    {
        public int Spenden, Versuche, Erfolge, Erwacht, Geheilt;
    }
    private static readonly Dictionary<uint, KultivierungsZaehler> KULTIVIERUNGS_ZAEHLER = new();

    private static KultivierungsZaehler KultZaehler(uint mapId)
    {
        if (!KULTIVIERUNGS_ZAEHLER.TryGetValue(mapId, out var z)) KULTIVIERUNGS_ZAEHLER[mapId] = z = new KultivierungsZaehler();
        return z;
    }

    private static void KultivierungVergessen(ulong npcId)
    {
        LETZTE_SPENDE.Remove(npcId);
        SPENDEZIELE.Remove(npcId);
        QI_PUFFER.Remove(npcId);
    }

    // ---------------------------------------------------------------- Laden / Speichern (NpcTick)

    // Nach KarteLaden: Zeilen der Karte laden (nur wenn sie Menschen hat). Menschen ohne Zeile - der
    // Bestand von vor dem 11.12.2026 - bekommen eine neue mit gewürfelter Begabung (1:100 Qi-begabt).
    private static void KultivierungLaden(ReducerContext ctx, KartenZustand k)
    {
        if (k.ArtAnzahl[(int)NpcArt.Mensch] == 0) return;
        foreach (var q in ctx.Db.Kultivierung.MapId.Filter(k.MapId)) k.Qi[q.NpcId] = q;
        Messpunkt($"laden_kult K{k.MapId}");
        // Fehlen Zeilen, einzeln über den Primärschlüssel nachsehen, bevor nachgerüstet wird. Grund (12.12.2026):
        // der MapId-Filter lieferte bei genau 1024 Zeilen (32 Byte je Zeile = 32 KiB) gar nichts - vermutlich ein
        // Pufferfehler der Laufzeit beim exakt gefüllten Lesepuffer. Das Nachrüsten legte dann für alle Menschen
        // doppelte Zeilen an, jeder NpcTick scheiterte, und Karte 2 stand ab 11.12. 20:26 still.
        int geladen = k.Qi.Count, einzeln = 0;
        foreach (var n in k.Npcs)
        {
            if (n.Art != (byte)NpcArt.Mensch || k.Qi.ContainsKey(n.NpcId)) continue;
            var vorhanden = ctx.Db.Kultivierung.NpcId.Find(n.NpcId);
            if (vorhanden != null)
            {
                k.Qi[n.NpcId] = vorhanden.Value;
                einzeln++;
                continue;
            }
            k.Qi[n.NpcId] = KultivierungInitial(ctx, n.NpcId, k.MapId);
            k.QiNeu.Add(n.NpcId);
        }
        if (einzeln > 0 && MESSTICK)
            Log.Warn($"KultivierungLaden K{k.MapId}: Filter lieferte {geladen} Zeilen, {einzeln} einzeln nachgeladen, {k.QiNeu.Count} nachgerüstet");
        // Bestand von vor der Balance-Änderung (Maximum ×1,5 pro Stufe): auf den Stufenwert angleichen.
        List<Kultivierung>? anzugleichen = null;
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
        Messpunkt($"laden_zuege K{k.MapId}");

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
        HerrschaftLaden(ctx, k); // Lehen, Oberhäupter, Herausforderungen (Herrschaft.cs)
    }

    private static void QiSchreiben(KartenZustand k, in Kultivierung q)
    {
        k.Qi[q.NpcId] = q;
        if (!k.QiNeu.Contains(q.NpcId)) k.QiGeaendert.Add(q.NpcId);
    }

    private static bool Lebt(KartenZustand k, ulong npcId) => k.IndexVonId.TryGetValue(npcId, out int i) && !k.Tot[i];

    // Aus ZustandSpeichern: neue und geänderte Zeilen schreiben; Tote hat NpcEntfernen schon gelöscht.
    private static void KultivierungSpeichern(ReducerContext ctx, KartenZustand k)
    {
        foreach (var id in k.QiNeu)
            if (Lebt(k, id)) EinfuegenGeprueft("Kultivierung (Nachrüsten)", id, () => ctx.Db.Kultivierung.Insert(k.Qi[id]));
        foreach (var id in k.QiGeaendert)
            if (Lebt(k, id)) ctx.Db.Kultivierung.NpcId.Update(k.Qi[id]);
    }

    // ---------------------------------------------------------------- Verhalten (aus NpcHandeln)

    // Sammelfähiger, satter Mensch mit genug Qi: zu einem Empfänger gehen und dort spenden. Läuft vor dem
    // Gruppenzusammenhalt, sonst zöge der Zusammenhalt den Spender auf dem Weg wieder zurück.
    private static bool KultivierungSpenden(ReducerContext ctx, KartenZustand k, int i, bool hungrig, long jetzt)
    {
        var n = k.Npcs[i];
        // Volles Qi ohne Sammelfähigkeit (z. B. im Editor gesetzt): Durchbruch versuchen.
        if (n.Art == (byte)NpcArt.Mensch && k.Qi.TryGetValue(n.NpcId, out var voll) && voll.Qi >= voll.QiMaximum && !KannSammeln(voll))
            NpcDurchbruch(ctx, k, n.NpcId);
        if (hungrig || !SammelnderMensch(k, i, out var q)) return false;
        if (!QiSpenden(ctx, k, i, q, jetzt)) return false;
        k.Aktionen[i] = (byte)Aktion.QiSpenden;
        return true;
    }

    // Sammelfähiger, satter Mensch ohne anderes zu tun (nach dem Zusammenhalt, statt zu wandern): meditieren.
    private static bool KultivierungMeditieren(ReducerContext ctx, KartenZustand k, int i, bool hungrig, long jetzt)
    {
        if (hungrig || !SammelnderMensch(k, i, out var q)) return false;
        if (ZumQiOrt(ctx, k, i, jetzt)) return true; // Entdecker: erst zum gemerkten Qi-Ort
        Meditieren(ctx, k, i, q);
        k.Aktionen[i] = (byte)Aktion.Meditieren;
        return true;
    }

    private static bool SammelnderMensch(KartenZustand k, int i, out Kultivierung q)
    {
        q = default;
        var n = k.Npcs[i];
        return n.Art == (byte)NpcArt.Mensch && k.Qi.TryGetValue(n.NpcId, out q) && KannSammeln(q);
    }

    // Qi += Rate (Begabung, Stufe, Spirit Stones der Kachel), exakt angespart in QI_PUFFER; gutgeschrieben werden
    // die ganzen Einheiten im Meditationsblock des NPCs oder sobald sie das Qi füllen (Durchbruch ohne Verzögerung).
    private static void Meditieren(ReducerContext ctx, KartenZustand k, int i, Kultivierung q)
    {
        if (q.Qi >= q.QiMaximum) { NpcDurchbruch(ctx, k, q.NpcId); return; }
        var n = k.Npcs[i];
        ref readonly var w = ref Wirkung(q); // Weiser schneller, Magier doppelter Spirit-Stone-Bonus
        byte steine = k.Steine.Length > 0 ? k.Steine[n.PosX + n.PosY * WELT_BREITE] : (byte)0;
        double rate = QI_NPC_PRO_S * QiFaktor(q.Begabung, q.Stufe) * w.MeditationFaktor
                      * (1 + QI_SPIRIT_STEIN * steine * w.SpiritSteinFaktor);
        QI_PUFFER.TryGetValue(q.NpcId, out double puffer);
        puffer += rate;
        double ganz = Math.Floor(puffer);
        bool fuellt = q.Qi + (ulong)ganz >= q.QiMaximum;
        if (ganz < 1 || !(fuellt || ImTakt(q.NpcId, k.Tick, MEDITATION_BLOCK)))
        {
            QI_PUFFER[q.NpcId] = puffer;
            return;
        }
        q.Qi = Math.Min(q.Qi + (ulong)ganz, q.QiMaximum);
        QiSchreiben(k, q);
        if (fuellt)
        {
            QI_PUFFER.Remove(q.NpcId); // was über das Maximum ginge, verfällt (wie vorher beim Kappen)
            NpcDurchbruch(ctx, k, q.NpcId);
        }
        else QI_PUFFER[q.NpcId] = puffer - ganz;
    }

    // Kann j Qi empfangen? Ein Mensch, der selbst nicht sammeln kann und noch Platz hat.
    private static bool Empfaengt(KartenZustand k, int j)
    {
        var n = k.Npcs[j];
        return n.Art == (byte)NpcArt.Mensch && k.Qi.TryGetValue(n.NpcId, out var q) && !KannSammeln(q) && q.Qi < q.QiMaximum;
    }

    private static bool QiSpenden(ReducerContext ctx, KartenZustand k, int i, Kultivierung q, long jetzt)
    {
        var n = k.Npcs[i];
        ref readonly var w = ref Wirkung(q); // Fürsorger: öfter und schon ab 25 %
        if (q.Qi < Math.Max(1UL, (ulong)(q.QiMaximum * w.SpendeAbAnteil))) { SPENDEZIELE.Remove(n.NpcId); return false; }
        if (LETZTE_SPENDE.TryGetValue(n.NpcId, out long zuletzt)
            && jetzt - zuletzt < (long)(SPENDE_ABSTAND_S * w.SpendeAbstandFaktor * US_PRO_S)) return false;

        int e = SpendeEmpfaenger(k, i, jetzt);
        if (e < 0) { SPENDEZIELE.Remove(n.NpcId); return false; }
        var en = k.Npcs[e];
        if (Cheb(n.PosX, n.PosY, en.PosX, en.PosY) > 1)
        {
            Laufen(ctx, k, i, en.PosX, en.PosY, weg: false, sprint: false, jetzt);
            return true;
        }

        var eq = k.Qi[en.NpcId];
        ulong menge = Math.Min(QI_SPENDE_MENGE, Math.Min(q.Qi, eq.QiMaximum - eq.Qi));
        k.AktZielGesetzt[i] = true; k.AktZielX[i] = en.PosX; k.AktZielY[i] = en.PosY;
        SPENDEZIELE.Remove(n.NpcId);
        LETZTE_SPENDE[n.NpcId] = jetzt;
        if (menge == 0) return true;
        q.Qi -= menge;
        QiSchreiben(k, q);
        eq.Qi += menge;
        QiSchreiben(k, eq);
        KultZaehler(k.MapId).Spenden++;
        if (eq.Qi >= eq.QiMaximum) NpcDurchbruch(ctx, k, eq.NpcId);
        return true;
    }

    // Empfänger in Wahrnehmungsweite: Familie vor Fremden, dann wer seinem Durchbruch am nächsten ist
    // (die Spenden sammeln sich bei einem, statt sich dünn zu verteilen), dann der nächste. Der gewählte
    // Empfänger bleibt SPENDEZIEL_S lang, damit der Spender nicht zwischen zweien pendelt.
    private static int SpendeEmpfaenger(KartenZustand k, int i, long jetzt)
    {
        var n = k.Npcs[i];
        if (SPENDEZIELE.TryGetValue(n.NpcId, out var ziel) && ziel.BisUs > jetzt
            && k.IndexVonId.TryGetValue(ziel.Empfaenger, out int alt) && !k.Tot[alt] && Empfaengt(k, alt))
            return alt;

        ulong gid = k.Zustand[i].GruppeId;
        int r = ProfilVon(k, i).Wahrnehmungsradius;
        var spendeZiel = k.Qi.TryGetValue(n.NpcId, out var spender) ? Wirkung(spender).SpendeZiel : SpendeZiel.NaechsterDurchbruch;
        int beste = -1, besteDist = int.MaxValue;
        bool besteFamilie = false;
        double besteAnteil = double.MinValue;
        foreach (int j in k.Empfaenger) // vorberechnet (KultivierungLaden) - statt die ganze Sichtweite abzusuchen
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
        if (beste >= 0) SPENDEZIELE[n.NpcId] = (k.Npcs[beste].NpcId, jetzt + SPENDEZIEL_S * US_PRO_S);
        return beste;
    }

    // Qi voll: Durchbruch versuchen (Chancen wie bei Spielern). Erfolg: Stufe+1, QiMaximumFuerStufe, Qi 0 -
    // beim ersten Erreichen von Stufe 1 erwacht der Mensch und bekommt einen Charakterzug. Fehlschlag:
    // halbes Qi bleibt.
    private static void NpcDurchbruch(ReducerContext ctx, KartenZustand k, ulong npcId)
    {
        var q = k.Qi[npcId];
        if (q.Qi < q.QiMaximum) return;
        var z = KultZaehler(k.MapId);
        z.Versuche++;
        ref readonly var w = ref Wirkung(q);
        int i = k.IndexVonId.TryGetValue(npcId, out int idx) ? idx : -1;
        double chance = DurchbruchChance(q.Stufe) + w.DurchbruchBonus;                    // Magier
        if (i >= 0 && AuraHat(k, i, AURA_PERSPEKTIVE)) chance += PERSPEKTIVE_BONUS;        // Narr in der Nähe
        if (i >= 0 && !KannSammeln(q) && AuraHat(k, i, AURA_LEHREN)) chance += LEHREN_BONUS; // Weiser lehrt
        if (ctx.Rng.NextDouble() < chance)
        {
            z.Erfolge++;
            q.Stufe++;
            q.QiMaximum = QiMaximumFuerStufe(q.Stufe);
            q.Qi = 0;
            if (q.Charakterzug == 0)
            {
                q.Charakterzug = (byte)ctx.Rng.Next(1, CHARAKTERZUEGE + 1);
                z.Erwacht++;
                Log.Info($"Karte {k.MapId}: Mensch #{npcId} erwacht (Stufe {q.Stufe}, {(Charakterzug)q.Charakterzug}).");
            }
            else
            {
                Log.Info($"Karte {k.MapId}: Mensch #{npcId} Durchbruch auf Stufe {q.Stufe}.");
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

    // Einmal pro Spielminute (VerlaufSchreiben), nur für Karten mit Menschen.
    private static void KultivierungLoggen(KartenZustand k)
    {
        if (k.Qi.Count == 0) return;
        int begabt = 0, sammeln = 0;
        var stufen = new List<int>();
        var zuege = new int[CHARAKTERZUEGE + 1];
        foreach (var q in k.Qi.Values)
        {
            if (!Lebt(k, q.NpcId)) continue;
            if (q.Charakterzug <= CHARAKTERZUEGE) zuege[q.Charakterzug]++;
            if (q.QiBegabt) begabt++;
            if (KannSammeln(q)) sammeln++;
            while (stufen.Count <= q.Stufe) stufen.Add(0);
            stufen[q.Stufe]++;
        }
        var z = KultZaehler(k.MapId);
        Log.Info($"Kultivierung Karte {k.MapId}: begabt {begabt}, sammeln {sammeln}, stufen [{string.Join(",", stufen)}], " +
                 $"spenden {z.Spenden}, durchbrueche {z.Erfolge}/{z.Versuche}, erwacht {z.Erwacht}, geheilt {z.Geheilt} seit letztem Log, " +
                 $"zuege [{string.Join(",", new ArraySegment<int>(zuege, 1, CHARAKTERZUEGE))}]");
        KULTIVIERUNGS_ZAEHLER[k.MapId] = new KultivierungsZaehler();
    }

    // ---------------------------------------------------------------- Editor

    // Editor: einen Menschen Qi-begabt machen (oder nicht) und sein Qi setzen - zum Testen und Beobachten,
    // weil 1:100 bei wenigen Menschen oft niemanden trifft. Qi wird auf das Maximum begrenzt; ein volles
    // Qi löst beim nächsten Meditieren bzw. der nächsten Spende den Durchbruch aus.
    [SpacetimeDB.Reducer]
    public static void MenschQiSetzen(ReducerContext ctx, ulong npcId, bool qiBegabt, ulong qi)
    {
        if (!EditorAuthorized(ctx)) throw new Exception("Nicht als Editor angemeldet.");
        var zeile = ctx.Db.Kultivierung.NpcId.Find(npcId);
        if (zeile == null)
        {
            var npc = ctx.Db.Npc.NpcId.Find(npcId);
            if (npc == null || npc.Value.Art != (byte)NpcArt.Mensch) throw new Exception($"NPC #{npcId} ist kein Mensch.");
            zeile = KultivierungInitial(ctx, npcId, npc.Value.MapId); // Bestand vor dem ersten Tick nach dem Publish
            ctx.Db.Kultivierung.Insert(zeile.Value);
        }
        var q = zeile.Value;
        q.QiBegabt = qiBegabt;
        q.Qi = Math.Min(qi, q.QiMaximum);
        ctx.Db.Kultivierung.NpcId.Update(q);
        QI_PUFFER.Remove(npcId); // angespartes Meditations-Qi gehört zum alten Stand
        Log.Info($"Karte {q.MapId}: Editor setzt Mensch #{npcId} {(qiBegabt ? "Qi-begabt" : "nicht Qi-begabt")}, Qi {q.Qi}/{q.QiMaximum}.");
    }
}
