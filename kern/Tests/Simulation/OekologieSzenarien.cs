using Xianxia.Simulation;
using Xianxia.Tests.Hilfen;
using Xianxia.Welt;
using Xunit;
using static Xianxia.Welt.Karte;
using static Xianxia.Welt.SimZeit;

namespace Xianxia.Tests.Simulation;

// Baue, Fortpflanzung, Gruppen - die Regeln, die in den Gehege-Versuchen die Bestände stabil halten.
public class OekologieSzenarien
{
    private static List<ulong> Herde(TestKarte t, int anzahl, int x, int y, Boden? boden = null)
    {
        var ids = new List<ulong>();
        ulong gruender = t.Npc(NpcArt.Hase, x, y, gruendet: true);
        ids.Add(gruender);
        for (int i = 1; i < anzahl; i++) ids.Add(t.Npc(NpcArt.Hase, x + i, y, gruppe: gruender));
        return ids;
    }

    [Fact]
    public void Gruppe_ohne_Bau_graebt_einen_auf_Gras()
    {
        var t = new TestKarte();
        var herde = Herde(t, 3, 128, 128);
        t.Ticken();
        var bau = Assert.Single(t.Welt.Baue.Values);
        Assert.Equal(herde[0], bau.GruppeId);
        Assert.Equal((byte)Boden.Hasenbau, t.BodenBei(bau.X, bau.Y));
        Assert.Equal(1, t.Sp.VerhaltenZaehler[TestKarte.MAP].BaueGegraben[(int)NpcArt.Hase]);
    }

    [Fact]
    public void Bauplatz_haelt_den_Mindestabstand_zu_Bauen_derselben_Art()
    {
        var boeden = new byte[KACHELN];
        Array.Fill(boeden, (byte)Boden.Gras);
        boeden[Index(10, 10)] = (byte)Boden.Hasenbau;
        var hase = Arten.NPC_VERHALTEN[(int)NpcArt.Hase];
        Assert.False(Baue.BauplatzFrei(boeden, 14, 10, hase)); // 4 < BauAbstand 5
        Assert.True(Baue.BauplatzFrei(boeden, 15, 10, hase));
        boeden[Index(15, 10)] = (byte)Boden.Sand;
        Assert.False(Baue.BauplatzFrei(boeden, 15, 10, hase)); // nur auf Gras
        var mensch = Arten.NPC_VERHALTEN[(int)NpcArt.Mensch];
        Assert.False(Baue.BauplatzFrei(boeden, WELT_BREITE - 1, 50, mensch)); // Langhaus ragt über den Rand
    }

