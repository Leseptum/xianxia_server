using Xianxia.Welt;
using Xianxia.Welt.Wege;
using Xunit;
using static Xianxia.Welt.Karte;

namespace Xianxia.Tests.Welt;

public class KarteTests
{
    [Fact]
    public void KachelId_faltet_Karte_und_Index()
    {
        ulong id = KachelId(7, 3, 2);
        Assert.Equal(7u, KarteVonKachel(id));
        Assert.Equal((uint)(3 + 2 * WELT_BREITE), (uint)id);
        Assert.NotEqual(KachelId(1, 0, 0), KachelId(2, 0, 0));
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(0, 0, 3, 1, 3)]
    [InlineData(5, 5, 2, 9, 4)]
    public void Cheb_ist_Tschebyschew(int ax, int ay, int bx, int by, int erwartet) =>
        Assert.Equal(erwartet, Cheb(ax, ay, bx, by));
}

public class GelaendeTests
{
    [Fact]
    public void Nur_Wasser_und_Fels_sind_unbegehbar()
    {
        for (byte b = 0; b <= Gelaende.BODEN_MAX; b++)
        {
            bool erwartet = b != (byte)Boden.Wasser && b != (byte)Boden.Fels;
            Assert.Equal(erwartet, Gelaende.BodenBegehbar(b));
        }
    }

    [Theory]
    [InlineData(Biom.Wasser, Boden.Wasser)]
    [InlineData(Biom.Strand, Boden.Sand)]
    [InlineData(Biom.Ebene, Boden.Gras)]
    [InlineData(Biom.Wald, Boden.Waldboden)]
    [InlineData(Biom.Berg, Boden.Fels)]
    [InlineData(Biom.Schnee, Boden.Schnee)]
    [InlineData(Biom.Wueste, Boden.Sand)]
    [InlineData(Biom.Sumpf, Boden.Schlamm)]
    public void Startboden_je_Biom(Biom biom, Boden boden) => Assert.Equal((byte)boden, Gelaende.BodenFuerBiom((byte)biom));

    [Fact]
    public void Ressourcen_Tabellen_decken_alle_Boeden_ab()
    {
        Assert.Equal(Gelaende.BODEN_MAX + 1, Gelaende.KRAEUTER_MAX.Length);
        Assert.Equal(Gelaende.BODEN_MAX + 1, Gelaende.HOLZ_MAX.Length);
        Assert.Equal(0, Gelaende.KraeuterMax((byte)Boden.Erde));      // kahlgefressen: nichts wächst
        Assert.Equal(0, Gelaende.KraeuterMax((byte)Boden.Hasenbau));  // Baue tragen nichts
        Assert.Equal(0, Gelaende.KraeuterMax(200));                  // unbekannter Boden
    }
}

public class SimZeitTests
{
    [Fact]
    public void Tickintervall_folgt_dem_Zeitraffer_und_wird_begrenzt()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), SimZeit.TickIntervall(1));
        Assert.Equal(TimeSpan.FromMilliseconds(200), SimZeit.TickIntervall(5));
        Assert.Equal(SimZeit.TickIntervall(SimZeit.ZEITRAFFER_MAX), SimZeit.TickIntervall(255));
        Assert.Equal(SimZeit.TickIntervall(1), SimZeit.TickIntervall(0));
    }

    [Fact]
    public void Geparkte_Faelligkeit_kommt_beim_Fortsetzen_mit_Restzeit_zurueck()
    {
        long pause = 1_000 * SimZeit.US_PRO_S, faellig = pause + 30 * SimZeit.US_PRO_S;
        long geparkt = SimZeit.Parken(faellig, pause);
        Assert.True(geparkt > SimZeit.PARK_US / 2); // liegt weit in der Zukunft
        long jetzt = pause + 500 * SimZeit.US_PRO_S;
        Assert.Equal(jetzt + 30 * SimZeit.US_PRO_S, SimZeit.Fortsetzen(geparkt, jetzt, jetzt - pause));
        // Nicht geparkte Zeilen werden um die Pausendauer verschoben.
        Assert.Equal(faellig + 500 * SimZeit.US_PRO_S, SimZeit.Fortsetzen(faellig, jetzt, 500 * SimZeit.US_PRO_S));
    }

    [Fact]
    public void ImTakt_staffelt_die_NPCs_gleichmaessig()
    {
        var proTick = new int[10];
        for (ulong npc = 1; npc <= 100; npc++)
        for (ulong tick = 0; tick < 10; tick++)
            if (SimZeit.ImTakt(npc, tick, 10)) proTick[tick]++;
        Assert.All(proTick, n => Assert.Equal(10, n)); // jeder NPC genau einmal pro 10 Ticks, je 10 pro Tick
    }
}

