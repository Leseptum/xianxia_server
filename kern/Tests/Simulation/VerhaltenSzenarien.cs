using Xianxia.Simulation;
using Xianxia.Tests.Hilfen;
using Xianxia.Welt;
using Xunit;
using static Xianxia.Welt.Karte;
using static Xianxia.Welt.SimZeit;

namespace Xianxia.Tests.Simulation;

// Verhalten einzelner NPCs über einen oder wenige Ticks, auf einer offenen Graskarte.
public class VerhaltenSzenarien
{
    [Fact]
    public void Hase_flieht_vor_dem_Wolf()
    {
        var t = new TestKarte();
        var wolf = t.Npc(NpcArt.Wolf, 128, 128);
        var hase = t.Npc(NpcArt.Hase, 131, 128);
        var k = t.Ticken()!;
        Assert.Equal((byte)Aktion.Flucht, k.Aktionen[k.IndexVonId[hase]]);
        Assert.True(TestKarte.Abstand(t.N(hase), t.N(wolf)) > 3);
    }

    [Fact]
    public void Hungriger_Wolf_jagt_und_reisst_den_Hasen_und_wird_satt()
    {
        var t = new TestKarte();
        var wolf = t.Npc(NpcArt.Wolf, 128, 128);
        var hase = t.Npc(NpcArt.Hase, 132, 128);
        t.Hungrig(wolf);
        Assert.True(t.TickenBis(() => !t.Lebt(hase), 60), "der Hase sollte erschöpfen und gerissen werden");
        Assert.Equal(t.Jetzt, t.Z(wolf).LetzteMahlzeitUs);
        Assert.Equal(1, Statistik.Zaehler(t.Sp, TestKarte.MAP).Gerissen[(int)NpcArt.Hase]);
    }

    [Fact]
    public void Wolf_sieht_Beute_im_Wald_erst_aus_der_Naehe()
    {
        var t = new TestKarte();
        t.Rechteck(130, 120, 140, 136, Boden.Waldboden);
        var wolf = t.Npc(NpcArt.Wolf, 128, 128);
        var hase = t.Npc(NpcArt.Hase, 133, 128); // 5 Felder, im Wald
        t.Hungrig(wolf);
        var k = t.Laden()!;
        var p = Arten.NPC_VERHALTEN[(int)NpcArt.Wolf];
        Assert.False(Kampf.NaechstesZiel(k, k.IndexVonId[wolf], p.BeuteMaske, false, p.Wahrnehmungsradius, deckung: true).Gefunden);
        Assert.True(Kampf.NaechstesZiel(k, k.IndexVonId[wolf], p.BeuteMaske, false, p.Wahrnehmungsradius, deckung: false).Gefunden);
    }

    [Fact]
    public void Satter_Wolf_jagt_nicht()
    {
        var t = new TestKarte();
        t.Npc(NpcArt.Wolf, 128, 128);
        var hase = t.Npc(NpcArt.Hase, 135, 128);
        t.Ticken(20);
        Assert.True(t.Lebt(hase));
    }

    [Fact]
    public void Rudel_teilt_die_Beute_jeder_bekommt_einen_Teil()
    {
        var t = new TestKarte();
        var a = t.Npc(NpcArt.Wolf, 128, 128, gruendet: true);
        var b = t.Npc(NpcArt.Wolf, 126, 128, gruppe: a);
        var hase = t.Npc(NpcArt.Hase, 129, 128); // steht neben a; a handelt zuerst
        t.Hungrig(a);
        t.Hungrig(b);
        t.Ticken();
        Assert.False(t.Lebt(hase));
        long voll = Arten.NPC_VERHALTEN[(int)NpcArt.Wolf].HungrigNachS * US_PRO_S;
        Assert.Equal(t.Jetzt - voll + voll / 2, t.Z(a).LetzteMahlzeitUs); // halbe Mahlzeit für jeden der beiden
        Assert.Equal(t.Jetzt - voll + voll / 2, t.Z(b).LetzteMahlzeitUs);
    }