    [Fact]
    public void Paarung_am_Bau_zeugt_einen_Wurf()
    {
        var t = new TestKarte();
        var herde = Herde(t, 2, 128, 128);
        foreach (var id in herde) t.Erwachsen(id);
        t.Setze(128, 129, Boden.Hasenbau);
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = herde[0], MapId = TestKarte.MAP, Art = 0, X = 128, Y = 129 });
        t.Ticken(Regeln.FORTPFLANZUNG_TAKT);
        int wurf = Arten.NPC_VERHALTEN[(int)NpcArt.Hase].Wurfgroesse;
        Assert.Equal(2 + wurf, t.Anzahl(NpcArt.Hase));
        // Die Jungen gehören zur Gruppe der Eltern; beide Eltern haben wieder Wartezeit.
        Assert.All(t.Welt.Zustaende.Values, z => Assert.Equal(herde[0], z.GruppeId));
        Assert.All(herde, id => Assert.False(Regeln.Fortpflanzungsbereit(Arten.NPC_VERHALTEN[0], t.Z(id), t.Jetzt)));
    }

    [Fact]
    public void Ohne_Bau_kein_Nachwuchs()
    {
        var t = new TestKarte(Boden.Sand); // Hasen graben nur auf Gras
        var herde = Herde(t, 2, 128, 128);
        foreach (var id in herde) t.Erwachsen(id);
        t.Ticken(Regeln.FORTPFLANZUNG_TAKT);
        Assert.Equal(2, t.Anzahl(NpcArt.Hase));
        Assert.True(t.Sp.VerhaltenZaehler[TestKarte.MAP].PaarungOhneBau[(int)NpcArt.Hase] > 0);
    }

    [Fact]
    public void Bau_einer_ausgestorbenen_Gruppe_zerfaellt_zu_Gras()
    {
        var t = new TestKarte();
        t.Npc(NpcArt.Hase, 10, 10); // irgendein NPC, damit die Karte tickt
        t.Setze(128, 128, Boden.Hasenbau);
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = 999, MapId = TestKarte.MAP, Art = 0, X = 128, Y = 128 });
        t.Ticken();
        Assert.Empty(t.Welt.Baue);
        Assert.Equal((byte)Boden.Gras, t.BodenBei(128, 128));
        Assert.True(t.Welt.Nachwuchs.ContainsKey(KachelId(TestKarte.MAP, 128, 128)));
    }

    [Fact]
    public void Langhaus_mit_halb_uebermalter_Kachel_zerfaellt_die_andere_Haelfte_wird_Gras()
    {
        var t = new TestKarte();
        var mensch = t.Npc(NpcArt.Mensch, 100, 100, gruendet: true);
        t.Setze(128, 128, Boden.Langhaus);
        t.Setze(129, 128, Boden.Sand); // vom Editor übermalt
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = mensch, MapId = TestKarte.MAP, Art = (byte)NpcArt.Mensch, X = 128, Y = 128 });
        t.Ticken();
        Assert.Empty(t.Welt.Baue);
        Assert.Equal((byte)Boden.Gras, t.BodenBei(128, 128));
        Assert.Equal((byte)Boden.Sand, t.BodenBei(129, 128));
    }

    [Fact]
    public void Volle_Gruppe_teilt_sich_die_Juengeren_ziehen_aus()
    {
        var t = new TestKarte();
        var herde = Herde(t, 6, 128, 128); // TeilenAb 6
        for (int i = 0; i < herde.Count; i++)
        {
            int alter = 600 - i * 50; // jüngere hinten
            t.Zustand(herde[i], z => z with { GeburtUs = t.Jetzt - alter * US_PRO_S });
        }
        t.Ticken();
        var gruppen = t.Welt.Zustaende.Values.GroupBy(z => z.GruppeId).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(2, gruppen.Count);
        Assert.Equal(3, gruppen[herde[0]]);           // Gründer bleibt mit den Älteren
        Assert.Equal(3, gruppen[herde[3]]);           // ältestes der Gehenden gründet
        Assert.Equal(herde[3], t.Z(herde[5]).GruppeId);
        Assert.Equal(herde[3], t.N(herde[5]).GruppeId); // Npc-Spiegel nachgezogen
    }

    [Fact]
    public void Einzelgaenger_finden_sich_zu_einer_Herde_zusammen()
    {
        var t = new TestKarte();
        var a = t.Npc(NpcArt.Hase, 128, 128);
        var b = t.Npc(NpcArt.Hase, 130, 128);
        t.Ticken(Regeln.GRUPPEN_TAKT);
        Assert.NotEqual(0UL, t.Z(a).GruppeId);
        Assert.Equal(t.Z(a).GruppeId, t.Z(b).GruppeId);
    }

    [Fact]
    public void Wolf_braucht_Risse_fuer_Nachwuchs()
    {
        // Ohne Risse liegt die Wartezeit des Wolfs über einem erwachsenen Leben - jeder Riss verkürzt sie.
        var wolf = Arten.NPC_VERHALTEN[(int)NpcArt.Wolf];
        Assert.True(wolf.ReproCooldownS > wolf.LebensdauerS * (1 - Arten.ERWACHSEN_ANTEIL));
        var t = new TestKarte();
        var a = t.Npc(NpcArt.Wolf, 128, 128);
        t.Erwachsen(a);
        t.Zustand(a, z => z with { LetzteFortpflanzungUs = t.Jetzt });
        var hase = t.Npc(NpcArt.Hase, 129, 128);
        t.Hungrig(a);
        t.Ticken();
        Assert.False(t.Lebt(hase));
        Assert.Equal(t.Jetzt - 1 * US_PRO_S - wolf.RissBonusS * US_PRO_S, t.Z(a).LetzteFortpflanzungUs);
    }
}

// Infrastruktur der Simulation, die das Modul voraussetzt.
public class TickVertraege
{
    [Fact]
    public void Simulation_veraendert_geteilte_Cache_Arrays_nie()
    {
        var t = new TestKarte();
        t.Setze(128, 128, Boden.Gras, kraeuter: 1);
        var hase = t.Npc(NpcArt.Hase, 128, 128);
        t.Hungrig(hase);
        var boeden = (byte[])t.Welt.Boden.Clone();
        var kraeuter = (byte[])t.Welt.Kraeuter.Clone();
        var k = KartenZustand.Aufbauen(TestKarte.MAP, t.Welt.Npcs.Values.ToArray(), new(t.Welt.Zustaende), new(),
            boeden, kraeuter, t.Welt.Steine, terrainGeteilt: true, t.Jetzt, 1, t.Welt, t.Rng, t.Sp);
        Tick.Simulieren(k);
        Assert.Equal(1, kraeuter[Index(128, 128)]);
        Assert.Equal((byte)Boden.Gras, boeden[Index(128, 128)]);
        Assert.NotSame(kraeuter, k.Kraeuter);
        Assert.Equal(0, k.Kraeuter[Index(128, 128)]);
        Assert.Equal((byte)Boden.Erde, k.Boeden[Index(128, 128)]);
    }

