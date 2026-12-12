using Xianxia.Simulation;
using Xianxia.Welt;
using Xunit;
using static Xianxia.Welt.SimZeit;

namespace Xianxia.Tests.Simulation;

public class ArtenTests
{
    [Fact]
    public void Profile_decken_alle_Arten_ab()
    {
        Assert.Equal(Arten.NPC_ARTEN, Arten.NPC_VERHALTEN.Length);
        Assert.Equal(Arten.NPC_ARTEN, Arten.NPC_HP.Length);
    }

    // Hunger- und Fastenzeiten kommen aus der Körpermasse (Kleiber, Lindstedt & Boyce). Ändert sich eine Masse
    // oder Basiskonstante, zeigt dieser Test die neuen Zeiten - die Gehege-Versuche hängen daran.
    [Theory]
    [InlineData(NpcArt.Hase, 48, 326)]
    [InlineData(NpcArt.Wolf, 101, 1217)]
    [InlineData(NpcArt.Mensch, 111, 1454)]
    public void Stoffwechsel_aus_der_Koerpermasse(NpcArt art, int hungrigNach, int verhungertNach)
    {
        var p = Arten.NPC_VERHALTEN[(int)art];
        Assert.Equal(hungrigNach, p.HungrigNachS);
        Assert.Equal(verhungertNach, p.VerhungertNachS);
        Assert.Equal((int)Math.Round(Arten.HUNGER_BASIS_S * Math.Pow(p.Masse, 0.25)), p.HungrigNachS);
    }

    [Fact]
    public void Nahrungskette_Hasen_fliehen_vor_Woelfen_und_Menschen()
    {
        var hase = Arten.NPC_VERHALTEN[(int)NpcArt.Hase];
        Assert.Equal(Arten.Maske(NpcArt.Wolf, NpcArt.Mensch), hase.BedrohungMaske);
        Assert.Equal(Arten.Maske(NpcArt.Hase), Arten.NPC_VERHALTEN[(int)NpcArt.Wolf].BeuteMaske);
        Assert.Equal(Arten.Maske(NpcArt.Hase), Arten.NPC_VERHALTEN[(int)NpcArt.Mensch].BeuteMaske);
        Assert.Equal(0, Arten.NPC_VERHALTEN[(int)NpcArt.Wolf].BedrohungMaske);
    }

    [Fact]
    public void Langhaus_ist_zwei_Kacheln_breit()
    {
        Assert.Equal(1, Arten.BauBreite((byte)NpcArt.Hase));
        Assert.Equal(1, Arten.BauBreite((byte)NpcArt.Wolf));
        Assert.Equal(2, Arten.BauBreite((byte)NpcArt.Mensch));
        Assert.Equal(1, Arten.BauBreite(99));
    }

    [Fact]
    public void Jaeger_sprintet_schneller_als_die_Beute()
    {
        Assert.True(Arten.NPC_VERHALTEN[(int)NpcArt.Wolf].SprintSchritte > Arten.NPC_VERHALTEN[(int)NpcArt.Hase].SprintSchritte);
    }
}

public class RegelnTests
{
    private static readonly NpcVerhalten Hase = Arten.NPC_VERHALTEN[(int)NpcArt.Hase];
    private const long T = 10_000 * US_PRO_S;

    [Fact]
    public void Hungrig_nach_HungrigNachS()
    {
        var z = new NpcZustandDaten { LetzteMahlzeitUs = T };
        Assert.False(Regeln.IstHungrig(Hase, z, T + Hase.HungrigNachS * US_PRO_S));
        Assert.True(Regeln.IstHungrig(Hase, z, T + Hase.HungrigNachS * US_PRO_S + 1));
    }

    [Fact]
    public void Erwachsen_nach_einem_Zehntel_der_Lebensdauer()
    {
        var z = new NpcZustandDaten { GeburtUs = T };
        long schwelle = (long)(Hase.LebensdauerS * Arten.ERWACHSEN_ANTEIL) * US_PRO_S;
        Assert.False(Regeln.IstErwachsen(Hase, z, T + schwelle - 1));
        Assert.True(Regeln.IstErwachsen(Hase, z, T + schwelle));
        Assert.Equal(90, Arten.ErwachsenAbS(Hase));
    }

