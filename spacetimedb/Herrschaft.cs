using SpacetimeDB;
using System;
using System.Collections.Generic;

// Herrschaft (seit 12.12.2026): eine Ebene über der Familie. Gleiche partielle Klasse wie Lib.cs/Npcs.cs.
// Festgelegt mit dem Nutzer, siehe CHARAKTERZUEGE.md ("Der Herrscher"):
//   - Ein regierender Herrscher (Charakterzug Herrscher ab Stufe 1, Oberhaupt seiner Familie, nicht selbst
//     beherrscht) fordert die Oberhäupter anderer Familien heraus - echter Kampf, die Familie wehrt sich über
//     ihren Alarm. Fällt das Oberhaupt durch ihn oder seine Leute, gehört die Familie zu seiner Herrschaft; war
//     das Oberhaupt selbst Herrscher, geht dessen ganze Herrschaft über. Ein Jedermann als Oberhaupt fügt sich
//     ohne Kampf ein.
//   - Reichweite: Familien, deren Langhaus höchstens HERRSCHAFT_REICHWEITE von irgendeinem Langhaus seiner
//     Herrschaft entfernt ist - sie wächst mit jeder annektierten Familie.
//   - Für die Familien der Herrschaft: sie verteidigen einander (HerrschaftsAlarm), neue Familien siedeln beim
//     Langhaus des Herrschers und dürfen dichter bauen (5/3/2 Felder ab Herrscher-Stufe 1/5/10), ab Stufe 3 teilen
//     sie sich erst bei 10 Mitgliedern, und jeder Sammler zahlt Qi-Tribut an den Herrscher.
//   - Nachfolge: stirbt der Herrscher, übernimmt das Mitglied der Herrschaft mit der höchsten Stufe (auch ohne
//     Herrscher-Zug, fordert dann aber nicht heraus); gibt es niemanden, zerfällt die Herrschaft.
// Die Halle (Stufe 10) kommt mit dem Gebäudesystem.
public static partial class Module
{
    // ---------------------------------------------------------------- Konstanten

    private const int    HERRSCHAFT_REICHWEITE   = 18;  // Felder um jedes Langhaus der Herrschaft (3 × Langhaus-Abstand)
    private const long   HERAUSFORDERUNG_S       = 120; // so lange verfolgt er ein Oberhaupt, dann neu suchen
    private const long   HERAUSFORDERUNG_SUCHE_S = 30;  // höchstens so oft sucht ein Herrscher ein neues Ziel
    private const int    TRIBUT_TAKT             = 300; // Ticks (Spielsekunden) zwischen zwei Tributen eines Menschen
    private const double TRIBUT_ANTEIL           = 0.1; // Anteil seines Qi
    private const byte   HERRSCHAFT_TEILEN_AB    = 10;  // Familiengröße bis zur Teilung ...
    private const byte   GROSSE_FAMILIEN_STUFE   = 3;   // ... ab dieser Herrscher-Stufe

    // ---------------------------------------------------------------- Tabelle

    // Eine Zeile pro Familie (GruppeId), die zu einer Herrschaft gehört - auch die Familie des Herrschers selbst.
    // Herrschaft = alle Zeilen mit derselben HerrscherId. Public, damit der Editor Herrschaften zeigen kann.
    [SpacetimeDB.Table(Accessor = "Lehen", Public = true)]
    public partial struct Lehen
    {
        [PrimaryKey] public ulong GruppeId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public ulong HerrscherId; // NpcId des regierenden Herrschers
    }

    // ---------------------------------------------------------------- Modulspeicher

    // Laufende Herausforderung pro Herrscher (Oberhaupt, dessen Familie, gültig bis) und frühestens nächste Suche.
    // Nur Verhalten - nach einem Publish sucht er eben neu.
    private static readonly Dictionary<ulong, (ulong Kopf, ulong Familie, long BisUs)> HERAUSFORDERUNGEN = new();
    private static readonly Dictionary<ulong, long> HERAUSFORDERUNG_PAUSE = new();

    private sealed class HerrschaftsZaehler
    {
        public int Herausforderungen, Siege, Kampflos, Nachfolgen, Zerfallen;
        public ulong Tribut;
    }
    private static readonly Dictionary<uint, HerrschaftsZaehler> HERRSCHAFTS_ZAEHLER = new();