public class RasterTests
{
    [Fact]
    public void Umgebung_findet_Eintraege_in_beruehrten_Zellen()
    {
        var r = new Raster();
        r.Hinzufuegen(1, 10, 10);
        r.Hinzufuegen(2, 100, 100);
        r.Hinzufuegen(3, 12, 9);
        var nah = r.Umgebung(10, 10, 3).ToList();
        Assert.Contains(1, nah);
        Assert.Contains(3, nah);
        Assert.DoesNotContain(2, nah);

        r.Verschieben(2, 100, 100, 11, 11);
        Assert.Contains(2, r.Umgebung(10, 10, 3));
        r.Entfernen(1, 10, 10);
        Assert.DoesNotContain(1, r.Umgebung(10, 10, 3));
    }

    [Fact]
    public void Zellen_am_Rand_werden_geklemmt()
    {
        Assert.Equal(0, Raster.Zx(-5));
        Assert.Equal(WELT_BREITE / Raster.ZELLE - 1, Raster.Zx(WELT_BREITE + 20));
    }
}

public class SchritteTests
{
    private static byte[] Gras()
    {
        var b = new byte[KACHELN];
        Array.Fill(b, (byte)Boden.Gras);
        return b;
    }

    [Fact]
    public void Unbekannter_Boden_ist_begehbar_Kartenrand_nicht()
    {
        var b = Gras();
        b[Index(5, 5)] = Gelaende.BODEN_UNBEKANNT;
        Assert.True(Schritte.Begehbar(b, 5, 5));
        Assert.False(Schritte.Begehbar(b, -1, 5));
        Assert.False(Schritte.Begehbar(b, 5, WELT_HOEHE));
    }

    [Fact]
    public void Belegte_Kachel_ist_nicht_frei_ausser_ohne_Belegung()
    {
        var b = Gras();
        var belegt = new byte[KACHELN];
        Schritte.Belegen(belegt, 4, 4);
        Assert.False(Schritte.Frei(b, belegt, 4, 4));
        Assert.True(Schritte.Frei(b, null, 4, 4));
        Schritte.Freigeben(belegt, 4, 4);
        Assert.True(Schritte.Frei(b, belegt, 4, 4));
    }

    [Fact]
    public void Annaehern_verkuerzt_immer_den_Abstand()
    {
        var b = Gras();
        Assert.True(Schritte.SchrittRichtung(b, null, 10, 10, 20, 10, weg: false, out short nx, out short ny));
        Assert.Equal(9, Cheb(nx, ny, 20, 10));
    }

    [Fact]
    public void Flucht_entfernt_sich_oder_weicht_seitlich_aus()
    {
        var b = Gras();
        Assert.True(Schritte.SchrittRichtung(b, null, 10, 10, 12, 10, weg: true, out short nx, out short ny));
        Assert.Equal(3, Cheb(nx, ny, 12, 10));
    }

    [Fact]
    public void Mauer_blockiert_den_gierigen_Schritt()
    {
        var b = Gras();
        for (int y = 5; y <= 15; y++) b[Index(11, y)] = (byte)Boden.Fels;
        Assert.False(Schritte.SchrittRichtung(b, null, 10, 10, 20, 10, weg: false, out _, out _));
    }