    [Fact]
    public void Paarungsbereit_braucht_satt_erwachsen_und_abgelaufene_Wartezeit()
    {
        long jetzt = T + 1000 * US_PRO_S;
        var bereit = new NpcZustandDaten { GeburtUs = T - 500 * US_PRO_S, LetzteMahlzeitUs = jetzt, LetzteFortpflanzungUs = 0 };
        Assert.True(Regeln.Fortpflanzungsbereit(Hase, bereit, jetzt));
        Assert.False(Regeln.Fortpflanzungsbereit(Hase, bereit with { LetzteMahlzeitUs = 0 }, jetzt));
        Assert.False(Regeln.Fortpflanzungsbereit(Hase, bereit with { GeburtUs = jetzt }, jetzt));
        Assert.False(Regeln.Fortpflanzungsbereit(Hase, bereit with { LetzteFortpflanzungUs = jetzt - 10 * US_PRO_S }, jetzt));
    }

    [Fact]
    public void Neuer_NPC_ist_satt_jung_und_in_Wartezeit_verteilte_streuen()
    {
        var rng = new Random(1);
        var neu = Regeln.ZustandInitial(rng, 5, 1, (byte)NpcArt.Hase, T, verteilt: false, gruppeId: 9);
        Assert.Equal(T, neu.GeburtUs);
        Assert.Equal(T, neu.LetzteMahlzeitUs);
        Assert.Equal(T, neu.LetzteFortpflanzungUs);
        Assert.Equal(9UL, neu.GruppeId);
        var verteilt = Regeln.ZustandInitial(rng, 6, 1, (byte)NpcArt.Hase, T, verteilt: true);
        Assert.InRange(T - verteilt.GeburtUs, 0, Hase.LebensdauerS / 2 * US_PRO_S);
        Assert.Equal(0, verteilt.LetzteFortpflanzungUs);
    }

    [Fact]
    public void Pause_verschiebt_Zeiten_aber_nicht_die_Null()
    {
        var z = new NpcZustandDaten { GeburtUs = 10, LetzteMahlzeitUs = 20, LetzteFortpflanzungUs = 0, SprintSeitUs = 30, FeindBisUs = 0 };
        var v = Regeln.ZeitenVerschoben(z, 100);
        Assert.Equal(110, v.GeburtUs);
        Assert.Equal(120, v.LetzteMahlzeitUs);
        Assert.Equal(0, v.LetzteFortpflanzungUs);
        Assert.Equal(130, v.SprintSeitUs);
        Assert.Equal(0, v.FeindBisUs);
    }

    [Fact]
    public void Nachwachsen_Holz_immer_Kraeuter_nur_mit_Chance_bis_zum_Maximum()
    {
        var rng = new Random(7);
        byte kraeuter = 0, holz = 0;
        int runden = 0;
        bool fertig = false;
        while (!fertig && runden < 1000)
        {
            Regeln.Nachwachsen(rng, (byte)Boden.Waldboden, ref kraeuter, ref holz, out _, out _, out fertig);
            runden++;
        }
        Assert.Equal(Gelaende.KraeuterMax((byte)Boden.Waldboden), kraeuter);
        Assert.Equal(Gelaende.HolzMax((byte)Boden.Waldboden), holz);
        // 8 Kräuter bei Chance 1/4: im Mittel ~32 Runden, Holz (6) ist nach 6 Runden voll.
        Assert.InRange(runden, 8, 200);

        byte k = 0, h = 0;
        Assert.False(Regeln.Nachwachsen(rng, (byte)Boden.Erde, ref k, ref h, out _, out _, out bool erdeFertig) && k > 0);
        Assert.Equal(0, k);
    }

    [Fact]
    public void Nachwachsen_ist_nach_120_bis_135_Sekunden_faellig()
    {
        var rng = new Random(2);
        for (int i = 0; i < 100; i++)
            Assert.InRange(Regeln.NachwachsFaellig(rng, T) - T, 120 * US_PRO_S, 135 * US_PRO_S);
    }
}

public class KultivierungFormelnTests
{
    [Fact]
    public void QiMaximum_waechst_um_den_Faktor_1_5_pro_Stufe()
    {
        Assert.Equal(100UL, Kultivierung.QiMaximumFuerStufe(0));
        Assert.Equal(150UL, Kultivierung.QiMaximumFuerStufe(1));
        Assert.Equal(225UL, Kultivierung.QiMaximumFuerStufe(2));
        Assert.Equal(338UL, Kultivierung.QiMaximumFuerStufe(3));
        // Bedarf (×1,5) wächst ab Stufe 2 schneller als die Sammelrate (×(s+1)/s), sonst würde jede Stufe leichter.
        for (byte s = 3; s < 30; s++)
            Assert.True(Kultivierung.QiMaximumFuerStufe(s) / Kultivierung.QiFaktor(50, s)
                        > Kultivierung.QiMaximumFuerStufe((byte)(s - 1)) / Kultivierung.QiFaktor(50, (byte)(s - 1)));
    }

