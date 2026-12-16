using Xianxia.Simulation;
using Xianxia.Tests.Hilfen;
using Xianxia.Welt;
using Xunit;
using static Xianxia.Welt.SimZeit;

namespace Xianxia.Tests.Simulation;

// Kultivierung, Charakterzüge und Herrschaft der Menschen.
public class MenschenSzenarien
{
    [Fact]
    public void Begabter_Mensch_meditiert_und_bekommt_Qi_in_Bloecken()
    {
        var t = new TestKarte();
        var m = t.Npc(NpcArt.Mensch, 128, 128);
        t.Kult(m, q => q with { QiBegabt = true, Begabung = 50 });
        var k = t.Ticken()!;
        Assert.Equal((byte)Aktion.Meditieren, k.Aktionen[k.IndexVonId[m]]);
        t.Ticken(29);
        // 0,1 Qi pro Tick bei Begabung 50 -> nach 30 Ticks 3 Qi, gutgeschrieben in ganzen Einheiten pro 10er-Block.
        Assert.InRange(t.Welt.Kultivierung[m].Qi, 2UL, 3UL);
    }

    [Fact]
    public void Spirit_Stones_beschleunigen_die_Meditation()
    {
        var t = new TestKarte();
        var a = t.Npc(NpcArt.Mensch, 100, 100);
        var b = t.Npc(NpcArt.Mensch, 150, 150);
        foreach (var id in new[] { a, b }) t.Kult(id, q => q with { QiBegabt = true, Begabung = 100 });
        t.Welt.Steine[Karte.Index(150, 150)] = 4; // +100 %
        t.Ticken(40);
        Assert.True(t.Welt.Kultivierung[b].Qi > t.Welt.Kultivierung[a].Qi);
    }

    [Fact]
    public void Ungewoehnlicher_Mensch_kann_nicht_meditieren()
    {
        var t = new TestKarte();
        var m = t.Npc(NpcArt.Mensch, 128, 128);
        t.Kult(m, q => q with { QiBegabt = false });
        t.Ticken(30);
        Assert.Equal(0UL, t.Welt.Kultivierung[m].Qi);
    }

    [Fact]
    public void Sammler_spendet_Qi_an_einen_Nicht_Sammler()
    {
        var t = new TestKarte();
        var spender = t.Npc(NpcArt.Mensch, 128, 128);
        var empfaenger = t.Npc(NpcArt.Mensch, 129, 128);
        t.Kult(spender, q => q with { QiBegabt = true, Qi = 60 });
        t.Kult(empfaenger, q => q with { QiBegabt = false, Qi = 0 });
        var k = t.Ticken()!;
        Assert.Equal((byte)Aktion.QiSpenden, k.Aktionen[k.IndexVonId[spender]]);
        Assert.Equal(40UL, t.Welt.Kultivierung[spender].Qi);
        Assert.Equal(20UL, t.Welt.Kultivierung[empfaenger].Qi);
        // Danach wartet der Spender SPENDE_ABSTAND_S.
        t.Ticken();
        Assert.Equal(20UL, t.Welt.Kultivierung[empfaenger].Qi);
    }

    [Fact]
    public void Volles_Qi_loest_den_Durchbruch_aus()
    {
        for (int seed = 1; seed <= 6; seed++)
        {
            var t = new TestKarte(seed: seed);
            var m = t.Npc(NpcArt.Mensch, 128, 128);
            t.Kult(m, q => q with { QiBegabt = true, Qi = q.QiMaximum });
            t.Ticken();
            var q = t.Welt.Kultivierung[m];
            if (q.Stufe == 1)
            {
                // Erwacht: Charakterzug, neues Maximum, Qi von vorn.
                Assert.InRange(q.Charakterzug, 1, Charakterzuege.CHARAKTERZUEGE);
                Assert.Equal(Kultivierung.QiMaximumFuerStufe(1), q.QiMaximum);
                Assert.Equal(0UL, q.Qi);
            }
            else
            {
                Assert.Equal(0, q.Stufe);
                Assert.Equal(50UL, q.Qi); // Fehlschlag kostet die Hälfte
            }
            Assert.Equal(1, t.Sp.KultivierungsZaehler[TestKarte.MAP].Versuche);
        }
    }

    [Fact]
    public void Kultivierung_verlaengert_das_Leben()
    {
        var t = new TestKarte();
        var m = t.Npc(NpcArt.Mensch, 128, 128);
        t.Kult(m, q => q with { Stufe = 2, Charakterzug = (byte)Charakterzug.Weiser, QiMaximum = Kultivierung.QiMaximumFuerStufe(2) });
        var k = t.Laden()!;
        var p = Arten.NPC_VERHALTEN[(int)NpcArt.Mensch];
        Assert.Equal(3L * p.LebensdauerS * US_PRO_S, Kultivierung.LebensdauerUs(k, 0, p));
    }