    [Fact]
    public void Zufallsschritt_nur_auf_freie_Nachbarn()
    {
        var b = Gras();
        var belegt = new byte[KACHELN];
        // Alles um (10,10) zu, außer (11,11).
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
            if (dx != 0 || dy != 0) b[Index(10 + dx, 10 + dy)] = (byte)Boden.Wasser;
        b[Index(11, 11)] = (byte)Boden.Gras;
        var rng = new Random(3);
        for (int i = 0; i < 20; i++)
        {
            Assert.True(Schritte.ZufaelligerSchritt(rng, b, belegt, 10, 10, out short nx, out short ny));
            Assert.Equal((11, 11), ((int)nx, (int)ny));
        }
        Schritte.Belegen(belegt, 11, 11);
        Assert.False(Schritte.ZufaelligerSchritt(rng, b, belegt, 10, 10, out _, out _));
    }
}

public class WegfindungTests
{
    private static byte[] MitMauer(int mauerX, int von, int bis)
    {
        var b = new byte[KACHELN];
        Array.Fill(b, (byte)Boden.Gras);
        for (int y = von; y <= bis; y++) b[Index(mauerX, y)] = (byte)Boden.Fels;
        return b;
    }

    [Fact]
    public void AStern_findet_den_Umweg_um_eine_Mauer()
    {
        var b = MitMauer(15, 0, 30);
        var a = new AStern();
        var pfad = a.Suchen(b, 10, 10, 20, 10, stopp: 1, knotenMax: 4000, out int knoten);
        Assert.NotNull(pfad);
        Assert.True(knoten > 0);
        // Jeder Wegpunkt ist begehbar und ein Schritt vom vorigen entfernt; das Ende liegt am Ziel.
        int px = 10, py = 10;
        for (int w = 0; w < pfad!.Length / 2; w++)
        {
            int x = pfad[2 * w], y = pfad[2 * w + 1];
            Assert.True(Schritte.Begehbar(b, x, y));
            Assert.Equal(1, Cheb(px, py, x, y));
            px = x; py = y;
        }
        Assert.True(Cheb(px, py, 20, 10) <= 1);
        Assert.True(pfad.Length / 2 >= 21); // muss um das Mauerende bei y = 30 herum
    }

    [Fact]
    public void AStern_gibt_bei_erschoepftem_Knotenbudget_auf()
    {
        var b = MitMauer(15, 0, 200);
        var a = new AStern();
        Assert.Null(a.Suchen(b, 10, 10, 20, 10, 1, knotenMax: 50, out int knoten));
        Assert.Equal(50, knoten);
    }

    [Fact]
    public void Landstuecke_trennen_was_Wasser_trennt()
    {
        var b = new byte[KACHELN];
        Array.Fill(b, (byte)Boden.Gras);
        for (int y = 0; y < WELT_HOEHE; y++) b[Index(100, y)] = (byte)Boden.Wasser; // durchgehender Fluss
        var stuecke = Landstuecke.Berechnen(b);
        Assert.Equal(0, stuecke[Index(100, 50)]);
        Assert.NotEqual(stuecke[Index(50, 50)], stuecke[Index(150, 50)]);
        Assert.Equal(stuecke[Index(0, 0)], stuecke[Index(99, 255)]);
        Assert.False(Landstuecke.ZielImLandstueck(stuecke, 50, 50, 150, 50, stopp: 1));
        Assert.False(Landstuecke.ZielImLandstueck(stuecke, 50, 50, 101, 50, stopp: 1)); // nur jenseits des Flusses
        Assert.True(Landstuecke.ZielImLandstueck(stuecke, 50, 50, 100, 50, stopp: 1)); // Feld daneben gehört dazu
    }

    [Fact]
    public void Diagonale_Luecke_verbindet_Landstuecke()
    {
        var b = new byte[KACHELN];
        Array.Fill(b, (byte)Boden.Gras);
        for (int y = 0; y < WELT_HOEHE; y++) b[Index(100, y)] = (byte)Boden.Wasser;
        b[Index(100, 40)] = (byte)Boden.Gras; // Furt
        var stuecke = Landstuecke.Berechnen(b);
        Assert.Equal(stuecke[Index(50, 50)], stuecke[Index(150, 50)]);
    }
}
