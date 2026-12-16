namespace Xianxia.Simulation;

// Herrschaft (seit 12.12.2026): eine Ebene über der Familie. Festgelegt mit dem Nutzer, siehe
// CHARAKTERZUEGE.md ("Der Herrscher"):
//   - Ein regierender Herrscher (Charakterzug Herrscher ab Stufe 1, Oberhaupt seiner Familie, nicht selbst
//     beherrscht) fordert die Oberhäupter anderer Familien heraus - echter Kampf, die Familie wehrt sich über
//     ihren Alarm. Fällt das Oberhaupt durch ihn oder seine Leute, gehört die Familie zu seiner Herrschaft; war
//     das Oberhaupt selbst Herrscher, geht dessen ganze Herrschaft über. Ein Jedermann als Oberhaupt fügt sich
//     ohne Kampf ein. Die eigene Familie des Herrschers kämpft mit (HerausforderungFolgen, seit 15.12.2026).
//   - Reichweite: Familien, deren Langhaus höchstens HERRSCHAFT_REICHWEITE von irgendeinem Langhaus seiner
//     Herrschaft entfernt ist - sie wächst mit jeder annektierten Familie.
//   - Für die Familien der Herrschaft: sie verteidigen einander (HerrschaftsAlarm), neue Familien siedeln bei
//     einem zufälligen Langhaus der Herrschaft und dürfen dichter bauen (5/3/2 Felder ab Herrscher-Stufe 1/5/10), ab Stufe 3 teilen
//     sie sich erst bei 10 Mitgliedern, und jeder Sammler zahlt Qi-Tribut an den Herrscher.
//   - Nachfolge: stirbt der Herrscher, übernimmt ein Mitglied der Herrschaft mit Herrscher-Zug (das mit der höchsten
//     Stufe), sonst das Mitglied mit der höchsten Stufe (fordert dann aber nicht heraus); gibt es niemanden,
//     zerfällt die Herrschaft. Der Vorrang des Zugs seit 13.12.2026: sonst regierten nach einer Generation fast
//     nur noch Nachfolger ohne Zug, und die Eroberung schlief ein (1 von 161 Herrschern mit Zug).
// Die Lehen (Familie -> Herrscher) lädt und speichert das Modul (Tabelle Lehen); hier nur k.LehenVon und die
// Änderungslisten k.LehenGeaendert/k.LehenGeloescht. Die Halle (Stufe 10) kommt mit dem Gebäudesystem.
public static class Herrschaft
{
    // ---------------------------------------------------------------- Konstanten

    public const int    HERRSCHAFT_REICHWEITE   = 18;  // Felder um jedes Langhaus der Herrschaft (3 × Langhaus-Abstand)
    public const long   HERAUSFORDERUNG_S       = 120; // so lange verfolgt er ein Oberhaupt, dann neu suchen
    public const long   HERAUSFORDERUNG_SUCHE_S = 30;  // höchstens so oft sucht ein Herrscher ein neues Ziel
    public const int    TRIBUT_TAKT             = 300; // Ticks (Spielsekunden) zwischen zwei Tributen eines Menschen
    public const double TRIBUT_ANTEIL           = 0.1; // Anteil seines Qi
    public const byte   HERRSCHAFT_TEILEN_AB    = 10;  // Familiengröße bis zur Teilung ...
    public const byte   GROSSE_FAMILIEN_STUFE   = 3;   // ... ab dieser Herrscher-Stufe
    public const int    GEFOLGE_RADIUS          = 12;  // so nah am Herrscher muss ein Familienmitglied sein, um mitzukämpfen

    // ---------------------------------------------------------------- Aufbau pro Tick

