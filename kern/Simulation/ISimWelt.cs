namespace Xianxia.Simulation;

// Alles, was die Simulation während eines Ticks (oder in Editor-Aktionen) dauerhaft ändert und nicht
// über den KartenZustand zurückgeschrieben wird. Im Spiel setzt das SpacetimeDB-Modul diese Schnittstelle
// über ReducerContext.Db um (spacetimedb/Tick/StdbWelt.cs), in den Tests eine Attrappe im Speicher.
// Die Regeln (wann eine Kachel verödet, was ein Bau mit der Kachel macht, ...) liegen in der Simulation -
// hier stehen nur Lese- und Schreiboperationen.
public interface ISimWelt
{
    // ---- Kacheln (frische Zeile aus der Datenbank, nicht der Terrain-Cache)
    KachelDaten? KachelLesen(ulong tileId);
    void KachelSchreiben(in KachelDaten kachel);   // übernimmt Boden, KraeuterMenge, Holz

    bool IstGeschont(ulong tileId);                // Schonung: erholtes Gras, das erst voll nachwachsen muss
    void ErholungPlanen(ulong tileId, long faelligAbUs); // Erde -> Gras zum Zeitpunkt (anlegen oder ersetzen)
    bool NachwachsenGeplant(ulong tileId);
    void NachwachsenEinfuegen(ulong tileId, long faelligAbUs);
    void PflegeLoeschen(ulong tileId);             // Nachwuchs, Erholung und Schonung der Kachel entfernen

    // ---- Baue
    void BauEinfuegen(in BauDaten bau);
    void BauLoeschen(ulong gruppeId);

    // ---- NPCs anlegen/entfernen (Geburt, Tod, Editor). Npc-/Zustandsänderungen bestehender NPCs
    // schreibt das Modul am Ende des Ticks aus dem KartenZustand.
    NpcDaten NpcEinfuegen(NpcDaten npc);           // NpcId = 0: vergibt die Datenbank (AutoInc)
    void NpcAktualisieren(in NpcDaten npc);
    void ZustandEinfuegen(in NpcZustandDaten zustand);
    void KultivierungEinfuegen(in KultivierungDaten kultivierung);
    void NpcEntfernen(ulong npcId);                // Npc, NpcZustand und Kultivierung

    // ---- Spieler (NPC greift einen Spieler an)
    SpielerDaten? SpielerLesen(ulong playerId);
    void SpielerSchreiben(in SpielerDaten spieler); // übernimmt Position, Hp, Qi, Tode
    (int X, int Y) SpawnPunkt(uint mapId);
}

public interface ISimLog
{
    void Info(string text);
    void Warn(string text);
}
