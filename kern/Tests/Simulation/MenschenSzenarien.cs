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
