using SpacetimeDB;

// Tabellen der NPC-Simulation. Die Simulation selbst rechnet auf eigenen Structs (Xianxia.Simulation.NpcDaten,
// NpcZustandDaten, KultivierungDaten, BauDaten); Tick/Zuordnung.cs übersetzt.

public static partial class Module
{
    [SpacetimeDB.Table(Accessor = "Npc", Public = true)]
    public partial struct Npc
    {
        [PrimaryKey] [AutoInc] public ulong NpcId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public byte   Art;         // NpcArt
        public short  PosX;
        public short  PosY;
        public ushort Hp;
        public ushort HpMaximum;
        // Spiegel von NpcZustand.GruppeId für den Editor (Linien Tier -> Bau); maßgeblich bleibt
        // NpcZustand, ZustandSpeichern gleicht ab. Angehängt mit Default, damit die DB migriert.
        [SpacetimeDB.Default(0UL)] public ulong GruppeId;
    }

    // Nicht Public: interner Simulationszustand, eine Zeile pro Npc (gleiche NpcId). Alle
    // Zeiten in Mikrosekunden Spielzeit (SimUhr.ZeitUs).
    [SpacetimeDB.Table(Accessor = "NpcZustand")]
    public partial struct NpcZustand
    {
        [PrimaryKey] public ulong NpcId;
        [SpacetimeDB.Index.BTree] public uint MapId;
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

    // Eine Zeile pro Mensch (NpcArt.Mensch), angelegt in NpcEinfuegen, gelöscht in NpcEntfernen.
    // Public: Editor und Spielclient zeigen Qi, Stufe und Charakterzug.
    [SpacetimeDB.Table(Accessor = "Kultivierung", Public = true)]
    public partial struct Kultivierung
    {
        [PrimaryKey] public ulong NpcId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public ulong Qi;
        public ulong QiMaximum;
        public byte  Stufe;
        public byte  Begabung;     // 1-100, zufällig; bestimmt mit der Stufe die Sammelrate (QiFaktor)
        public bool  QiBegabt;     // von Geburt an sammelfähig
        public byte  Charakterzug; // Charakterzug, 0 bis zum Erwachen (Stufe 1)
    }

    // Der Bau einer Gruppe (Herde/Rudel). Nur dort pflanzt sie sich fort. Die Kachel trägt
    // den Boden des Baus (Hasenbau/Wolfsbau); die Gruppe gräbt ihn selbst (BauSuchen), er zerfällt sofort
    // wieder zu Gras/Waldboden, sobald die Gruppe kein lebendes Mitglied mehr hat (BaueVerfallen).
    // Public, damit der Editor Baue und die zugehörigen Tiere (Npc.GruppeId) zeigen kann.
    [SpacetimeDB.Table(Accessor = "Bau", Public = true)]
    public partial struct Bau
    {
        [PrimaryKey] public ulong GruppeId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public byte  Art;
        public short X;
        public short Y;
    }

    // Eine Zeile pro Familie (GruppeId), die zu einer Herrschaft gehört - auch die Familie des Herrschers selbst.
    // Herrschaft = alle Zeilen mit derselben HerrscherId. Public, damit der Editor Herrschaften zeigen kann.
    [SpacetimeDB.Table(Accessor = "Lehen", Public = true)]
    public partial struct Lehen
    {
        [PrimaryKey] public ulong GruppeId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public ulong HerrscherId; // NpcId des regierenden Herrschers
    }
}