    private static HerrschaftsZaehler HerrZaehler(uint mapId)
    {
        if (!HERRSCHAFTS_ZAEHLER.TryGetValue(mapId, out var z)) HERRSCHAFTS_ZAEHLER[mapId] = z = new HerrschaftsZaehler();
        return z;
    }

    private static void HerrschaftVergessen(ulong npcId)
    {
        HERAUSFORDERUNGEN.Remove(npcId);
        HERAUSFORDERUNG_PAUSE.Remove(npcId);
    }

    // ---------------------------------------------------------------- Laden / Speichern (NpcTick)

    // Ende von KultivierungLaden (nur Karten mit Menschen): Lehen der Karte, Oberhaupt jeder Familie, neue
    // Herrschaften freier Familien mit einem Herrscher an der Spitze, laufende Herausforderungen.
    private static void HerrschaftLaden(ReducerContext ctx, KartenZustand k)
    {
        foreach (var l in ctx.Db.Lehen.MapId.Filter(k.MapId)) k.LehenVon[l.GruppeId] = l.HerrscherId;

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

        foreach (var (herr, h) in HERAUSFORDERUNGEN)
            if (k.IndexVonId.ContainsKey(herr)) k.Herausgefordert[h.Kopf] = herr;
    }

    private static void LehenSetzen(KartenZustand k, ulong gid, ulong herr)
    {
        k.LehenVon[gid] = herr;
        k.LehenGeaendert.Add(gid);
        k.LehenGeloescht.Remove(gid);
    }

    private static void LehenEntfernen(KartenZustand k, ulong gid)
    {
        k.LehenVon.Remove(gid);
        k.LehenGeaendert.Remove(gid);
        k.LehenGeloescht.Add(gid);
    }

    // Aus ZustandSpeichern.
    private static void HerrschaftSpeichern(ReducerContext ctx, KartenZustand k)
    {
        foreach (var gid in k.LehenGeloescht) ctx.Db.Lehen.GruppeId.Delete(gid);
        foreach (var gid in k.LehenGeaendert)
        {
            if (!k.LehenVon.TryGetValue(gid, out ulong herr)) continue;
            var zeile = new Lehen { GruppeId = gid, MapId = k.MapId, HerrscherId = herr };
            if (ctx.Db.Lehen.GruppeId.Find(gid) != null) ctx.Db.Lehen.GruppeId.Update(zeile);
            else EinfuegenGeprueft("Lehen", gid, () => ctx.Db.Lehen.Insert(zeile));
        }
    }

    // Außerhalb des Ticks (KarteLeerenIntern): alle Lehen der Karte entfernen.
    private static void LehenAufloesen(ReducerContext ctx, uint mapId)
    {
        var lehen = new List<ulong>();
        foreach (var l in ctx.Db.Lehen.MapId.Filter(mapId)) lehen.Add(l.GruppeId);
        foreach (var gid in lehen) ctx.Db.Lehen.GruppeId.Delete(gid);
    }

    // ---------------------------------------------------------------- Abfragen

    // Herrscher (NpcId) der Herrschaft, zu der die Familie von NPC i gehört; 0 = frei.
    private static ulong HerrscherVon(KartenZustand k, int i)
    {
        ulong gid = k.Zustand[i].GruppeId;
        return gid != 0 && k.LehenVon.Count > 0 && k.LehenVon.TryGetValue(gid, out ulong herr) ? herr : 0;
    }

    private static bool IstRegent(KartenZustand k, int i) => HerrscherVon(k, i) == k.Npcs[i].NpcId;

    private static byte HerrscherStufe(KartenZustand k, ulong herr) =>
        Lebt(k, herr) && k.Qi.TryGetValue(herr, out var q) ? q.Stufe : (byte)0;

