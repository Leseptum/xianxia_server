namespace Xianxia.Simulation;

// Gruppen (Herden, Rudel, Familien): Bildung, Teilung ab TeilenAb, Wechsel.
public static class Gruppen
{
    // Gruppen ab TeilenAb Tieren (Nachwuchs ist dazugekommen) teilen sich: die jüngere Hälfte zieht als neue
    // Gruppe los - ihr ältestes Mitglied wird Gründer - und sucht sich einen eigenen Bau (BauSuchen).
    // Der alte Bau bleibt bei der alten Gruppe.
    public static void RudelTeilen(KartenZustand k)
    {
        List<ulong>? volle = null;
        foreach (var (gid, g) in k.Gruppen)
            if (g.Art < NPC_ARTEN && g.Anzahl >= TeilenAbFuer(k, gid, g.Art)) (volle ??= new()).Add(gid);
        if (volle == null) return;

        var mitglieder = new Dictionary<ulong, List<int>>();
        foreach (var gid in volle) mitglieder[gid] = new List<int>();
        for (int i = 0; i < k.Npcs.Length; i++)
            if (!k.Tot[i] && mitglieder.TryGetValue(k.Zustand[i].GruppeId, out var liste)) liste.Add(i);

        var v = Verhalten(k);
        foreach (var gid in volle)
        {
            var liste = mitglieder[gid];
            liste.RemoveAll(j => k.Npcs[j].NpcId == gid); // der Gründer bleibt bei seiner Gruppe
            liste.Sort((a, b) => k.Zustand[b].GeburtUs.CompareTo(k.Zustand[a].GeburtUs)); // jüngste zuerst
            int gehen = (liste.Count + 1) / 2;
            if (gehen < 1 || gehen > liste.Count) continue;
            v.Teilungen[k.Npcs[liste[0]].Art]++;

            // Entdecker ab Stufe 5 (neues Land): er geht mit und führt die neue Familie - sie verlässt die Herrschaft
            // und zieht erst umher (NeuesLandZiehen). Ist er selbst der Gründer, bleibt er (die Familie trägt seine Id).
            int entdecker = liste.FindIndex(j => Faehig(k, j, FAEHIG_NEUES_LAND));
            if (entdecker >= 0)
            {
                int e = liste[entdecker];
                liste.RemoveAt(entdecker);
                ulong fuehrer = k.Npcs[e].NpcId;
                GruppeWechseln(k, e, fuehrer);
                for (int t = 0; t < gehen - 1 && t < liste.Count; t++) GruppeWechseln(k, liste[t], fuehrer);
                NeuesLandBeginnen(k, e, fuehrer);
                continue;
            }

            ulong neu = k.Npcs[liste[gehen - 1]].NpcId; // ältestes der Gehenden
            for (int t = 0; t < gehen; t++) GruppeWechseln(k, liste[t], neu);
            if (k.LehenVon.TryGetValue(gid, out ulong herr)) LehenSetzen(k, neu, herr); // die neue Familie bleibt in der Herrschaft
        }
    }

    // Gruppenbildung: Herdentiere (GruppeMax > 1) ohne Gruppe oder in einer Gruppe
    // unter GruppeMin schließen sich der größten Gruppe ihrer Art in Sichtweite an, die mit ihnen
    // noch unter TeilenAb bleibt; zwei Einzelgänger gründen zusammen eine. So werden aus versprengten
    // Überlebenden und einzeln (Editor) gesetzten Tieren wieder Rudel/Herden - mit Zusammenhalt,
    // gemeinsamem Alarm und geteilter Beute.
    public static void GruppenBilden(KartenZustand k, ulong tick)
    {
        var v = Verhalten(k);
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i] || !ImTakt(k.Npcs[i].NpcId, tick, GRUPPEN_TAKT)) continue;
            var n = k.Npcs[i];
            if (n.Art >= NPC_ARTEN) continue;
            var p = NPC_VERHALTEN[n.Art];
            if (p.GruppeMax <= 1) continue;
            if (IstRebell(k, i) || IstRegent(k, i)) continue; // tritt keiner fremden Familie bei (andere dürfen ihm beitreten)
            int eigene = GruppenGroesse(k, i);
            if (eigene >= Math.Max((int)p.GruppeMin, 2)) continue;

            ulong eigeneGid = k.Zustand[i].GruppeId;
            int bester = -1, besteGroesse = 0, besteDistanz = int.MaxValue;
            foreach (int j in k.Raster.Umgebung(n.PosX, n.PosY, p.Wahrnehmungsradius))
            {
                if (j == i || k.Tot[j]) continue;
                var o = k.Npcs[j];
                if (o.Art != n.Art) continue;
                if (eigeneGid != 0 && k.Zustand[j].GruppeId == eigeneGid) continue;
                int d = Cheb(o.PosX, o.PosY, n.PosX, n.PosY);
                if (d > p.Wahrnehmungsradius) continue;
                int groesse = GruppenGroesse(k, j);
                if (groesse < eigene || groesse + 1 >= p.TeilenAb) continue; // nur zur größeren, keine Teilung auslösen
                if (groesse > besteGroesse || (groesse == besteGroesse && d < besteDistanz))
                {
                    bester = j; besteGroesse = groesse; besteDistanz = d;
                }
            }
            if (bester < 0) continue;

            ulong ziel = k.Zustand[bester].GruppeId;
            if (ziel == 0 || !k.Gruppen.ContainsKey(ziel))
            {
                ziel = k.Npcs[bester].NpcId; // Einzelgänger: wird Gründer
                GruppeWechseln(k, bester, ziel);
            }
            GruppeWechseln(k, i, ziel);
            v.Beitritte[n.Art]++;
        }
    }

    public static int GruppenGroesse(KartenZustand k, int i)
    {
        ulong gid = k.Zustand[i].GruppeId;
        return gid != 0 && k.Gruppen.TryGetValue(gid, out var g) ? g.Anzahl : 1;
    }

    // Verschiebt NPC i in die Gruppe neu und hält die Gruppensummen des Ticks aktuell.
    public static void GruppeWechseln(KartenZustand k, int i, ulong neu)
    {
        var n = k.Npcs[i];
        ref var z = ref k.Zustand[i];
        if (z.GruppeId == neu) return;
        if (z.GruppeId != 0 && k.Gruppen.TryGetValue(z.GruppeId, out var alt))
        {
            alt.Anzahl--; alt.SummeX -= n.PosX; alt.SummeY -= n.PosY;
            if (alt.Anzahl <= 0) k.Gruppen.Remove(z.GruppeId);
        }
        z.GruppeId = neu;
        k.ZustandGeaendert[i] = true;
        if (!k.Gruppen.TryGetValue(neu, out var g)) k.Gruppen[neu] = g = new Gruppe { Art = n.Art };
        g.Anzahl++; g.SummeX += n.PosX; g.SummeY += n.PosY;
    }
}
