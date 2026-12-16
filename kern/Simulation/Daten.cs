namespace Xianxia.Simulation;

// Werte, mit denen die Simulation rechnet - je ein Struct pro Tabelle des SpacetimeDB-Moduls, mit
// denselben Feldern. Das Modul übersetzt beim Laden und Speichern eines Ticks (spacetimedb/Tick/Zuordnung.cs);
// die Simulation selbst kennt keine Tabellen.

// = Tabelle Npc (öffentlich: Position, HP, Gruppe als Spiegel für den Editor).
public struct NpcDaten
{
    public ulong  NpcId;
    public uint   MapId;
    public byte   Art;         // NpcArt
    public short  PosX;
    public short  PosY;
    public ushort Hp;
    public ushort HpMaximum;
    public ulong  GruppeId;    // Spiegel von NpcZustandDaten.GruppeId (maßgeblich bleibt der Zustand)
}

// = Tabelle NpcZustand (privat): interner Simulationszustand, eine Zeile pro NPC. Alle Zeiten in
// Mikrosekunden Spielzeit; Zeitstempel statt Zähler, damit nur bei Ereignissen geschrieben wird.
public struct NpcZustandDaten
{
    public ulong NpcId;
    public uint  MapId;
    public long  GeburtUs;
    public long  LetzteMahlzeitUs;
    public long  LetzteFortpflanzungUs;
    public long  SprintSeitUs;     // Beginn des aktuellen Ausdauerfensters, 0 = voll erholt
    public ulong GruppeId;         // 0 = Einzelgänger; sonst NpcId des Gründers
    public ulong FeindNpcId;       // wer diesen NPC zuletzt angegriffen hat (0 = niemand) ...
    public ulong FeindSpielerId;   // ... bzw. welcher Spieler
    public long  FeindBisUs;       // so lange gilt der Angreifer als Feind (Alarm für die Gruppe)
    public short ZielX;            // Streifzugziel, (0, 0) = keins
    public short ZielY;
}

// = Tabelle Kultivierung: eine Zeile pro Mensch.
public struct KultivierungDaten
{
    public ulong NpcId;
    public uint  MapId;
    public ulong Qi;
    public ulong QiMaximum;
    public byte  Stufe;
    public byte  Begabung;     // 1-100, zufällig; bestimmt mit der Stufe die Sammelrate (QiFaktor)
    public bool  QiBegabt;     // von Geburt an sammelfähig
    public byte  Charakterzug; // Charakterzug, 0 bis zum Erwachen (Stufe 1)
}

// Was die Simulation von einem Spieler braucht (Wahrnehmung, Angriffe auf Spieler, Respawn).
public struct SpielerDaten
{
    public ulong  PlayerId;
    public uint   MapId;
    public string Name;
    public float  PosX;
    public float  PosY;
    public ulong  Qi;
    public ushort Hp;
    public ushort HpMaximum;
    public uint   Tode;
}

// Was die Simulation an einer Kachel liest und ändert (Fressen, Graben, Bauverfall). Beim Schreiben
// übernimmt das Modul nur Boden, Kräuter und Holz in die WorldTile-Zeile.
public struct KachelDaten
{
    public ulong TileId;
    public uint  MapId;
    public short X;
    public short Y;
    public byte  Boden;
    public byte  KraeuterMenge;
    public byte  Holz;
    public byte  SpiritStones;
}

// = Tabelle Bau: der Bau einer Gruppe, gespeichert wird die linke Kachel.
public struct BauDaten
{
    public ulong GruppeId;
    public uint  MapId;
    public byte  Art;
    public short X;
    public short Y;
}