    // Teilungsgrenze einer Familie: größer in Herrschaften ab Herrscher-Stufe GROSSE_FAMILIEN_STUFE.
    private static int TeilenAbFuer(KartenZustand k, ulong gid, byte art)
    {
        int normal = NPC_VERHALTEN[art].TeilenAb;
        if (art != (byte)NpcArt.Mensch || k.LehenVon.Count == 0 || !k.LehenVon.TryGetValue(gid, out ulong herr)) return normal;
        return HerrscherStufe(k, herr) >= GROSSE_FAMILIEN_STUFE ? Math.Max(normal, HERRSCHAFT_TEILEN_AB) : normal;
    }

    // Bauplatzsuche einer Familie in einer Herrschaft: dichter bauen (nach der Stufe des Herrschers) und um das
    // Langhaus des Herrschers herum suchen statt um die eigene Position (zx/zy = Mittelpunkt der Suche).
    private static void HerrschaftsBauplatz(KartenZustand k, ulong gid, ref NpcVerhalten p, ref int zx, ref int zy)
    {
        if (k.LehenVon.Count == 0 || !k.LehenVon.TryGetValue(gid, out ulong herr)) return;
        byte stufe = HerrscherStufe(k, herr);
        int abstand = stufe >= 10 ? 2 : stufe >= 5 ? 3 : stufe >= 1 ? 5 : p.BauAbstand;
        p.BauAbstand = Math.Min(p.BauAbstand, abstand);
        if (!k.IndexVonId.TryGetValue(herr, out int hi) || k.Tot[hi]) return;
        ulong herrGid = k.Zustand[hi].GruppeId;
        if (herrGid != gid && k.Baue.TryGetValue(herrGid, out var bau)) { zx = bau.X; zy = bau.Y; }
    }

    // ---------------------------------------------------------------- Verhalten (aus NpcHandeln)