    // Ende von Kultivierung.Aufbereiten (nur Karten mit Menschen, k.LehenVon hat das Modul geladen): Oberhaupt
    // jeder Familie, neue Herrschaften freier Familien mit einem Herrscher an der Spitze, laufende Herausforderungen.
    public static void HerrschaftAufbauen(KartenZustand k)
    {
        // Oberhaupt: der regierende Herrscher, sonst ein Mensch mit Herrscher-Zug ("führt seine Familie"), sonst der
        // Gründer, sonst die höchste Stufe; bei Gleichstand der Älteste.
        var rang = new Dictionary<ulong, (int Klasse, int Stufe, long Geburt)>();
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i] || k.Npcs[i].Art != (byte)NpcArt.Mensch) continue;
            ulong gid = k.Zustand[i].GruppeId;
            if (gid == 0) continue;
            ulong id = k.Npcs[i].NpcId;
            int klasse = k.LehenVon.TryGetValue(gid, out ulong r) && r == id ? 3
                       : Faehig(k, i, FAEHIG_HERRSCHT) ? 2
                       : gid == id ? 1 : 0;
            int stufe = k.Qi.TryGetValue(id, out var q) ? q.Stufe : 0;
            long geburt = k.Zustand[i].GeburtUs;
            if (rang.TryGetValue(gid, out var b) && (b.Klasse > klasse || (b.Klasse == klasse
                && (b.Stufe > stufe || (b.Stufe == stufe && b.Geburt <= geburt))))) continue;
            rang[gid] = (klasse, stufe, geburt);
            k.Oberhaupt[gid] = i;
        }

        // Freie Familie mit einem Herrscher an der Spitze: sie ist eine (noch kleine) Herrschaft.
        foreach (var (gid, kopf) in k.Oberhaupt)
            if (!k.LehenVon.ContainsKey(gid) && Faehig(k, kopf, FAEHIG_HERRSCHT)) LehenSetzen(k, gid, k.Npcs[kopf].NpcId);

        foreach (var (herr, h) in k.Sp.Herausforderungen)
            if (k.IndexVonId.ContainsKey(herr)) k.Herausgefordert[h.Kopf] = herr;
    }

    public static void LehenSetzen(KartenZustand k, ulong gid, ulong herr)
    {
        k.LehenVon[gid] = herr;
        k.LehenGeaendert.Add(gid);
        k.LehenGeloescht.Remove(gid);
    }

    public static void LehenEntfernen(KartenZustand k, ulong gid)
    {
        k.LehenVon.Remove(gid);
        k.LehenGeaendert.Remove(gid);
        k.LehenGeloescht.Add(gid);
    }

    // ---------------------------------------------------------------- Abfragen

    // Herrscher (NpcId) der Herrschaft, zu der die Familie von NPC i gehört; 0 = frei.
    public static ulong HerrscherVon(KartenZustand k, int i)
    {
        ulong gid = k.Zustand[i].GruppeId;
        return gid != 0 && k.LehenVon.Count > 0 && k.LehenVon.TryGetValue(gid, out ulong herr) ? herr : 0;
    }

    public static bool IstRegent(KartenZustand k, int i) => HerrscherVon(k, i) == k.Npcs[i].NpcId;

    public static byte HerrscherStufe(KartenZustand k, ulong herr) =>
        k.Lebt(herr) && k.Qi.TryGetValue(herr, out var q) ? q.Stufe : (byte)0;

    // Teilungsgrenze einer Familie: größer in Herrschaften ab Herrscher-Stufe GROSSE_FAMILIEN_STUFE.
    public static int TeilenAbFuer(KartenZustand k, ulong gid, byte art)
    {
        int normal = NPC_VERHALTEN[art].TeilenAb;
        if (art != (byte)NpcArt.Mensch || k.LehenVon.Count == 0 || !k.LehenVon.TryGetValue(gid, out ulong herr)) return normal;
        return HerrscherStufe(k, herr) >= GROSSE_FAMILIEN_STUFE ? Math.Max(normal, HERRSCHAFT_TEILEN_AB) : normal;
    }

    // Bauplatzsuche einer Familie in einer Herrschaft: dichter bauen, nach der Stufe des Herrschers.
    public static void HerrschaftsAbstand(KartenZustand k, ulong gid, ref NpcVerhalten p)
    {
        if (k.LehenVon.Count == 0 || !k.LehenVon.TryGetValue(gid, out ulong herr)) return;
        byte stufe = HerrscherStufe(k, herr);
        int abstand = stufe >= 10 ? 2 : stufe >= 5 ? 3 : stufe >= 1 ? 5 : p.BauAbstand;
        p.BauAbstand = Math.Min(p.BauAbstand, abstand);
    }

    // Mittelpunkt einer neuen Bauplatzsuche (zx/zy, sonst die eigene Position): ein zufälliges Langhaus der
    // Herrschaft. Bis 13.12.2026 immer das des Herrschers - dann war der Suchkreis (16 Felder) bald voll, Familien
    // blieben ohne Langhaus und Nachwuchs, und die Gebiete wuchsen nur nach innen (Karte 2: bei 69 von 144
    // Herrschaften kein freier Platz mehr im Kreis, obwohl weiter außen noch Gras frei war). So siedeln sie auch an
    // den Rändern, und die Herrschaft wächst mit. Nur bei einer neuen Suche aufrufen (nicht jeden Tick).
    public static void HerrschaftsSuchmitte(KartenZustand k, ulong gid, ref int zx, ref int zy)
    {
        if (k.LehenVon.Count == 0 || !k.LehenVon.TryGetValue(gid, out ulong herr)) return;
        var haeuser = HerrschaftsHaeuserVon(k, herr);
        if (haeuser == null || haeuser.Count == 0) return;
        var h = haeuser[k.Rng.Next(haeuser.Count)];
        zx = h.X; zy = h.Y;
    }

    // Langhäuser (linke Kachel) aller Familien einer Herrschaft, einmal pro Tick bei Bedarf gesammelt. null = keine.
    public static List<(short X, short Y)>? HerrschaftsHaeuserVon(KartenZustand k, ulong herr)
    {
        if (herr == 0 || k.LehenVon.Count == 0) return null;
        if (k.HerrschaftsHaeuser == null)
        {
            k.HerrschaftsHaeuser = new();
            foreach (var (familie, r) in k.LehenVon)
            {
                if (!k.Baue.TryGetValue(familie, out var bau)) continue;
                if (!k.HerrschaftsHaeuser.TryGetValue(r, out var liste)) k.HerrschaftsHaeuser[r] = liste = new();
                liste.Add((bau.X, bau.Y));
            }
        }
        return k.HerrschaftsHaeuser.TryGetValue(herr, out var haeuser) ? haeuser : null;
    }

    // ---------------------------------------------------------------- Verhalten (aus NpcHandeln)

    // Verteidigen einander: ohne eigenen Alarm übernimmt ein Mitglied der Herrschaft den Feind eines angegriffenen
    // Mitglieds in ALARM_RADIUS (wie HeldenAlarm, nur innerhalb der Herrschaft, nie gegen die eigenen Leute).
    public static Ziel HerrschaftsAlarm(KartenZustand k, int i, long jetzt)
    {
        var keins = Ziel.Keins;
        if (k.Angegriffen.Count == 0 || k.LehenVon.Count == 0) return keins;
        ulong herr = HerrscherVon(k, i);
        if (herr == 0) return keins;
        var n = k.Npcs[i];
        foreach (int j in k.Angegriffen)
        {
            if (j == i || k.Tot[j] || HerrscherVon(k, j) != herr) continue;
            if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > ALARM_RADIUS) continue;
            var ziel = AlarmZiel(k, j, jetzt);
            if (!ziel.Gefunden || ziel.NpcIndex == i) continue;
            if (ziel.NpcIndex >= 0 && HerrscherVon(k, ziel.NpcIndex) == herr) continue;
            return ziel;
        }
        return keins;
    }

    // Regierender Herrscher, satt: ein Oberhaupt in Reichweite herausfordern, hinlaufen und angreifen. true = Aktion.
    public static bool Herausfordern(KartenZustand k, int i, bool hungrig, long jetzt)
    {
        if (hungrig || !Faehig(k, i, FAEHIG_HERRSCHT) || !IstRegent(k, i)) return false;
        var n = k.Npcs[i];
        ulong id = n.NpcId;

        int kopf = -1;
        ulong familie = 0;
        if (k.Sp.Herausforderungen.TryGetValue(id, out var h) && h.BisUs > jetzt
            && k.IndexVonId.TryGetValue(h.Kopf, out int hk) && !k.Tot[hk]
            && k.Oberhaupt.TryGetValue(h.Familie, out int ok) && ok == hk
            && (!k.LehenVon.TryGetValue(h.Familie, out ulong hr) || hr != id))
        {
            kopf = hk;
            familie = h.Familie;
        }
        else
        {
            if (k.Sp.Herausforderungen.Remove(id, out var alt)) k.Herausgefordert.Remove(alt.Kopf);
            if (k.Sp.HerausforderungPause.TryGetValue(id, out long bis) && bis > jetzt) return false;
            k.Sp.HerausforderungPause[id] = jetzt + HERAUSFORDERUNG_SUCHE_S * US_PRO_S;
            if (!ZielFamilieSuchen(k, i, out kopf, out familie)) return false;
            ulong kopfId = k.Npcs[kopf].NpcId;
            k.Sp.Herausforderungen[id] = (kopfId, familie, jetzt + HERAUSFORDERUNG_S * US_PRO_S);
            k.Herausgefordert[kopfId] = id;
            HerrZaehler(k).Herausforderungen++;
        }

        k.Aktionen[i] = (byte)Aktion.Herausfordern;
        var ko = k.Npcs[kopf];
        bool passtSichAn = Faehig(k, kopf, FAEHIG_PASST_SICH_AN); // Jedermann: fügt sich ohne Kampf ein
        int reichweite = passtSichAn ? NPC_ANGRIFF_REICHWEITE : AngriffsReichweite(k, i); // Magier 5: aus der Ferne
        if (Cheb(n.PosX, n.PosY, ko.PosX, ko.PosY) > reichweite)
            Laufen(k, i, ko.PosX, ko.PosY, weg: false, sprint: true);
        var jetztN = k.Npcs[i];
        if (passtSichAn)
        {
            if (Cheb(jetztN.PosX, jetztN.PosY, ko.PosX, ko.PosY) <= NPC_ANGRIFF_REICHWEITE)
                Annektieren(k, id, familie, kopf, kampflos: true);
            return true;
        }
        ZielAngreifenWennNah(k, i, new Ziel { Gefunden = true, X = ko.PosX, Y = ko.PosY, NpcIndex = kopf, SpielerIndex = -1 }, jetzt);
        return true;
    }

    // Mitglied der eigenen Familie eines Herrschers, der gerade ein Oberhaupt herausfordert: läuft mit und greift das
    // Oberhaupt an (Nutzer, 15.12.2026 - vorher kämpfte der Herrscher allein gegen die ganze verteidigende Familie, und
    // seine Familie griff erst ein, wenn er selbst getroffen war, und dann gegen den Angreifer, nicht das Oberhaupt).
    // Nur satt, nur in GEFOLGE_RADIUS um den Herrscher und nur, solange er selbst satt ist und die Herausforderung
    // gilt; fällt das Oberhaupt durch ein Mitglied, ist die Familie annektiert (HerausforderungEntschieden). Vasallen-
    // familien kämpfen nicht mit (sie verteidigen nur, HerrschaftsAlarm). true = Aktion.
    public static bool HerausforderungFolgen(KartenZustand k, int i, bool hungrig, long jetzt)
    {
        if (hungrig || k.Sp.Herausforderungen.Count == 0 || k.LehenVon.Count == 0) return false;
        ulong gid = k.Zustand[i].GruppeId;
        if (gid == 0 || !k.LehenVon.TryGetValue(gid, out ulong herr) || herr == k.Npcs[i].NpcId) return false;
        if (!k.Sp.Herausforderungen.TryGetValue(herr, out var h) || h.BisUs <= jetzt) return false;
        if (!k.IndexVonId.TryGetValue(herr, out int ih) || k.Tot[ih] || k.Zustand[ih].GruppeId != gid) return false;
        if (IstHungrig(ProfilVon(k, ih), k.Zustand[ih], jetzt)) return false; // Herrscher isst gerade: Kampf ruht
        if (!k.IndexVonId.TryGetValue(h.Kopf, out int kopf) || k.Tot[kopf] || kopf == i) return false;
        if (!k.Oberhaupt.TryGetValue(h.Familie, out int ok) || ok != kopf) return false;
        if (k.LehenVon.TryGetValue(h.Familie, out ulong hr) && hr == herr) return false; // schon seine
        if (Faehig(k, kopf, FAEHIG_PASST_SICH_AN)) return false; // Jedermann fügt sich ohne Kampf
        if (ProfilVon(k, i).Schaden == 0) return false;
        var n = k.Npcs[i];
        var hn = k.Npcs[ih];
        if (Cheb(n.PosX, n.PosY, hn.PosX, hn.PosY) > GEFOLGE_RADIUS) return false;

        k.Aktionen[i] = (byte)Aktion.Herausfordern;
        var ko = k.Npcs[kopf];
        if (Cheb(n.PosX, n.PosY, ko.PosX, ko.PosY) > AngriffsReichweite(k, i))
            Laufen(k, i, ko.PosX, ko.PosY, weg: false, sprint: true);
        ZielAngreifenWennNah(k, i, new Ziel { Gefunden = true, X = ko.PosX, Y = ko.PosY, NpcIndex = kopf, SpielerIndex = -1 }, jetzt);
        return true;
    }

    // Nächstes Oberhaupt (zum Herrscher) einer fremden Familie, deren Langhaus in Reichweite eines Langhauses
    // seiner Herrschaft liegt. Ohne eigenes Langhaus zählt seine Position.
    public static bool ZielFamilieSuchen(KartenZustand k, int i, out int kopf, out ulong familie)
    {
        kopf = -1;
        familie = 0;
        var n = k.Npcs[i];
        ulong id = n.NpcId;
        var anker = new List<(int X, int Y)>();
        foreach (var (gid, bau) in k.Baue)
            if (bau.Art == (byte)NpcArt.Mensch && k.LehenVon.TryGetValue(gid, out ulong r) && r == id) anker.Add((bau.X, bau.Y));
        if (anker.Count == 0) anker.Add((n.PosX, n.PosY));

        int besteDistanz = int.MaxValue;
        foreach (var (gid, bau) in k.Baue)
        {
            if (bau.Art != (byte)NpcArt.Mensch) continue;
            if (k.LehenVon.TryGetValue(gid, out ulong r) && r == id) continue; // schon seine
            if (!k.Oberhaupt.TryGetValue(gid, out int h) || k.Tot[h] || h == i) continue;
            bool inReichweite = false;
            foreach (var a in anker)
                if (Cheb(a.X, a.Y, bau.X, bau.Y) <= HERRSCHAFT_REICHWEITE) { inReichweite = true; break; }
            if (!inReichweite) continue;
            int d = Cheb(n.PosX, n.PosY, k.Npcs[h].PosX, k.Npcs[h].PosY);
            if (d >= besteDistanz) continue;
            besteDistanz = d;
            kopf = h;
            familie = gid;
        }
        return kopf >= 0;
    }

    // Aus NpcGreiftNpcAn, nachdem opfer gestorben ist: war es ein herausgefordertes Oberhaupt und gehört der
    // Angreifer zur Herrschaft des Herausforderers, ist die Familie annektiert.
    public static void HerausforderungEntschieden(KartenZustand k, int angreifer, int opfer)
    {
        if (k.Herausgefordert.Count == 0) return;
        ulong opferId = k.Npcs[opfer].NpcId;
        if (!k.Herausgefordert.TryGetValue(opferId, out ulong herr)) return;
        if (!k.Sp.Herausforderungen.TryGetValue(herr, out var h) || h.Kopf != opferId) return;
        if (HerrscherVon(k, angreifer) != herr) return;
        Annektieren(k, herr, h.Familie, opfer, kampflos: false);
    }

    // Familie (bzw. die ganze Herrschaft ihres Oberhaupts, wenn es selbst Herrscher war) geht an herr über; danach
    // Frieden innerhalb der Herrschaft.
    public static void Annektieren(KartenZustand k, ulong herr, ulong familie, int kopf, bool kampflos)
    {
        ulong kopfId = k.Npcs[kopf].NpcId;
        int familien = 1;
        if (k.LehenVon.TryGetValue(familie, out ulong alt) && alt == kopfId && alt != herr)
        {
            var uebernommen = new List<ulong>();
            foreach (var (gid, r) in k.LehenVon) if (r == alt) uebernommen.Add(gid);
            foreach (var gid in uebernommen) LehenSetzen(k, gid, herr);
            familien = uebernommen.Count;
            k.Sp.Herausforderungen.Remove(alt);
        }
        else LehenSetzen(k, familie, herr);
        k.Sp.Herausforderungen.Remove(herr);
        k.Herausgefordert.Remove(kopfId);
        var z = HerrZaehler(k);
        if (kampflos) z.Kampflos++; else z.Siege++;
        HerrschaftsFrieden(k, herr);
        k.Sp.Log.Info($"Karte {k.MapId}: Herrscher #{herr} {(kampflos ? "nimmt" : "erobert")} Familie #{familie} " +
                 $"(Oberhaupt #{kopfId}{(familien > 1 ? $", mit seiner ganzen Herrschaft: {familien} Familien" : "")}).");
    }

    // Nach einer Annexion: Alarme gegen Mitglieder der eigenen Herrschaft enden (sonst kämpften die neuen Familien
    // noch ALARM_S lang weiter gegen ihren Herrscher).
    public static void HerrschaftsFrieden(KartenZustand k, ulong herr)
    {
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i] || HerrscherVon(k, i) != herr) continue;
            ref var z = ref k.Zustand[i];
            if (z.FeindNpcId != 0 && k.IndexVonId.TryGetValue(z.FeindNpcId, out int f) && HerrscherVon(k, f) == herr)
            {
                z.FeindNpcId = 0; z.FeindBisUs = 0;
                k.ZustandGeaendert[i] = true;
            }
            if (z.GruppeId != 0 && k.Gruppen.TryGetValue(z.GruppeId, out var g) && g.FeindNpcId != 0
                && k.IndexVonId.TryGetValue(g.FeindNpcId, out int gf) && HerrscherVon(k, gf) == herr)
                g.FeindBisUs = 0;
        }
    }

    // ---------------------------------------------------------------- Ökologie (aus OekoKarte)

    // Qi-Tribut: jeder Sammler einer Herrschaft gibt alle TRIBUT_TAKT Ticks TRIBUT_ANTEIL seines Qi an den Herrscher
    // (gestaffelt pro NPC, ohne Laufweg). Ist der Herrscher voll, versucht er den Durchbruch.
    public static void HerrschaftTribut(KartenZustand k, ulong tick)
    {
        if (k.LehenVon.Count == 0) return;
        var z = HerrZaehler(k);
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i] || k.Npcs[i].Art != (byte)NpcArt.Mensch || !ImTakt(k.Npcs[i].NpcId, tick, TRIBUT_TAKT)) continue;
            ulong herr = HerrscherVon(k, i), id = k.Npcs[i].NpcId;
            if (herr == 0 || herr == id || !k.Lebt(herr)) continue;
            if (!k.Qi.TryGetValue(id, out var q) || !KannSammeln(q) || q.Qi == 0) continue;
            if (!k.Qi.TryGetValue(herr, out var hq) || hq.Qi >= hq.QiMaximum) continue;
            ulong menge = Math.Min((ulong)(q.Qi * TRIBUT_ANTEIL), hq.QiMaximum - hq.Qi);
            if (menge == 0) continue;
            q.Qi -= menge;
            QiSchreiben(k, q);
            hq.Qi += menge;
            QiSchreiben(k, hq);
            z.Tribut += menge;
            if (hq.Qi >= hq.QiMaximum) NpcDurchbruch(k, herr);
        }
    }

    // Ende von OekoKarte: Familien ohne lebendes Mitglied fallen aus ihrer Herrschaft; ist ein Herrscher tot,
    // übernimmt ein Mitglied der Herrschaft mit Herrscher-Zug, sonst irgendeines - jeweils das mit der höchsten Stufe
    // (bei Gleichstand das älteste); ist niemand mehr da, zerfällt sie.
    public static void HerrschaftPflegen(KartenZustand k)
    {
        if (k.LehenVon.Count == 0) return;
        List<ulong>? leer = null;
        foreach (var gid in k.LehenVon.Keys) if (!k.Gruppen.ContainsKey(gid)) (leer ??= new()).Add(gid);
        if (leer != null) foreach (var gid in leer) LehenEntfernen(k, gid);

        var tote = new HashSet<ulong>();
        foreach (var herr in k.LehenVon.Values) if (!k.Lebt(herr)) tote.Add(herr);
        if (tote.Count == 0) return;
        var z = HerrZaehler(k);
        foreach (var herr in tote)
        {
            int beste = -1;
            bool besterHerrscht = false;
            int besteStufe = -1;
            long besteGeburt = long.MaxValue;
            for (int i = 0; i < k.Npcs.Length; i++)
            {
                if (k.Tot[i] || k.Npcs[i].Art != (byte)NpcArt.Mensch || HerrscherVon(k, i) != herr) continue;
                bool herrscht = Faehig(k, i, FAEHIG_HERRSCHT);
                int stufe = k.Qi.TryGetValue(k.Npcs[i].NpcId, out var q) ? q.Stufe : 0;
                long geburt = k.Zustand[i].GeburtUs;
                if (besterHerrscht && !herrscht) continue;
                if (herrscht == besterHerrscht
                    && (stufe < besteStufe || (stufe == besteStufe && geburt >= besteGeburt))) continue;
                beste = i; besterHerrscht = herrscht; besteStufe = stufe; besteGeburt = geburt;
            }
            var familien = new List<ulong>();
            foreach (var (gid, r) in k.LehenVon) if (r == herr) familien.Add(gid);
            if (beste < 0)
            {
                foreach (var gid in familien) LehenEntfernen(k, gid);
                z.Zerfallen++;
                k.Sp.Log.Info($"Karte {k.MapId}: Herrschaft von #{herr} zerfällt ({familien.Count} Familien werden frei).");
                continue;
            }
            ulong nachfolger = k.Npcs[beste].NpcId;
            foreach (var gid in familien) LehenSetzen(k, gid, nachfolger);
            z.Nachfolgen++;
            k.Sp.Log.Info($"Karte {k.MapId}: #{nachfolger} (Stufe {besteStufe}) folgt Herrscher #{herr} nach ({familien.Count} Familien).");
        }
    }

    // Einmal pro Spielminute (VerlaufSchreiben).
    public static void HerrschaftLoggen(KartenZustand k)
    {
        var z = HerrZaehler(k);
        if (k.LehenVon.Count == 0 && z.Herausforderungen == 0 && z.Nachfolgen == 0 && z.Zerfallen == 0) return;
        var groesse = new Dictionary<ulong, int>();
        foreach (var herr in k.LehenVon.Values) groesse[herr] = groesse.TryGetValue(herr, out int g) ? g + 1 : 1;
        int groesste = 0, mehrere = 0;
        foreach (var g in groesse.Values) { groesste = Math.Max(groesste, g); if (g > 1) mehrere++; }
        k.Sp.Log.Info($"Herrschaft Karte {k.MapId}: herrschaften {groesse.Count} (davon {mehrere} mit mehreren Familien), " +
                 $"familien {k.LehenVon.Count}, groesste {groesste}, herausforderungen {z.Herausforderungen}, siege {z.Siege}, " +
                 $"kampflos {z.Kampflos}, nachfolgen {z.Nachfolgen}, zerfallen {z.Zerfallen}, tribut {z.Tribut} seit letztem Log");
        k.Sp.HerrschaftsZaehler[k.MapId] = new HerrschaftsZaehler();
    }
}