    [Fact]
    public void Altes_QiMaximum_wird_beim_Laden_angeglichen()
    {
        var t = new TestKarte();
        var m = t.Npc(NpcArt.Mensch, 128, 128);
        t.Kult(m, q => q with { Stufe = 1, Charakterzug = (byte)Charakterzug.Narr, QiMaximum = 110, Qi = 140 });
        var k = t.Laden()!;
        Assert.Equal(150UL, k.Qi[m].QiMaximum);
        Assert.Contains(m, k.QiGeaendert);
    }

    [Fact]
    public void Held_bekommt_mehr_HP_und_Rebell_trennt_sich_von_der_Familie()
    {
        var t = new TestKarte();
        var gruender = t.Npc(NpcArt.Mensch, 128, 128, gruendet: true);
        var held = t.Npc(NpcArt.Mensch, 129, 128, gruppe: gruender);
        var rebell = t.Npc(NpcArt.Mensch, 130, 128, gruppe: gruender);
        t.Kult(held, q => q with { Stufe = 1, Charakterzug = (byte)Charakterzug.Held, QiMaximum = 150 });
        t.Kult(rebell, q => q with { Stufe = 1, Charakterzug = (byte)Charakterzug.Rebell, QiMaximum = 150 });
        t.Ticken();
        Assert.Equal(75, t.N(held).HpMaximum);
        Assert.Equal(rebell, t.Z(rebell).GruppeId);
        Assert.Equal(gruender, t.Z(held).GruppeId);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void Hasen_vertrauen_dem_Unschuldigen_ab_Stufe_3(byte stufe, bool flieht)
    {
        var t = new TestKarte();
        var unschuldig = t.Npc(NpcArt.Mensch, 128, 128);
        var hase = t.Npc(NpcArt.Hase, 130, 128);
        t.Kult(unschuldig, q => q with { Stufe = stufe, Charakterzug = (byte)Charakterzug.Unschuldiger, QiMaximum = Kultivierung.QiMaximumFuerStufe(stufe) });
        var k = t.Ticken()!;
        Assert.Equal(flieht, k.Aktionen[k.IndexVonId[hase]] == (byte)Aktion.Flucht);
    }

    [Fact]
    public void Fuersorger_heilt_einen_Verletzten_mit_eigenem_Qi()
    {
        var t = new TestKarte();
        var heiler = t.Npc(NpcArt.Mensch, 128, 128);
        var verletzt = t.Npc(NpcArt.Mensch, 129, 128);
        t.Kult(heiler, q => q with { Stufe = 2, Charakterzug = (byte)Charakterzug.Fuersorger, QiMaximum = Kultivierung.QiMaximumFuerStufe(2), Qi = 10 });
        t.Welt.Npcs[verletzt] = t.N(verletzt) with { Hp = 20 };
        var k = t.Ticken()!;
        Assert.Equal((byte)Aktion.Heilen, k.Aktionen[k.IndexVonId[heiler]]);
        Assert.Equal(24, t.N(verletzt).Hp);                   // 2 HP pro Stufe
        Assert.Equal(6UL, t.Welt.Kultivierung[heiler].Qi);   // kostet gleich viel Qi
    }
}

public class HerrschaftSzenarien
{
    // Herrscher R (Stufe 1) mit Familie und Langhaus; daneben eine fremde Familie mit Oberhaupt H.
    private static (TestKarte t, ulong r, ulong h) ZweiFamilien()
    {
        var t = new TestKarte();
        var r = t.Npc(NpcArt.Mensch, 100, 100, gruendet: true);
        var h = t.Npc(NpcArt.Mensch, 110, 100, gruendet: true);
        t.Kult(r, q => q with { Stufe = 1, Charakterzug = (byte)Charakterzug.Herrscher, QiMaximum = 150 });
        t.Rechteck(100, 102, 101, 102, Boden.Langhaus);
        t.Rechteck(110, 102, 111, 102, Boden.Langhaus);
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = r, MapId = TestKarte.MAP, Art = (byte)NpcArt.Mensch, X = 100, Y = 102 });
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = h, MapId = TestKarte.MAP, Art = (byte)NpcArt.Mensch, X = 110, Y = 102 });
        return (t, r, h);
    }

    [Fact]
    public void Freie_Familie_mit_Herrscher_an_der_Spitze_wird_eine_Herrschaft()
    {
        var (t, r, h) = ZweiFamilien();
        var k = t.Laden()!;
        Assert.Equal(r, k.LehenVon[r]);
        Assert.False(k.LehenVon.ContainsKey(h));
        Assert.Equal(k.IndexVonId[r], k.Oberhaupt[r]);
    }

    [Fact]
    public void Faellt_das_herausgeforderte_Oberhaupt_wird_seine_Familie_annektiert()
    {
        var (t, r, h) = ZweiFamilien();
        var k = t.Laden()!;
        int ir = k.IndexVonId[r], ih = k.IndexVonId[h];
        Assert.True(Herrschaft.Herausfordern(k, ir, hungrig: false, t.Jetzt));
        Assert.Equal((byte)Aktion.Herausfordern, k.Aktionen[ir]);
        Assert.Equal(r, k.Herausgefordert[h]);
        while (!k.Tot[ih]) Kampf.NpcGreiftNpcAn(k, ir, ih, t.Jetzt);
        Assert.Equal(r, k.LehenVon[h]);                      // Familie von H gehört jetzt zu R
        Assert.Equal(1, t.Sp.HerrschaftsZaehler[TestKarte.MAP].Siege);
        Assert.Contains(t.Log.Zeilen, z => z.Contains($"Herrscher #{r} erobert Familie #{h}"));
    }

    [Fact]
    public void Die_Familie_des_Herrschers_kaempft_in_der_Herausforderung_mit()
    {
        var (t, r, h) = ZweiFamilien();
        var m = t.Npc(NpcArt.Mensch, 101, 100, gruppe: r);   // Familienmitglied neben dem Herrscher
        var fern = t.Npc(NpcArt.Mensch, 60, 100, gruppe: r);  // zu weit weg
        var k = t.Laden()!;
        int ir = k.IndexVonId[r], ih = k.IndexVonId[h], im = k.IndexVonId[m], ife = k.IndexVonId[fern];
        Assert.True(Herrschaft.Herausfordern(k, ir, hungrig: false, t.Jetzt));
        Assert.False(Herrschaft.HerausforderungFolgen(k, ife, hungrig: false, t.Jetzt));
        Assert.False(Herrschaft.HerausforderungFolgen(k, im, hungrig: true, t.Jetzt));
        int vorher = TestKarte.Abstand(k.Npcs[im], k.Npcs[ih]);
        Assert.True(Herrschaft.HerausforderungFolgen(k, im, hungrig: false, t.Jetzt));
        Assert.Equal((byte)Aktion.Herausfordern, k.Aktionen[im]);
        Assert.True(TestKarte.Abstand(k.Npcs[im], k.Npcs[ih]) < vorher); // läuft zum Oberhaupt

        // Das Mitglied steht am Oberhaupt und schlägt zu, bis es fällt: die Familie gehört dem Herrscher.
        k.Npcs[im].PosX = (short)(k.Npcs[ih].PosX - 1); k.Npcs[im].PosY = k.Npcs[ih].PosY;
        while (!k.Tot[ih]) Assert.True(Herrschaft.HerausforderungFolgen(k, im, hungrig: false, t.Jetzt));
        Assert.Equal(r, k.LehenVon[h]);
        Assert.Equal(1, t.Sp.HerrschaftsZaehler[TestKarte.MAP].Siege);
        Assert.False(Herrschaft.HerausforderungFolgen(k, im, hungrig: false, t.Jetzt)); // vorbei
    }

    [Fact]
    public void Hungriger_Herrscher_die_Familie_kaempft_nicht_allein_weiter()
    {
        var (t, r, h) = ZweiFamilien();
        var m = t.Npc(NpcArt.Mensch, 101, 100, gruppe: r);
        var k = t.Laden()!;
        int ir = k.IndexVonId[r], im = k.IndexVonId[m];
        Assert.True(Herrschaft.Herausfordern(k, ir, hungrig: false, t.Jetzt));
        k.Zustand[ir].LetzteMahlzeitUs = t.Jetzt - 100_000 * SimZeit.US_PRO_S; // Herrscher hungrig
        Assert.False(Herrschaft.HerausforderungFolgen(k, im, hungrig: false, t.Jetzt));
    }

    [Fact]
    public void Stirbt_der_Herrscher_folgt_das_Mitglied_mit_der_hoechsten_Stufe()
    {
        var t = new TestKarte();
        var r = t.Npc(NpcArt.Mensch, 100, 100, gruendet: true);
        var schwach = t.Npc(NpcArt.Mensch, 101, 100, gruppe: r);
        var stark = t.Npc(NpcArt.Mensch, 102, 100, gruppe: r);
        t.Kult(stark, q => q with { Stufe = 2, Charakterzug = (byte)Charakterzug.Weiser, QiMaximum = Kultivierung.QiMaximumFuerStufe(2) });
        t.Welt.Lehen[r] = r;
        NpcLeben.NpcEntfernen(t.Welt, t.Sp, r); // Herrscher tot
        t.Ticken();
        Assert.Equal(stark, t.Welt.Lehen[r]);
        Assert.True(t.Lebt(schwach));
        Assert.Equal(1, t.Sp.HerrschaftsZaehler[TestKarte.MAP].Nachfolgen);
    }

    [Fact]
    public void Bei_der_Nachfolge_geht_der_Herrscher_Zug_vor_der_Stufe()
    {
        var t = new TestKarte();
        var r = t.Npc(NpcArt.Mensch, 100, 100, gruendet: true);
        var stark = t.Npc(NpcArt.Mensch, 101, 100, gruppe: r);
        var vasall = t.Npc(NpcArt.Mensch, 120, 100, gruendet: true); // Oberhaupt einer beherrschten Familie
        var erbe = t.Npc(NpcArt.Mensch, 121, 100, gruppe: vasall);
        t.Kult(stark, q => q with { Stufe = 5, Charakterzug = (byte)Charakterzug.Weiser, QiMaximum = Kultivierung.QiMaximumFuerStufe(5) });
        t.Kult(erbe, q => q with { Stufe = 1, Charakterzug = (byte)Charakterzug.Herrscher, QiMaximum = Kultivierung.QiMaximumFuerStufe(1) });
        t.Welt.Lehen[r] = r;
        t.Welt.Lehen[vasall] = r;
        NpcLeben.NpcEntfernen(t.Welt, t.Sp, r); // Herrscher tot
        t.Ticken();
        Assert.Equal(erbe, t.Welt.Lehen[r]);     // der Herrscher-Zug erbt, nicht die höhere Stufe
        Assert.Equal(erbe, t.Welt.Lehen[vasall]);
        Assert.True(t.Lebt(stark));
    }

    [Fact]
    public void Familien_einer_Herrschaft_siedeln_auch_bei_fernen_Langhaeusern()
    {
        // Um das Langhaus des Herrschers ist kein Gras mehr frei, nur um das ferne Langhaus eines Vasallen.
        var t = new TestKarte(Boden.Waldboden);
        var r = t.Npc(NpcArt.Mensch, 100, 101, gruendet: true);
        var v = t.Npc(NpcArt.Mensch, 50, 101, gruendet: true);
        var neu = t.Npc(NpcArt.Mensch, 75, 101, gruendet: true);
        t.Kult(r, q => q with { Stufe = 1, Charakterzug = (byte)Charakterzug.Herrscher, QiMaximum = Kultivierung.QiMaximumFuerStufe(1) });
        t.Rechteck(40, 90, 60, 110, Boden.Gras);
        t.Rechteck(100, 100, 101, 100, Boden.Langhaus);
        t.Rechteck(50, 100, 51, 100, Boden.Langhaus);
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = r, MapId = TestKarte.MAP, Art = (byte)NpcArt.Mensch, X = 100, Y = 100 });
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = v, MapId = TestKarte.MAP, Art = (byte)NpcArt.Mensch, X = 50, Y = 100 });
        t.Welt.Lehen[r] = r; t.Welt.Lehen[v] = r; t.Welt.Lehen[neu] = r;
        var k = t.Laden()!;
        int i = k.IndexVonId[neu];
        var p = Arten.NPC_VERHALTEN[(int)NpcArt.Mensch];
        long jetzt = t.Jetzt;
        for (int versuch = 0; versuch < 20 && !(t.Sp.Bauziele.TryGetValue(neu, out var z) && z.X >= 0); versuch++)
        {
            Baue.BauSuchen(k, i, p, jetzt);
            jetzt += (Regeln.BAUSUCHE_PAUSE_S + 1) * SimZeit.US_PRO_S;
        }
        var ziel = t.Sp.Bauziele[neu];
        Assert.True(ziel.X >= 0, "kein Bauplatz gefunden");
        Assert.True(Karte.Cheb(50, 100, ziel.X, ziel.Y) <= 16);   // beim Vasallen-Langhaus gesucht
        Assert.True(Karte.Cheb(50, 100, ziel.X, ziel.Y) >= 5);    // mit dem Herrschafts-Abstand (Stufe 1: 5)
    }

    [Fact]
    public void Ohne_Nachfolger_zerfaellt_die_Herrschaft()
    {
        var t = new TestKarte();
        var r = t.Npc(NpcArt.Mensch, 100, 100, gruendet: true);
        t.Npc(NpcArt.Mensch, 150, 150); // jemand anderes, damit die Karte Menschen hat
        t.Welt.Lehen[r] = r;
        NpcLeben.NpcEntfernen(t.Welt, t.Sp, r);
        t.Ticken();
        Assert.False(t.Welt.Lehen.ContainsKey(r));
    }
}