    [Fact]
    public void NPC_ohne_Zustandszeile_wird_mit_verteiltem_Zustand_nachgeruestet()
    {
        var t = new TestKarte();
        var hase = t.Npc(NpcArt.Hase, 128, 128);
        t.Welt.Zustaende.Remove(hase);
        var k = t.Laden()!;
        Assert.True(k.ZustandNeu[0]);
        Assert.Equal(0, k.Zustand[0].LetzteFortpflanzungUs);
    }

    [Fact]
    public void NpcAnlegen_und_Entfernen_halten_alle_Zeilen_zusammen()
    {
        var t = new TestKarte();
        var gruender = t.Npc(NpcArt.Mensch, 10, 10, gruendet: true);
        Assert.Equal(gruender, t.N(gruender).GruppeId);
        Assert.Equal(gruender, t.Z(gruender).GruppeId);
        Assert.True(t.Welt.Kultivierung.ContainsKey(gruender)); // Menschen bekommen eine Kultivierung
        var hase = t.Npc(NpcArt.Hase, 12, 10);
        Assert.False(t.Welt.Kultivierung.ContainsKey(hase));

        t.Sp.NpcVergessen(0); // harmlos
        NpcLeben.NpcEntfernen(t.Welt, t.Sp, gruender);
        Assert.False(t.Welt.Npcs.ContainsKey(gruender));
        Assert.False(t.Welt.Zustaende.ContainsKey(gruender));
        Assert.False(t.Welt.Kultivierung.ContainsKey(gruender));
    }

    [Fact]
    public void Einblick_zeigt_die_Entscheidung_des_Ticks()
    {
        var t = new TestKarte();
        var wolf = t.Npc(NpcArt.Wolf, 128, 128);
        t.Npc(NpcArt.Hase, 133, 128);
        t.Hungrig(wolf);
        var k = t.Ticken()!;
        var e = Einblick.EinblickImTick(k, wolf)!.Value;
        Assert.Equal((byte)Aktion.Jagd, e.Aktion);
        Assert.True(e.HatZiel);
        Assert.True(e.Hungrig);
        Assert.Equal((byte)Ausdauer.Sprintet, e.Ausdauer);
        Assert.Null(Einblick.EinblickImTick(k, 12345));
    }

    [Fact]
    public void Minutenabschluss_liefert_die_Verlaufszeile_und_setzt_Zaehler_zurueck()
    {
        var t = new TestKarte();
        var hase = t.Npc(NpcArt.Hase, 128, 128);
        t.Zustand(hase, z => z with { LetzteMahlzeitUs = 0 });
        t.Ticken(Regeln.TOD_TAKT);
        t.Npc(NpcArt.Wolf, 10, 10);
        var k = t.Laden()!;
        var zeile = Statistik.MinuteAbschliessen(k, t.Jetzt);
        Assert.Equal(new List<int> { 0, 1, 0 }, zeile.Bestand);
        Assert.Equal(1, zeile.Verhungert[(int)NpcArt.Hase]);
        Assert.Equal(0, Statistik.Zaehler(t.Sp, TestKarte.MAP).Verhungert[(int)NpcArt.Hase]);
        Assert.Contains(t.Log.Zeilen, z => z.StartsWith("Oeko Karte 1: 1 NPCs [0,1,0]"));
    }

    [Fact]
    public void Leere_Karte_schreibt_genau_eine_Nullzeile()
    {
        var sp = new SimSpeicher(new TestLog());
        long minute = 60 * US_PRO_S;
        Assert.False(Statistik.NeueVerlaufsMinute(sp, 1, 10 * minute)); // erste Minute nach Publish: nicht schreiben
        Assert.True(Statistik.NeueVerlaufsMinute(sp, 1, 11 * minute));
        Assert.Null(Statistik.LeereKarteMinute(sp, 1, 11 * minute + 5));
        Assert.NotNull(Statistik.LeereKarteMinute(sp, 1, 12 * minute));
        Assert.Null(Statistik.LeereKarteMinute(sp, 1, 13 * minute)); // danach ruht der Verlauf
    }
}