    [Fact]
    public void QiFaktor_Begabung_50_auf_Stufe_0_ist_1()
    {
        Assert.Equal(1.0, Kultivierung.QiFaktor(50, 0));
        Assert.Equal(4.0, Kultivierung.QiFaktor(100, 1));
    }

    [Fact]
    public void Durchbruchchancen_sinken_mit_der_Stufe()
    {
        Assert.Equal(0.85f, Kultivierung.DurchbruchChance(0));
        Assert.Equal(0.15f, Kultivierung.DurchbruchChance(3));
        Assert.Equal(Kultivierung.DURCHBRUCH_CHANCE_DANACH, Kultivierung.DurchbruchChance(12));
    }

    [Fact]
    public void Sammeln_kann_wer_begabt_ist_oder_erwacht()
    {
        Assert.False(Kultivierung.KannSammeln(new KultivierungDaten()));
        Assert.True(Kultivierung.KannSammeln(new KultivierungDaten { QiBegabt = true }));
        Assert.True(Kultivierung.KannSammeln(new KultivierungDaten { Stufe = 1 }));
    }

    [Fact]
    public void Spieler_sammeln_mindestens_1_Qi_und_gleichen_das_Maximum_an()
    {
        Assert.Equal(10UL, SpielerRegeln.QiProSammeln(50, 0));
        Assert.Equal(1UL, SpielerRegeln.QiProSammeln(1, 0));
        ulong qi = 140, max = 110; // Altbestand mit ×1,1
        Assert.True(SpielerRegeln.QiAngleichen(1, ref qi, ref max));
        Assert.Equal(150UL, max);
        Assert.Equal(140UL, qi);
        Assert.False(SpielerRegeln.QiAngleichen(1, ref qi, ref max));
    }

    [Fact]
    public void Begabung_liegt_zwischen_1_und_100()
    {
        var rng = new Random(4);
        for (int i = 0; i < 500; i++) Assert.InRange(Kultivierung.BegabungWuerfeln(rng), 1, 100);
    }
}

public class CharakterzugTests
{
    private static NpcVerhalten Profil(Charakterzug z) => Charakterzuege.MENSCH_ZUG_PROFIL[(int)z];
    private static readonly NpcVerhalten Mensch = Arten.NPC_VERHALTEN[(int)NpcArt.Mensch];

    [Fact]
    public void Zugprofile_veraendern_nur_was_der_Zug_vorsieht()
    {
        Assert.Equal(15, Profil(Charakterzug.Held).Schaden);                          // ×1,5
        Assert.Equal(Mensch.Wahrnehmungsradius + 2, Profil(Charakterzug.Entdecker).Wahrnehmungsradius);
        Assert.Equal((int)Math.Round(Mensch.HungrigNachS * 1.5), Profil(Charakterzug.Jedermann).HungrigNachS);
        Assert.Equal(Mensch.ReproCooldownS / 2, Profil(Charakterzug.Liebender).ReproCooldownS);
        Assert.Equal(Mensch.Schaden, Profil(Charakterzug.Weiser).Schaden);
        Assert.Equal(Mensch.Schaden, Profil(Charakterzug.Keiner).Schaden);
    }

    [Fact]
    public void Held_hat_mehr_HP()
    {
        var held = new KultivierungDaten { Charakterzug = (byte)Charakterzug.Held, Stufe = 1 };
        Assert.Equal(75, Charakterzuege.HpMaximumFuer((byte)NpcArt.Mensch, held));
        Assert.Equal(50, Charakterzuege.HpMaximumFuer((byte)NpcArt.Mensch, new KultivierungDaten()));
    }

    [Fact]
    public void Faehigkeiten_gelten_erst_ab_ihrer_Stufe()
    {
        var unschuldig = Charakterzuege.ZUG_WIRKUNG[(int)Charakterzug.Unschuldiger];
        Assert.False(Charakterzuege.Hat(unschuldig.TiereVertrauen, new KultivierungDaten { Charakterzug = 1, Stufe = 2 }));
        Assert.True(Charakterzuege.Hat(unschuldig.TiereVertrauen, new KultivierungDaten { Charakterzug = 1, Stufe = 3 }));
    }

    [Fact]
    public void Wirkungstabelle_hat_einen_Eintrag_je_Zug()
    {
        Assert.Equal(Charakterzuege.CHARAKTERZUEGE + 1, Charakterzuege.ZUG_WIRKUNG.Length);
        Assert.Equal(Charakterzuege.CHARAKTERZUEGE + 1, Charakterzuege.MENSCH_ZUG_PROFIL.Length);
        Assert.Equal(Charakterzuege.CHARAKTERZUEGE, Enum.GetValues<Charakterzug>().Length - 1);
    }
}