    [Fact]
    public void Hase_frisst_Kraut_kahles_Gras_wird_Erde_und_erholt_sich_spaeter()
    {
        var t = new TestKarte();
        t.Setze(128, 128, Boden.Gras, kraeuter: 1);
        var hase = t.Npc(NpcArt.Hase, 128, 128);
        t.Hungrig(hase);
        var k = t.Ticken()!;
        Assert.Equal((byte)Aktion.Fressen, k.Aktionen[k.IndexVonId[hase]]);
        Assert.Equal(0, t.KraeuterBei(128, 128));
        Assert.Equal((byte)Boden.Erde, t.BodenBei(128, 128));
        ulong tile = KachelId(TestKarte.MAP, 128, 128);
        Assert.Equal(t.Jetzt + Regeln.ERDE_ERHOLUNG_S * US_PRO_S, t.Welt.Erholung[tile]);
        Assert.True(t.Welt.Nachwuchs.ContainsKey(tile));
        Assert.Equal(t.Jetzt, t.Z(hase).LetzteMahlzeitUs);
        Assert.Contains((Index(128, 128), (byte)Boden.Erde), k.BodenAenderungen);
    }

    [Fact]
    public void Waldboden_und_geschontes_Gras_veroeden_nicht()
    {
        var t = new TestKarte();
        t.Setze(100, 100, Boden.Waldboden, kraeuter: 1);
        t.Setze(150, 150, Boden.Gras, kraeuter: 1);
        t.Welt.Schonung.Add(KachelId(TestKarte.MAP, 150, 150));
        var a = t.Npc(NpcArt.Hase, 100, 100);
        var b = t.Npc(NpcArt.Hase, 150, 150);
        t.Hungrig(a);
        t.Hungrig(b);
        t.Ticken();
        Assert.Equal((byte)Boden.Waldboden, t.BodenBei(100, 100));
        Assert.Equal((byte)Boden.Gras, t.BodenBei(150, 150));
        Assert.Equal(0, t.KraeuterBei(150, 150));
        Assert.Empty(t.Welt.Erholung);
    }

    [Fact]
    public void Hungriger_Hase_laeuft_zu_Kraeutern_in_der_Naehe()
    {
        var t = new TestKarte();
        t.Setze(131, 128, Boden.Gras, kraeuter: 2);
        var hase = t.Npc(NpcArt.Hase, 128, 128);
        t.Hungrig(hase);
        var k = t.Ticken()!;
        Assert.Equal((byte)Aktion.FutterSuche, k.Aktionen[k.IndexVonId[hase]]);
        Assert.Equal(129, t.N(hase).PosX);
        Assert.True(t.TickenBis(() => t.KraeuterBei(131, 128) < 2, 5));
    }

    [Fact]
    public void Ohne_Futter_verhungert_ein_NPC()
    {
        var t = new TestKarte();
        var hase = t.Npc(NpcArt.Hase, 128, 128);
        t.Zustand(hase, z => z with { LetzteMahlzeitUs = t.Jetzt - (Arten.NPC_VERHALTEN[0].VerhungertNachS + 10) * US_PRO_S });
        t.Ticken(Regeln.TOD_TAKT); // jeder NPC wird einmal pro TOD_TAKT geprüft
        Assert.False(t.Lebt(hase));
        Assert.Equal(1, Statistik.Zaehler(t.Sp, TestKarte.MAP).Verhungert[(int)NpcArt.Hase]);
    }

    [Fact]
    public void Umweg_um_eine_Felswand_fuehrt_zum_Bau()
    {
        var t = new TestKarte();
        t.Rechteck(60, 80, 60, 120, Boden.Fels); // Wand zwischen Hase und Bau
        var hase = t.Npc(NpcArt.Hase, 50, 100, gruendet: true);
        t.Erwachsen(hase);
        t.Zustand(hase, z => z with { LetzteMahlzeitUs = t.Jetzt + 100_000 * US_PRO_S }); // bleibt satt
        t.Setze(70, 100, Boden.Hasenbau);
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = hase, MapId = TestKarte.MAP, Art = (byte)NpcArt.Hase, X = 70, Y = 100 });
        Assert.True(t.TickenBis(() => Baue.ChebZumBau(t.N(hase).PosX, t.N(hase).PosY, 70, 100, 0) <= Regeln.BAU_RADIUS, 200));
        Assert.True(t.Sp.VerhaltenZaehler[TestKarte.MAP].UmwegGefunden[(int)NpcArt.Hase] > 0);
    }

    [Fact]
    public void Ziel_hinter_dem_Meer_wird_ohne_AStern_als_unerreichbar_erkannt()
    {
        var t = new TestKarte();
        t.Rechteck(60, 0, 62, WELT_HOEHE - 1, Boden.Wasser); // trennt die Karte vollständig
        var hase = t.Npc(NpcArt.Hase, 50, 100, gruendet: true);
        t.Erwachsen(hase);
        t.Zustand(hase, z => z with { LetzteMahlzeitUs = t.Jetzt + 100_000 * US_PRO_S });
        t.Setze(70, 100, Boden.Hasenbau);
        t.Welt.BauEinfuegen(new BauDaten { GruppeId = hase, MapId = TestKarte.MAP, Art = (byte)NpcArt.Hase, X = 70, Y = 100 });
        t.Ticken(20);
        var v = t.Sp.VerhaltenZaehler[TestKarte.MAP];
        Assert.True(v.UmwegKeiner[(int)NpcArt.Hase] > 0);
        Assert.Equal(0, v.UmwegKnoten[(int)NpcArt.Hase]); // Landstück-Prüfung spart die Suche
        Assert.True(t.N(hase).PosX < 60);
    }
}