// Charakterzüge auf höheren Stufen (Phase C, 16.12.2026): je Wirkung ein Szenario, jeweils gegen die Stufe darunter.
public class HoehereStufenSzenarien
{
    private static void Zug(TestKarte t, ulong id, Charakterzug zug, byte stufe, ulong qi = 0) =>
        t.Kult(id, q => q with { Stufe = stufe, Charakterzug = (byte)zug, QiMaximum = Kultivierung.QiMaximumFuerStufe(stufe), Qi = qi });

    private static void Langhaus(TestKarte t, ulong gid, int x, int y)
    {
        t.Rechteck(x, y, x + 1, y, Boden.Langhaus);
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = gid, MapId = TestKarte.MAP, Art = (byte)NpcArt.Mensch, X = (short)x, Y = (short)y });
    }

    // Nächster Tick, in dem ImTakt(id, tick, takt) gilt (Ticken zählt die Tick-Nummer vorher hoch).
    private static KartenZustand TickImTakt(TestKarte t, ulong id, int takt)
    {
        while ((id + t.TickNr + 1) % (ulong)takt != 0) t.TickNr++;
        return t.Ticken()!;
    }

    // Opfer V wird von A angegriffen (aktiver Alarm); hilft i?
    private static (TestKarte t, ulong v, ulong a) Ueberfall(int vx)
    {
        var t = new TestKarte();
        var v = t.Npc(NpcArt.Mensch, vx, 100);
        var a = t.Npc(NpcArt.Mensch, vx + 1, 100);
        t.Zustand(v, z => z with { FeindNpcId = a, FeindBisUs = t.Jetzt + 10 * SimZeit.US_PRO_S });
        return (t, v, a);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Held_ab_Stufe_3_hilft_aus_groesserer_Entfernung(byte stufe, bool hilft)
    {
        var (t, _, a) = Ueberfall(110);
        var held = t.Npc(NpcArt.Mensch, 100, 100); // 10 Felder: über ALARM_RADIUS 8, unter HELD_ALARM_RADIUS 12
        Zug(t, held, Charakterzug.Held, stufe);
        var k = t.Laden()!;
        var ziel = Charakterzuege.HeldenAlarm(k, k.IndexVonId[held], t.Jetzt);
        Assert.Equal(hilft, ziel.Gefunden);
        if (hilft) Assert.Equal(k.IndexVonId[a], ziel.NpcIndex);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Held_ab_Stufe_3_patrouilliert_zwischen_den_Langhaeusern_seiner_Herrschaft(byte stufe, bool patrouilliert)
    {
        var t = new TestKarte(kraeuter: 8);
        var r = t.Npc(NpcArt.Mensch, 100, 99, gruendet: true);
        var held = t.Npc(NpcArt.Mensch, 101, 99, gruppe: r);
        var v = t.Npc(NpcArt.Mensch, 140, 99, gruendet: true);
        Zug(t, held, Charakterzug.Held, stufe);
        Langhaus(t, r, 100, 100);
        Langhaus(t, v, 140, 100);
        t.Welt.Lehen[r] = r; t.Welt.Lehen[v] = r;
        bool amFernenLanghaus = t.TickenBis(() => Karte.Cheb(t.N(held).PosX, t.N(held).PosY, 140, 100) <= Charakterzuege.PATROUILLE_NAEHE, 400);
        Assert.Equal(patrouilliert, amFernenLanghaus);
        Assert.Equal(patrouilliert, t.Sp.KultivierungsZaehler.TryGetValue(TestKarte.MAP, out var z) && z.Patrouillen > 0);
    }

    [Fact]
    public void Held_ab_Stufe_5_ermutigt_Menschen_in_der_Naehe()
    {
        var (t, _, a) = Ueberfall(110);
        var held = t.Npc(NpcArt.Mensch, 100, 105);
        var mutig = t.Npc(NpcArt.Mensch, 104, 103);  // unter der Aura, 6 Felder vom Opfer
        var fern = t.Npc(NpcArt.Mensch, 113, 107);   // 7 Felder vom Opfer, aber nicht in der Aura
        Zug(t, held, Charakterzug.Held, 5);
        var k = t.Laden()!;
        int im = k.IndexVonId[mutig], ife = k.IndexVonId[fern];
        Assert.True(Charakterzuege.ProfilVon(k, im).Schaden > Arten.NPC_VERHALTEN[(int)NpcArt.Mensch].Schaden);
        Assert.Equal(Arten.NPC_VERHALTEN[(int)NpcArt.Mensch].Schaden, Charakterzuege.ProfilVon(k, ife).Schaden);
        Assert.Equal(k.IndexVonId[a], Charakterzuege.HeldenAlarm(k, im, t.Jetzt).NpcIndex);
        Assert.False(Charakterzuege.HeldenAlarm(k, ife, t.Jetzt).Gefunden);

        // Auf Stufe 4 gibt es die Aura noch nicht.
        Zug(t, held, Charakterzug.Held, 4);
        k = t.Laden()!;
        Assert.False(Charakterzuege.HeldenAlarm(k, k.IndexVonId[mutig], t.Jetzt).Gefunden);
    }

    [Fact]
    public void Wer_beim_Weisen_ab_Stufe_5_erwacht_bekommt_oft_einen_ruhigen_Zug()
    {
        int Ruhige(byte weiserStufe)
        {
            int ruhig = 0;
            for (int seed = 1; seed <= 60; seed++)
            {
                var t = new TestKarte(seed: seed);
                var weiser = t.Npc(NpcArt.Mensch, 100, 100);
                var m = t.Npc(NpcArt.Mensch, 102, 100);
                Zug(t, weiser, Charakterzug.Weiser, weiserStufe);
                t.Kult(m, q => q with { Qi = q.QiMaximum });
                var k = t.Laden()!;
                Kultivierung.NpcDurchbruch(k, m);
                var zug = (Charakterzug)k.Qi[m].Charakterzug;
                if (Array.IndexOf(Charakterzuege.RUHIGE_ZUEGE, zug) >= 0) ruhig++;
            }
            return ruhig;
        }
        int ohne = Ruhige(4), mit = Ruhige(5);
        // Erwartet: ohne ~ 3/12 der Erwachten, mit ~ 1/2 + 1/2 · 3/12.
        Assert.True(mit > ohne + 10, $"ruhige Züge: Stufe 4 {ohne}, Stufe 5 {mit}");
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    public void Weiser_ab_Stufe_10_weckt_die_Begabung_des_Begabtesten_in_Sicht(byte stufe, bool weckt)
    {
        var t = new TestKarte(kraeuter: 8);
        var weiser = t.Npc(NpcArt.Mensch, 100, 100);
        var schwach = t.Npc(NpcArt.Mensch, 102, 100);
        var begabt = t.Npc(NpcArt.Mensch, 100, 102);
        var fern = t.Npc(NpcArt.Mensch, 130, 100);
        Zug(t, weiser, Charakterzug.Weiser, stufe);
        t.Kult(schwach, q => q with { Begabung = 30, QiBegabt = false });
        t.Kult(begabt, q => q with { Begabung = 90, QiBegabt = false });
        t.Kult(fern, q => q with { Begabung = 100, QiBegabt = false });
        for (int versuch = 0; versuch < 40 && !t.Welt.Kultivierung[begabt].QiBegabt; versuch++)
            TickImTakt(t, weiser, Charakterzuege.WECKEN_TAKT);
        Assert.Equal(weckt, t.Welt.Kultivierung[begabt].QiBegabt);
        Assert.False(t.Welt.Kultivierung[schwach].QiBegabt);
        Assert.False(t.Welt.Kultivierung[fern].QiBegabt);
    }

    [Theory]
    [InlineData(4, 10, false)]
    [InlineData(5, 10, true)]
    [InlineData(5, 0, false)] // ohne Qi: Nahkampf
    public void Magier_ab_Stufe_5_greift_aus_der_Ferne_mit_Qi_an(byte stufe, int qi, bool fern)
    {
        var t = new TestKarte();
        var magier = t.Npc(NpcArt.Mensch, 100, 100);
        var feind = t.Npc(NpcArt.Mensch, 103, 100);
        Zug(t, magier, Charakterzug.Magier, stufe, (ulong)qi);
        t.Zustand(magier, z => z with { FeindNpcId = feind, FeindBisUs = t.Jetzt + 10 * SimZeit.US_PRO_S });
        var k = t.Ticken()!;
        Assert.Equal((byte)Aktion.AlarmAngriff, k.Aktionen[k.IndexVonId[magier]]);
        Assert.Equal(fern, t.N(magier).PosX == 100);          // bleibt stehen statt heranzulaufen
        Assert.True(t.N(feind).Hp < Arten.NPC_HP[(int)NpcArt.Mensch]);
        if (fern)
        {
            Assert.Equal((ulong)qi - Charakterzuege.ZAUBER_QI, t.Welt.Kultivierung[magier].Qi);
            Assert.Equal(1, t.Sp.KultivierungsZaehler[TestKarte.MAP].Fernangriffe);
        }
    }

    [Theory]
    [InlineData(9, 0.6, 0)]
    [InlineData(10, 0.4, 0)] // zu wenig Qi
    [InlineData(10, 0.6, 1)]
    public void Magier_ab_Stufe_10_erschafft_Spirit_Stones(byte stufe, double qiAnteil, int steine)
    {
        var t = new TestKarte();
        var magier = t.Npc(NpcArt.Mensch, 100, 100);
        ulong max = Kultivierung.QiMaximumFuerStufe(stufe);
        Zug(t, magier, Charakterzug.Magier, stufe, (ulong)(max * qiAnteil));
        var cache = t.Welt.Steine; // in TestKarte = Datenbank und Cache in einem
        var k = TickImTakt(t, magier, Charakterzuege.STEINE_TAKT);
        int idx = Karte.Index(100, 100);
        Assert.Equal(steine, t.Welt.Steine[idx]);
        Assert.Equal(steine, k.Steine[idx]);
        Assert.Equal(steine, k.SteineAenderungen.Count);
        if (steine > 0)
        {
            Assert.NotSame(cache, k.Steine); // der geteilte Cache wird nicht im Tick verändert
            Assert.True(t.Welt.Kultivierung[magier].Qi < max * qiAnteil - max * 0.2);
        }
    }

    [Fact]
    public void Magier_erschafft_nicht_mehr_als_STEINE_MAX()
    {
        var t = new TestKarte();
        var magier = t.Npc(NpcArt.Mensch, 100, 100);
        Zug(t, magier, Charakterzug.Magier, 10, (ulong)(Kultivierung.QiMaximumFuerStufe(10) * 0.9));
        t.Welt.Steine[Karte.Index(100, 100)] = Charakterzuege.STEINE_MAX;
        var k = TickImTakt(t, magier, Charakterzuege.STEINE_TAKT);
        Assert.Empty(k.SteineAenderungen);
    }

    [Fact]
    public void Entdecker_ab_Stufe_3_kartiert_fuer_Familie_und_Herrschaft()
    {
        var t = new TestKarte();
        var r = t.Npc(NpcArt.Mensch, 100, 100, gruendet: true);
        var entdecker = t.Npc(NpcArt.Mensch, 101, 100, gruppe: r);
        var vasall = t.Npc(NpcArt.Mensch, 120, 100, gruendet: true);
        var fremd = t.Npc(NpcArt.Mensch, 140, 100, gruendet: true);
        Zug(t, entdecker, Charakterzug.Entdecker, 3);
        t.Welt.Lehen[r] = r; t.Welt.Lehen[vasall] = r;
        var k = t.Laden()!;
        Assert.True(Charakterzuege.Faehig(k, k.IndexVonId[r], Charakterzuege.FAEHIG_KARTIERT));
        Assert.True(Charakterzuege.Faehig(k, k.IndexVonId[vasall], Charakterzuege.FAEHIG_KARTIERT));
        Assert.False(Charakterzuege.Faehig(k, k.IndexVonId[fremd], Charakterzuege.FAEHIG_KARTIERT));

        Zug(t, entdecker, Charakterzug.Entdecker, 2);
        k = t.Laden()!;
        Assert.False(Charakterzuege.Faehig(k, k.IndexVonId[r], Charakterzuege.FAEHIG_KARTIERT));
    }

    [Fact]
    public void Kartierte_Familien_finden_auf_dem_Streifzug_mehr_Kraeuter()
    {
        int Summe(byte entdeckerStufe)
        {
            int summe = 0;
            for (int seed = 1; seed <= 30; seed++)
            {
                var t = new TestKarte(seed: seed);
                var feld = new Random(seed);
                for (int n = 0; n < 60; n++) t.Setze(100 + feld.Next(-30, 31), 100 + feld.Next(-30, 31), Boden.Gras, 8);
                var sucher = t.Npc(NpcArt.Mensch, 100, 100, gruendet: true);
                var entdecker = t.Npc(NpcArt.Mensch, 200, 200, gruppe: sucher);
                Zug(t, entdecker, Charakterzug.Entdecker, entdeckerStufe);
                var k = t.Laden()!;
                int i = k.IndexVonId[sucher];
                Assert.True(Futter.Streifzug(k, i));
                summe += Futter.KraeuterUmZiel(k, k.Zustand[i].ZielX, k.Zustand[i].ZielY);
            }
            return summe;
        }
        int ohne = Summe(2), mit = Summe(3);
        Assert.True(mit > ohne, $"Kräuter am Streifzugziel: ohne {ohne}, kartiert {mit}");
    }

    [Fact]
    public void Entdecker_ab_Stufe_5_fuehrt_die_abgespaltene_Familie_in_neues_Land()
    {
        var t = new TestKarte(kraeuter: 8);
        var f = t.Npc(NpcArt.Mensch, 128, 127, gruendet: true);
        var entdecker = t.Npc(NpcArt.Mensch, 129, 127, gruppe: f);
        var andere = new List<ulong>();
        for (int n = 0; n < 5; n++) andere.Add(t.Npc(NpcArt.Mensch, 124 + n, 126, gruppe: f));
        Zug(t, entdecker, Charakterzug.Entdecker, 5);
        Langhaus(t, f, 128, 128);
        t.Welt.Lehen[f] = f; // die Familie bildet (mit sich selbst) eine Herrschaft
        var k = t.Laden()!;
        Gruppen.RudelTeilen(k);
        t.Speichern(k);
        Assert.Equal(entdecker, t.Z(entdecker).GruppeId);              // er führt die neue Familie
        Assert.Equal(3, t.Welt.Zustaende.Values.Count(z => z.GruppeId == entdecker));
        Assert.True(t.Sp.NeuesLand.ContainsKey(entdecker));
        Assert.False(t.Welt.Lehen.ContainsKey(entdecker));             // nicht mehr in der Herrschaft
        Assert.Equal(1, t.Sp.KultivierungsZaehler[TestKarte.MAP].NeuesLand);

        // Sie ziehen umher und siedeln erst weit weg; die Familie bleibt beim Entdecker.
        var mitglieder = t.Welt.Zustaende.Values.Where(z => z.GruppeId == entdecker).Select(z => z.NpcId).ToList();
        Assert.True(t.TickenBis(() => t.Welt.Baue.ContainsKey(entdecker), 1500), "kein neues Langhaus");
        var bau = t.Welt.Baue[entdecker];
        Assert.True(Karte.Cheb(bau.X, bau.Y, 128, 128) >= 25, $"Langhaus bei ({bau.X},{bau.Y})");
        foreach (var m in mitglieder.Where(t.Lebt))
            Assert.True(Karte.Cheb(t.N(m).PosX, t.N(m).PosY, bau.X, bau.Y) <= 8);
    }

    [Theory]
    [InlineData(2, 900)]
    [InlineData(3, 675)]
    public void Liebender_ab_Stufe_3_verkuerzt_die_Wartezeit_der_Paare_ringsum(byte stufe, int cooldown)
    {
        var t = new TestKarte();
        var liebender = t.Npc(NpcArt.Mensch, 100, 100);
        var nah = t.Npc(NpcArt.Mensch, 102, 100);
        var fern = t.Npc(NpcArt.Mensch, 120, 100);
        Zug(t, liebender, Charakterzug.Liebender, stufe);
        var k = t.Laden()!;
        Assert.Equal(cooldown, Charakterzuege.ProfilVon(k, k.IndexVonId[nah]).ReproCooldownS);
        Assert.Equal(900, Charakterzuege.ProfilVon(k, k.IndexVonId[fern]).ReproCooldownS);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void Liebender_ab_Stufe_5_laesst_Menschen_in_der_Naehe_besser_meditieren(byte stufe, bool schneller)
    {
        var t = new TestKarte(kraeuter: 8);
        var liebender = t.Npc(NpcArt.Mensch, 100, 100);
        var nah = t.Npc(NpcArt.Mensch, 102, 100);
        var fern = t.Npc(NpcArt.Mensch, 150, 100);
        Zug(t, liebender, Charakterzug.Liebender, stufe);
        foreach (var id in new[] { nah, fern }) t.Kult(id, q => q with { QiBegabt = true, Begabung = 100 });
        t.Ticken(60);
        Assert.Equal(schneller, t.Welt.Kultivierung[nah].Qi > t.Welt.Kultivierung[fern].Qi);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Jedermann_ab_Stufe_3_hungrige_Menschen_in_der_Naehe_essen_mit(byte stufe, bool isstMit)
    {
        var t = new TestKarte();
        var jedermann = t.Npc(NpcArt.Mensch, 100, 100);
        var jaeger = t.Npc(NpcArt.Mensch, 101, 100, gruendet: true);
        var hungrig = t.Npc(NpcArt.Mensch, 100, 102);               // keine Familie des Jägers
        var hase = t.Npc(NpcArt.Hase, 102, 100);
        Zug(t, jedermann, Charakterzug.Jedermann, stufe);
        t.Hungrig(hungrig, 100);
        var k = t.Laden()!;
        int ij = k.IndexVonId[jaeger], ih = k.IndexVonId[hungrig], ihase = k.IndexVonId[hase];
        long vorher = k.Zustand[ih].LetzteMahlzeitUs;
        while (!k.Tot[ihase]) Kampf.NpcGreiftNpcAn(k, ij, ihase, t.Jetzt);
        Assert.Equal(isstMit, k.Zustand[ih].LetzteMahlzeitUs > vorher);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Jedermann_ab_Stufe_3_Spender_in_der_Naehe_spenden_doppelt_so_oft(byte stufe, bool spendet)
    {
        var t = new TestKarte();
        var jedermann = t.Npc(NpcArt.Mensch, 100, 100);
        var spender = t.Npc(NpcArt.Mensch, 102, 100);
        var empfaenger = t.Npc(NpcArt.Mensch, 103, 100);
        Zug(t, jedermann, Charakterzug.Jedermann, stufe);
        t.Kult(spender, q => q with { QiBegabt = true, Qi = 60 });
        t.Sp.LetzteSpende[spender] = t.Jetzt - 400 * SimZeit.US_PRO_S; // 400 s: über 300, unter 600
        t.Ticken();
        Assert.Equal(spendet, t.Welt.Kultivierung[empfaenger].Qi > 0);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Jedermann_ab_Stufe_3_die_Familie_sammelt_sich_um_ihn(byte stufe, bool sammelt)
    {
        var t = new TestKarte(kraeuter: 8);
        var jedermann = t.Npc(NpcArt.Mensch, 100, 100, gruendet: true);
        var m = t.Npc(NpcArt.Mensch, 108, 100, gruppe: jedermann); // Mitte bei 104: kein Zusammenhalt nötig
        Zug(t, jedermann, Charakterzug.Jedermann, stufe);
        var k = t.Ticken()!;
        Assert.Equal(sammelt, k.Aktionen[k.IndexVonId[m]] == (byte)Aktion.Versammeln);
        if (sammelt) Assert.True(t.N(m).PosX < 108);
    }
}