    // Verteidigen einander: ohne eigenen Alarm übernimmt ein Mitglied der Herrschaft den Feind eines angegriffenen
    // Mitglieds in ALARM_RADIUS (wie HeldenAlarm, nur innerhalb der Herrschaft, nie gegen die eigenen Leute).
    private static Ziel HerrschaftsAlarm(KartenZustand k, int i, long jetzt)
    {
        var keins = new Ziel { NpcIndex = -1, SpielerIndex = -1 };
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
    private static bool Herausfordern(ReducerContext ctx, KartenZustand k, int i, bool hungrig, long jetzt)
    {
        if (hungrig || !Faehig(k, i, FAEHIG_HERRSCHT) || !IstRegent(k, i)) return false;
        var n = k.Npcs[i];
        ulong id = n.NpcId;

        int kopf = -1;
        ulong familie = 0;
        if (HERAUSFORDERUNGEN.TryGetValue(id, out var h) && h.BisUs > jetzt
            && k.IndexVonId.TryGetValue(h.Kopf, out int hk) && !k.Tot[hk]
            && k.Oberhaupt.TryGetValue(h.Familie, out int ok) && ok == hk
            && (!k.LehenVon.TryGetValue(h.Familie, out ulong hr) || hr != id))
        {
            kopf = hk;
            familie = h.Familie;
        }
        else
        {
            if (HERAUSFORDERUNGEN.Remove(id, out var alt)) k.Herausgefordert.Remove(alt.Kopf);
            if (HERAUSFORDERUNG_PAUSE.TryGetValue(id, out long bis) && bis > jetzt) return false;
            HERAUSFORDERUNG_PAUSE[id] = jetzt + HERAUSFORDERUNG_SUCHE_S * US_PRO_S;
            if (!ZielFamilieSuchen(k, i, out kopf, out familie)) return false;
            ulong kopfId = k.Npcs[kopf].NpcId;
            HERAUSFORDERUNGEN[id] = (kopfId, familie, jetzt + HERAUSFORDERUNG_S * US_PRO_S);
            k.Herausgefordert[kopfId] = id;
            HerrZaehler(k.MapId).Herausforderungen++;
        }

        k.Aktionen[i] = (byte)Aktion.Herausfordern;
        var ko = k.Npcs[kopf];
        bool passtSichAn = Faehig(k, kopf, FAEHIG_PASST_SICH_AN); // Jedermann: fügt sich ohne Kampf ein
        if (Cheb(n.PosX, n.PosY, ko.PosX, ko.PosY) > NPC_ANGRIFF_REICHWEITE)
            Laufen(ctx, k, i, ko.PosX, ko.PosY, weg: false, sprint: true, jetzt);
        var jetztN = k.Npcs[i];
        if (passtSichAn)
        {
            if (Cheb(jetztN.PosX, jetztN.PosY, ko.PosX, ko.PosY) <= NPC_ANGRIFF_REICHWEITE)
                Annektieren(k, id, familie, kopf, kampflos: true);
            return true;
        }
        ZielAngreifenWennNah(ctx, k, i, new Ziel { Gefunden = true, X = ko.PosX, Y = ko.PosY, NpcIndex = kopf, SpielerIndex = -1 }, jetzt);
        return true;
    }

    // Nächstes Oberhaupt (zum Herrscher) einer fremden Familie, deren Langhaus in Reichweite eines Langhauses
    // seiner Herrschaft liegt. Ohne eigenes Langhaus zählt seine Position.
    private static bool ZielFamilieSuchen(KartenZustand k, int i, out int kopf, out ulong familie)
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
    private static void HerausforderungEntschieden(KartenZustand k, int angreifer, int opfer)
    {
        if (k.Herausgefordert.Count == 0) return;
        ulong opferId = k.Npcs[opfer].NpcId;
        if (!k.Herausgefordert.TryGetValue(opferId, out ulong herr)) return;
        if (!HERAUSFORDERUNGEN.TryGetValue(herr, out var h) || h.Kopf != opferId) return;
        if (HerrscherVon(k, angreifer) != herr) return;
        Annektieren(k, herr, h.Familie, opfer, kampflos: false);
    }

    // Familie (bzw. die ganze Herrschaft ihres Oberhaupts, wenn es selbst Herrscher war) geht an herr über; danach
    // Frieden innerhalb der Herrschaft.
    private static void Annektieren(KartenZustand k, ulong herr, ulong familie, int kopf, bool kampflos)
    {
        ulong kopfId = k.Npcs[kopf].NpcId;
        int familien = 1;
        if (k.LehenVon.TryGetValue(familie, out ulong alt) && alt == kopfId && alt != herr)
        {
            var uebernommen = new List<ulong>();
            foreach (var (gid, r) in k.LehenVon) if (r == alt) uebernommen.Add(gid);
            foreach (var gid in uebernommen) LehenSetzen(k, gid, herr);
            familien = uebernommen.Count;
            HERAUSFORDERUNGEN.Remove(alt);
        }
        else LehenSetzen(k, familie, herr);
        HERAUSFORDERUNGEN.Remove(herr);
        k.Herausgefordert.Remove(kopfId);
        var z = HerrZaehler(k.MapId);
        if (kampflos) z.Kampflos++; else z.Siege++;
        HerrschaftsFrieden(k, herr);
        Log.Info($"Karte {k.MapId}: Herrscher #{herr} {(kampflos ? "nimmt" : "erobert")} Familie #{familie} " +
                 $"(Oberhaupt #{kopfId}{(familien > 1 ? $", mit seiner ganzen Herrschaft: {familien} Familien" : "")}).");
    }

    // Nach einer Annexion: Alarme gegen Mitglieder der eigenen Herrschaft enden (sonst kämpften die neuen Familien
    // noch ALARM_S lang weiter gegen ihren Herrscher).
    private static void HerrschaftsFrieden(KartenZustand k, ulong herr)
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
    private static void HerrschaftTribut(ReducerContext ctx, KartenZustand k, ulong tick)
    {
        if (k.LehenVon.Count == 0) return;
        var z = HerrZaehler(k.MapId);
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i] || k.Npcs[i].Art != (byte)NpcArt.Mensch || !ImTakt(k.Npcs[i].NpcId, tick, TRIBUT_TAKT)) continue;
            ulong herr = HerrscherVon(k, i), id = k.Npcs[i].NpcId;
            if (herr == 0 || herr == id || !Lebt(k, herr)) continue;
            if (!k.Qi.TryGetValue(id, out var q) || !KannSammeln(q) || q.Qi == 0) continue;
            if (!k.Qi.TryGetValue(herr, out var hq) || hq.Qi >= hq.QiMaximum) continue;
            ulong menge = Math.Min((ulong)(q.Qi * TRIBUT_ANTEIL), hq.QiMaximum - hq.Qi);
            if (menge == 0) continue;
            q.Qi -= menge;
            QiSchreiben(k, q);
            hq.Qi += menge;
            QiSchreiben(k, hq);
            z.Tribut += menge;
            if (hq.Qi >= hq.QiMaximum) NpcDurchbruch(ctx, k, herr);
        }
    }

    // Ende von OekoKarte: Familien ohne lebendes Mitglied fallen aus ihrer Herrschaft; ist ein Herrscher tot,
    // übernimmt das Mitglied der Herrschaft mit der höchsten Stufe (bei Gleichstand das älteste), sonst zerfällt sie.
    private static void HerrschaftPflegen(KartenZustand k)
    {
        if (k.LehenVon.Count == 0) return;
        List<ulong>? leer = null;
        foreach (var gid in k.LehenVon.Keys) if (!k.Gruppen.ContainsKey(gid)) (leer ??= new()).Add(gid);
        if (leer != null) foreach (var gid in leer) LehenEntfernen(k, gid);

        var tote = new HashSet<ulong>();
        foreach (var herr in k.LehenVon.Values) if (!Lebt(k, herr)) tote.Add(herr);
        if (tote.Count == 0) return;
        var z = HerrZaehler(k.MapId);
        foreach (var herr in tote)
        {
            int beste = -1;
            int besteStufe = -1;
            long besteGeburt = long.MaxValue;
            for (int i = 0; i < k.Npcs.Length; i++)
            {
                if (k.Tot[i] || k.Npcs[i].Art != (byte)NpcArt.Mensch || HerrscherVon(k, i) != herr) continue;
                int stufe = k.Qi.TryGetValue(k.Npcs[i].NpcId, out var q) ? q.Stufe : 0;
                long geburt = k.Zustand[i].GeburtUs;
                if (stufe < besteStufe || (stufe == besteStufe && geburt >= besteGeburt)) continue;
                beste = i; besteStufe = stufe; besteGeburt = geburt;
            }
            var familien = new List<ulong>();
            foreach (var (gid, r) in k.LehenVon) if (r == herr) familien.Add(gid);
            if (beste < 0)
            {
                foreach (var gid in familien) LehenEntfernen(k, gid);
                z.Zerfallen++;
                Log.Info($"Karte {k.MapId}: Herrschaft von #{herr} zerfällt ({familien.Count} Familien werden frei).");
                continue;
            }
            ulong nachfolger = k.Npcs[beste].NpcId;
            foreach (var gid in familien) LehenSetzen(k, gid, nachfolger);
            z.Nachfolgen++;
            Log.Info($"Karte {k.MapId}: #{nachfolger} (Stufe {besteStufe}) folgt Herrscher #{herr} nach ({familien.Count} Familien).");
        }
    }

    // Einmal pro Spielminute (VerlaufSchreiben).
    private static void HerrschaftLoggen(KartenZustand k)
    {
        var z = HerrZaehler(k.MapId);
        if (k.LehenVon.Count == 0 && z.Herausforderungen == 0 && z.Nachfolgen == 0 && z.Zerfallen == 0) return;
        var groesse = new Dictionary<ulong, int>();
        foreach (var herr in k.LehenVon.Values) groesse[herr] = groesse.TryGetValue(herr, out int g) ? g + 1 : 1;
        int groesste = 0, mehrere = 0;
        foreach (var g in groesse.Values) { groesste = Math.Max(groesste, g); if (g > 1) mehrere++; }
        Log.Info($"Herrschaft Karte {k.MapId}: herrschaften {groesse.Count} (davon {mehrere} mit mehreren Familien), " +
                 $"familien {k.LehenVon.Count}, groesste {groesste}, herausforderungen {z.Herausforderungen}, siege {z.Siege}, " +
                 $"kampflos {z.Kampflos}, nachfolgen {z.Nachfolgen}, zerfallen {z.Zerfallen}, tribut {z.Tribut} seit letztem Log");
        HERRSCHAFTS_ZAEHLER[k.MapId] = new HerrschaftsZaehler();
    }
}
