namespace Xianxia.Simulation;

// Der Simulationsteil eines NpcTicks für eine Karte - zwischen dem Laden der Zeilen (KartenZustand.Aufbauen,
// Kultivierung.Aufbereiten) und dem Zurückschreiben, die beide das Modul übernimmt:
//   1. jeder lebende NPC handelt einmal (Handeln.NpcHandeln),
//   2. die Verhaltensstatistik zählt mit,
//   3. die Ökologie läuft in ihren Takten (Tod, Gruppen, Fortpflanzung, Bauverfall, Herrschaft),
//   4. SpeichernVorbereiten gleicht den Gruppen-Spiegel der Npc-Zeilen ab.
public static class Tick
{
    public static void Simulieren(KartenZustand k)
    {
        var m = k.Sp.Messung;
        if (m.Zweigtick)
        {
            // Eichung: 100 Zeilen ohne Arbeit dazwischen = Kosten einer Logzeile, zieht das Skript ab.
            for (int e = 0; e < 100; e++) k.Sp.Log.Info($"NpcZweig eichung {NpcArt.Mensch} {(e < 0 ? 1 : 0)} {(byte)e}");
            k.Sp.Log.Info($"NpcZweig Start K{k.MapId}");
            for (int i = 0; i < k.Npcs.Length; i++)
                if (!k.Tot[i])
                {
                    m.Schritte = i % Messung.ZWEIG_STICHPROBE == 0;
                    Handeln.NpcHandeln(k, i);
                    m.Schritte = false;
                    ZweigMesspunkt(k, i);
                }
        }
        else
        {
            for (int i = 0; i < k.Npcs.Length; i++)
                if (!k.Tot[i]) Handeln.NpcHandeln(k, i);
        }
        m.Punkt($"handeln K{k.MapId}");
        VerhaltenZaehlen(k, k.Jetzt);
        m.Punkt($"verhalten_zaehlen K{k.MapId}");
        OekoKarte(k);
    }

    // Vor dem Zurückschreiben: Npc.GruppeId spiegelt NpcZustand.GruppeId (Gruppenwechsel, Teilung,
    // Altbestand ohne Spiegel) - geänderte Npc-Zeilen werden markiert.
    public static void SpeichernVorbereiten(KartenZustand k)
    {
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i]) continue;
            if (k.Npcs[i].GruppeId != k.Zustand[i].GruppeId)
            {
                k.Npcs[i].GruppeId = k.Zustand[i].GruppeId;
                k.NpcGeaendert[i] = true;
            }
        }
    }

    private static void ZweigMesspunkt(KartenZustand k, int i)
    {
        var n = k.Npcs[i];
        bool sammelt = false;
        byte zug = 0;
        if (k.Qi.TryGetValue(n.NpcId, out var q)) { sammelt = KannSammeln(q); zug = q.Charakterzug; }
        k.Sp.Log.Info($"NpcZweig {AKTION_KURZ[k.Aktionen[i]]} {n.Art} {(sammelt ? 1 : 0)} {zug}");
    }
}
