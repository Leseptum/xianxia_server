using Xianxia.Simulation;
using Xianxia.Welt;
using static Xianxia.Welt.Karte;

namespace Xianxia.Tests.Hilfen;

// ISimWelt im Speicher: "Datenbank" einer Karte für die Szenario-Tests. Gelände als Arrays (wie die
// WorldTile-Zeilen), Pflegetabellen als Mengen, NPC-Zeilen als Dictionaries mit AutoInc-Ids.
public sealed class TestWelt : ISimWelt
{
    public readonly uint MapId;
    public readonly byte[] Boden = new byte[KACHELN];
    public readonly byte[] Kraeuter = new byte[KACHELN];
    public readonly byte[] Holz = new byte[KACHELN];
    public readonly byte[] Steine = new byte[KACHELN];

    public readonly HashSet<ulong> Schonung = new();
    public readonly Dictionary<ulong, long> Erholung = new();
    public readonly Dictionary<ulong, long> Nachwuchs = new();
    public readonly Dictionary<ulong, BauDaten> Baue = new();
    public readonly SortedDictionary<ulong, NpcDaten> Npcs = new();
    public readonly Dictionary<ulong, NpcZustandDaten> Zustaende = new();
    public readonly Dictionary<ulong, KultivierungDaten> Kultivierung = new();
    public readonly Dictionary<ulong, SpielerDaten> Spieler = new();
    public readonly Dictionary<ulong, ulong> Lehen = new(); // GruppeId -> Herrscher
    private ulong naechsteNpcId = 1;

    public TestWelt(uint mapId) { MapId = mapId; }

    private static int Idx(ulong tileId) => (int)(uint)tileId;

    public KachelDaten? KachelLesen(ulong tileId)
    {
        if (Karte.KarteVonKachel(tileId) != MapId) return null;
        int i = Idx(tileId);
        return new KachelDaten
        {
            TileId = tileId, MapId = MapId, X = (short)(i % WELT_BREITE), Y = (short)(i / WELT_BREITE),
            Boden = Boden[i], KraeuterMenge = Kraeuter[i], Holz = Holz[i], SpiritStones = Steine[i],
        };
    }

    public void KachelSchreiben(in KachelDaten kachel)
    {
        int i = Idx(kachel.TileId);
        Boden[i] = kachel.Boden;
        Kraeuter[i] = kachel.KraeuterMenge;
        Holz[i] = kachel.Holz;
        Steine[i] = kachel.SpiritStones;
    }

    public bool IstGeschont(ulong tileId) => Schonung.Contains(tileId);
    public void ErholungPlanen(ulong tileId, long faelligAbUs) => Erholung[tileId] = faelligAbUs;
    public bool NachwachsenGeplant(ulong tileId) => Nachwuchs.ContainsKey(tileId);
    public void NachwachsenEinfuegen(ulong tileId, long faelligAbUs) => Nachwuchs.Add(tileId, faelligAbUs);

    public void PflegeLoeschen(ulong tileId)
    {
        Nachwuchs.Remove(tileId);
        Erholung.Remove(tileId);
        Schonung.Remove(tileId);
    }

    public void BauEinfuegen(in BauDaten bau) => Baue.Add(bau.GruppeId, bau);
    public void BauLoeschen(ulong gruppeId) => Baue.Remove(gruppeId);

    public NpcDaten NpcEinfuegen(NpcDaten npc)
    {
        npc.NpcId = naechsteNpcId++;
        Npcs.Add(npc.NpcId, npc);
        return npc;
    }

    public void NpcAktualisieren(in NpcDaten npc) => Npcs[npc.NpcId] = npc;
    public void ZustandEinfuegen(in NpcZustandDaten zustand) => Zustaende.Add(zustand.NpcId, zustand);
    public void KultivierungEinfuegen(in KultivierungDaten kultivierung) => Kultivierung.Add(kultivierung.NpcId, kultivierung);

    public void NpcEntfernen(ulong npcId)
    {
        Npcs.Remove(npcId);
        Zustaende.Remove(npcId);
        Kultivierung.Remove(npcId);
    }

    public SpielerDaten? SpielerLesen(ulong playerId) => Spieler.TryGetValue(playerId, out var s) ? s : null;
    public void SpielerSchreiben(in SpielerDaten spieler) => Spieler[spieler.PlayerId] = spieler;
    public (int X, int Y) SpawnPunkt(uint mapId) => (WELT_BREITE / 2, WELT_HOEHE / 2);
}

public sealed class TestLog : ISimLog
{
    public readonly List<string> Zeilen = new();
    public void Info(string text) => Zeilen.Add(text);
    public void Warn(string text) => Zeilen.Add("WARN " + text);
}
