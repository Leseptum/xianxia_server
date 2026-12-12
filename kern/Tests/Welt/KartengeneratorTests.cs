using Xianxia.Welt;
using Xunit;

namespace Xianxia.Tests.Welt;

public class KartengeneratorTests
{
    private const int KLEIN = 96;

    private static GeneratorParameter Mit(Func<GeneratorParameter, GeneratorParameter> aendern) =>
        aendern(Kartengenerator.StandardParameter());

    private static int[] BiomZaehlen(byte[] kacheln)
    {
        var n = new int[Gelaende.BIOM_MAX + 1];
        for (int o = 0; o < kacheln.Length; o += Kartengenerator.BYTES_PRO_KACHEL) n[kacheln[o]]++;
        return n;
    }

    // Gleicher Wert wie in web_client/src/kartengenerator.test.ts und im Init-Log des Servers: TS und C#
    // erzeugen dieselben Bytes. Ändert sich der Generator, beide Seiten anpassen und hier nachziehen.
    [Fact]
    public void Standardkarte_hat_die_gepinnte_Pruefsumme_wie_TypeScript()
    {
        var (kacheln, hoehen) = Kartengenerator.KarteGenerieren(Kartengenerator.StandardParameter(), Karte.WELT_BREITE, Karte.WELT_HOEHE);
        Assert.Equal(Karte.KACHELN * Kartengenerator.BYTES_PRO_KACHEL, kacheln.Length);
        Assert.Equal(Karte.KACHELN, hoehen.Length);
        Assert.Equal("fdc0f257", Kartengenerator.KachelPruefsumme(kacheln).ToString("x8"));
    }

    [Fact]
    public void Ist_deterministisch_und_haengt_vom_Seed_ab()
    {
        var a = Kartengenerator.KarteGenerieren(Mit(p => { p.Seed = 5; return p; }), KLEIN, KLEIN).Kacheln;
        var b = Kartengenerator.KarteGenerieren(Mit(p => { p.Seed = 5; return p; }), KLEIN, KLEIN).Kacheln;
        var c = Kartengenerator.KarteGenerieren(Mit(p => { p.Seed = 6; return p; }), KLEIN, KLEIN).Kacheln;
        Assert.Equal(Kartengenerator.KachelPruefsumme(a), Kartengenerator.KachelPruefsumme(b));
        Assert.NotEqual(Kartengenerator.KachelPruefsumme(a), Kartengenerator.KachelPruefsumme(c));
    }

    [Fact]
    public void Liefert_nur_gueltige_Biome_und_Ressourcen()
    {
        var kacheln = Kartengenerator.KarteGenerieren(Mit(p => { p.Seed = 11; p.Fluesse = 10; return p; }), KLEIN, KLEIN).Kacheln;
        for (int o = 0; o < kacheln.Length; o += Kartengenerator.BYTES_PRO_KACHEL)
        {
            Assert.InRange(kacheln[o], 0, Gelaende.BIOM_MAX);
            Assert.InRange(kacheln[o + 1], 0, 8); // Kräuter
            Assert.InRange(kacheln[o + 2], 0, 5); // Spirit Stones
            Assert.InRange(kacheln[o + 3], 0, 6); // Holz
            Assert.InRange(kacheln[o + 4], 0, 4); // Erz
            if (kacheln[o] == (byte)Biom.Wasser)
                Assert.Equal(0, kacheln[o + 1] + kacheln[o + 2] + kacheln[o + 3] + kacheln[o + 4]);
        }
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.3)]
    [InlineData(0.6)]
    public void Meer_entspricht_dem_Wasseranteil(double wasserAnteil)
    {
        var kacheln = Kartengenerator.KarteGenerieren(Mit(p => { p.WasserAnteil = wasserAnteil; p.Fluesse = 0; return p; }), KLEIN, KLEIN).Kacheln;
        double anteil = BiomZaehlen(kacheln)[(int)Biom.Wasser] / (double)(KLEIN * KLEIN);
        Assert.InRange(anteil, wasserAnteil - 0.01, wasserAnteil + 0.03);
    }

    [Fact]
    public void Kein_Wasser_bei_Wasseranteil_null()
    {
        var kacheln = Kartengenerator.KarteGenerieren(Mit(p => { p.WasserAnteil = 0; p.Oktaven = 1; p.Fluesse = 0; p.InselFalloff = 0; return p; }), 32, 32).Kacheln;
        Assert.Equal(0, BiomZaehlen(kacheln)[(int)Biom.Wasser]);
    }
}
