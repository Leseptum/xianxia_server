using Xianxia.Simulation;
using Xianxia.Welt;
using static Xianxia.Welt.Karte;
using static Xianxia.Welt.SimZeit;

namespace Xianxia.Tests.Hilfen;

// Szenario-Gerüst: eine Karte in der TestWelt plus derselbe Ablauf wie der NpcTick des Moduls -
// Zeilen laden (KartenZustand.Aufbauen, Kultivierung.Aufbereiten), Tick.Simulieren, zurückschreiben.
// Nachwachsen/Erholung (Modulteil) laufen hier nicht; die Tests setzen Kräuter direkt.
public sealed class TestKarte
{
    public const uint MAP = 1;
    public readonly TestWelt Welt = new(MAP);
    public readonly TestLog Log = new();
    public readonly SimSpeicher Sp;
    public readonly Random Rng;
    public long Jetzt = 1_000_000L * US_PRO_S; // beliebiger Startpunkt der Spieluhr
    public ulong TickNr;

    public TestKarte(Boden boden = Boden.Gras, byte kraeuter = 0, int seed = 1)
    {
        Sp = new SimSpeicher(Log);
        Rng = new Random(seed);
        Array.Fill(Welt.Boden, (byte)boden);
        Array.Fill(Welt.Kraeuter, kraeuter);
    }

    // ---- Gelände

    public void Setze(int x, int y, Boden boden, byte kraeuter = 0)
    {
        Welt.Boden[Index(x, y)] = (byte)boden;
        Welt.Kraeuter[Index(x, y)] = kraeuter;
    }

    public void Rechteck(int x0, int y0, int x1, int y1, Boden boden, byte kraeuter = 0)
    {
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++) Setze(x, y, boden, kraeuter);
    }

    public byte BodenBei(int x, int y) => Welt.Boden[Index(x, y)];
    public byte KraeuterBei(int x, int y) => Welt.Kraeuter[Index(x, y)];

    // ---- NPCs (über NpcLeben.NpcAnlegen, wie Editor und Geburt)

    public ulong Npc(NpcArt art, int x, int y, ulong gruppe = 0, bool gruendet = false)
    {
        var npc = NpcLeben.NpcAnlegen(Welt, Rng, MAP, (byte)art, (short)x, (short)y, Jetzt, verteilt: false,
            gruppeId: gruppe, gruendetGruppe: gruendet);
        return npc.NpcId;
    }

    // Erwachsen und ohne laufende Fortpflanzungs-Wartezeit.
    public void Erwachsen(ulong id)
    {
        var z = Welt.Zustaende[id];
        var p = Arten.NPC_VERHALTEN[Welt.Npcs[id].Art];
        z.GeburtUs = Jetzt - (long)(p.LebensdauerS * 0.3) * US_PRO_S;
        z.LetzteFortpflanzungUs = 0;
        Welt.Zustaende[id] = z;
    }

    public void Hungrig(ulong id, int sekundenUeber = 1)
    {
        var z = Welt.Zustaende[id];
        var p = Arten.NPC_VERHALTEN[Welt.Npcs[id].Art];
        z.LetzteMahlzeitUs = Jetzt - (p.HungrigNachS + sekundenUeber) * US_PRO_S;
        Welt.Zustaende[id] = z;
    }

    public void Zustand(ulong id, Func<NpcZustandDaten, NpcZustandDaten> aendern) => Welt.Zustaende[id] = aendern(Welt.Zustaende[id]);

    public void Kult(ulong id, Func<KultivierungDaten, KultivierungDaten> aendern) => Welt.Kultivierung[id] = aendern(Welt.Kultivierung[id]);

    public bool Lebt(ulong id) => Welt.Npcs.ContainsKey(id);
    public NpcDaten N(ulong id) => Welt.Npcs[id];
    public NpcZustandDaten Z(ulong id) => Welt.Zustaende[id];
    public int Anzahl(NpcArt art) => Welt.Npcs.Values.Count(n => n.Art == (byte)art);

    // ---- Tick

    // Wie Module.KarteLaden: null, wenn die Karte keine NPCs hat.
    public KartenZustand? Laden()
    {
        if (Welt.Npcs.Count == 0) return null;
        var npcs = Welt.Npcs.Values.ToArray();
        var zustaende = new Dictionary<ulong, NpcZustandDaten>(Welt.Zustaende);
        var spieler = Welt.Spieler.Values.Where(s => s.MapId == MAP).ToList();
        // Terrain-Cache: geteilte Arrays (wie im Modul) - die Simulation darf sie nicht verändern.
        var k = KartenZustand.Aufbauen(MAP, npcs, zustaende, spieler,
            (byte[])Welt.Boden.Clone(), (byte[])Welt.Kraeuter.Clone(), Welt.Steine, terrainGeteilt: true,
            Jetzt, TickNr, Welt, Rng, Sp);
        foreach (var b in Welt.Baue.Values) k.Baue[b.GruppeId] = (b.X, b.Y, b.Art);
        if (k.HatMenschen)
        {
            foreach (var q in Welt.Kultivierung.Values) k.Qi[q.NpcId] = q;
            foreach (var (gid, herr) in Welt.Lehen) k.LehenVon[gid] = herr;
            Kultivierung.Aufbereiten(k);
        }
        return k;
    }

    // Wie Module.ZustandSpeichern.
    public void Speichern(KartenZustand k)
    {
        Tick.SpeichernVorbereiten(k);
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i]) continue;
            if (k.NpcGeaendert[i]) Welt.Npcs[k.Npcs[i].NpcId] = k.Npcs[i];
            if (k.ZustandNeu[i] || k.ZustandGeaendert[i]) Welt.Zustaende[k.Zustand[i].NpcId] = k.Zustand[i];
        }
        foreach (var id in k.QiNeu) if (k.Lebt(id)) Welt.Kultivierung[id] = k.Qi[id];
        foreach (var id in k.QiGeaendert) if (k.Lebt(id)) Welt.Kultivierung[id] = k.Qi[id];
        foreach (var gid in k.LehenGeloescht) Welt.Lehen.Remove(gid);
        foreach (var gid in k.LehenGeaendert) if (k.LehenVon.TryGetValue(gid, out var herr)) Welt.Lehen[gid] = herr;
    }

    // Ein NpcTick: Spieluhr weiter, laden, simulieren, speichern. Liefert den Kartenzustand des Ticks.
    public KartenZustand? Ticken()
    {
        TickNr++;
        Jetzt += SIM_TICK_US;
        var k = Laden();
        if (k == null) return null;
        Tick.Simulieren(k);
        Speichern(k);
        return k;
    }

    public void Ticken(int n)
    {
        for (int t = 0; t < n; t++) Ticken();
    }

    // Tickt, bis die Bedingung gilt (höchstens max Ticks). true = erreicht.
    public bool TickenBis(Func<bool> bedingung, int max)
    {
        for (int t = 0; t < max; t++)
        {
            if (bedingung()) return true;
            Ticken();
        }
        return bedingung();
    }

    public static int Abstand(NpcDaten a, NpcDaten b) => Cheb(a.PosX, a.PosY, b.PosX, b.PosY);
}