// Alarm und Verteidigung: Angriffe von Spielern und NPCs lösen den Gruppenalarm aus.
public class KampfSzenarien
{
    [Fact]
    public void Rudel_verteidigt_ein_angegriffenes_Mitglied_gegen_den_Spieler()
    {
        var t = new TestKarte();
        var a = t.Npc(NpcArt.Wolf, 128, 128, gruendet: true);
        var b = t.Npc(NpcArt.Wolf, 124, 128, gruppe: a);
        t.Welt.Spieler[42] = new SpielerDaten { PlayerId = 42, MapId = TestKarte.MAP, Name = "Test", PosX = 129, PosY = 128, Hp = 100, HpMaximum = 100 };
        // Wie der Reducer Angreifen: das Opfer merkt sich den Spieler als Feind.
        t.Zustand(a, z => z with { FeindSpielerId = 42, FeindBisUs = t.Jetzt + Regeln.ALARM_S * US_PRO_S });
        var k = t.Ticken()!;
        Assert.Equal((byte)Aktion.AlarmAngriff, k.Aktionen[k.IndexVonId[a]]);
        Assert.Equal((byte)Aktion.AlarmAngriff, k.Aktionen[k.IndexVonId[b]]);
        Assert.True(t.Welt.Spieler[42].Hp < 100);
        Assert.True(TestKarte.Abstand(t.N(b), t.N(a)) < 4); // b ist herangesprintet
    }

    [Fact]
    public void Spieler_bei_null_HP_respawnt_mit_halbem_Qi()
    {
        var t = new TestKarte();
        var a = t.Npc(NpcArt.Wolf, 128, 128);
        t.Welt.Spieler[42] = new SpielerDaten { PlayerId = 42, MapId = TestKarte.MAP, Name = "Test", PosX = 129, PosY = 128, Hp = 5, HpMaximum = 100, Qi = 80 };
        t.Zustand(a, z => z with { FeindSpielerId = 42, FeindBisUs = t.Jetzt + Regeln.ALARM_S * US_PRO_S });
        t.Ticken();
        var s = t.Welt.Spieler[42];
        Assert.Equal(100, s.Hp);
        Assert.Equal(40UL, s.Qi);
        Assert.Equal(1u, s.Tode);
        Assert.Equal((WELT_BREITE / 2, WELT_HOEHE / 2), ((int)s.PosX, (int)s.PosY));
    }

    [Fact]
    public void Verletzter_NPC_merkt_sich_den_Angreifer_als_Feind()
    {
        var t = new TestKarte();
        var mensch = t.Npc(NpcArt.Mensch, 128, 128);
        var wolf = t.Npc(NpcArt.Wolf, 129, 128);
        var k = t.Laden()!;
        Kampf.NpcGreiftNpcAn(k, k.IndexVonId[wolf], k.IndexVonId[mensch], t.Jetzt);
        int i = k.IndexVonId[mensch];
        Assert.Equal(50 - 20, k.Npcs[i].Hp);
        Assert.Equal(wolf, k.Zustand[i].FeindNpcId);
        Assert.Contains(i, k.Angegriffen); // Helden sehen den Angriff noch im selben Tick
    }
}
