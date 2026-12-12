using SpacetimeDB;

// Tabellen der Karten und ihres Geländes. Biom/Boden-Werte: Xianxia.Welt.Gelaende (kern/Welt).
// Spaltenreihenfolge und Defaults nicht ändern: neue Spalten nur hinten anhängen, mit [SpacetimeDB.Default]
// (sonst "Schema conflict" beim Publish, siehe CLAUDE.md).

public static partial class Module
{
    // TileId ist ein globaler Schlüssel = (MapId << 32) | (x + y*Breite), siehe WorldTileId() -
    // damit bleibt die Kachel-Suche ein einfacher Einzelspalten-.Find() (O(1)) über mehrere
    // Karten hinweg, ohne auf einen mehrspaltigen Index angewiesen zu sein (dessen
    // Abfrage-Syntax in diesem SpacetimeDB-SDK nirgends dokumentiert ist).
    [SpacetimeDB.Table(Accessor = "WorldTile", Public = true)]
    public partial struct WorldTile
    {
        [PrimaryKey] public ulong TileId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public short  X;
        public short  Y;
        public byte   BiomTyp;     // Biom (Generatorwert)
        public byte   Boden;       // Boden: Begehbarkeit und Ressourcen
        public float  NoiseWert;
        public byte   KraeuterMenge;
        public byte   SpiritStones;
        public byte   Holz;
        public byte   Erz;
    }

    // Eine Zeile pro Karte (nicht mehr Singleton) - MapId ist zugleich die Karten-ID.
    [SpacetimeDB.Table(Accessor = "WorldMeta", Public = true)]
    public partial struct WorldMeta
    {
        [PrimaryKey] [AutoInc] public uint MapId;
        public string Name;
        public bool   Generiert;
        public int    Seed;
        public short  Breite;
        public short  Hoehe;
        public float  WasserAnteil;
        public float  Skala;
        // Generator-Parameter (KartenParameter, Kartengenerator.cs). Mit [Default], damit das
        // Hinzufügen der Spalten bestehende Datenbanken migriert statt sie zu löschen; die
        // Defaults beschreiben die Karten des alten Generators (GeneratorVersion 1).
        [SpacetimeDB.Default((byte)6)]   public byte   Oktaven;
        [SpacetimeDB.Default(0.5)]       public double Persistenz;
        [SpacetimeDB.Default(0.0)]       public double InselFalloff;
        [SpacetimeDB.Default(0.5)]       public double Feuchtigkeit;
        [SpacetimeDB.Default((byte)0)]   public byte   Fluesse;
        [SpacetimeDB.Default((byte)1)]   public byte   GeneratorVersion; // 1 = alte Höhenbänder, 2 = Kartengenerator.cs
        // Nur diese Karte angehalten (Editor-Reducer KartePausieren, Npcs.cs): der NpcTick überspringt sie,
        // ihre Zeiten werden beim Fortsetzen um die Pausendauer verschoben. PausiertSeitUs = Spielzeit des
        // Pausenbeginns (die "stehende Uhr" der Karte, KartenJetzt).
        [SpacetimeDB.Default(false)]     public bool   Pausiert;
        [SpacetimeDB.Default(0L)]        public long   PausiertSeitUs;
    }

    // Zeiger-Singleton (Id immer 0), analog zu EditorSecret: welche Karte neue
    // Registrierungen bekommen. "Genau eine Zeile true" ist über [Unique] auf einem bool
    // nicht ausdrückbar, daher ein separater Zeiger statt einer IstStandard-Spalte auf WorldMeta.
    [SpacetimeDB.Table(Accessor = "StandardMap", Public = true)]
    public partial struct StandardMap
    {
        [PrimaryKey] public uint Id; // immer 0
        public uint MapId;
    }

    // Nicht Public: Terrain-Version pro Karte, bei jeder Boden- oder Kräuteränderung erhöht.
    // Der Terrain-Cache (BodenKarte/KraeuterKarte) lädt neu, sobald die Version nicht mehr passt.
    [SpacetimeDB.Table(Accessor = "TerrainStand")]
    public partial struct TerrainStand
    {
        [PrimaryKey] public uint MapId;
        public ulong Version;
    }

    // Nicht Public: Kacheln, deren Kräuter/Holz abgeerntet wurden, mit Fälligkeit des nächsten
    // Nachwachsens. Hält das Nachwachsen auf die tatsächlich betroffenen Kacheln beschränkt; der
    // Index auf FaelligAbUs lässt jeden Tick nur die fälligen Zeilen lesen (RessourcenNachwachsen).
    [SpacetimeDB.Table(Accessor = "Nachwuchs")]
    public partial struct Nachwuchs
    {
        [PrimaryKey] public ulong TileId;
        [SpacetimeDB.Index.BTree] public long FaelligAbUs;
    }

    // Nicht Public: durch Überweidung zu Erde gewordene Kacheln - werden zum Fälligkeitszeitpunkt
    // wieder Gras (BodenErholen). Vom Editor gesetzte Erde bekommt keinen Eintrag und bleibt.
    [SpacetimeDB.Table(Accessor = "Erholung")]
    public partial struct Erholung
    {
        [PrimaryKey] public ulong TileId;
        [SpacetimeDB.Index.BTree] public long FaelligAbUs; // jeden Tick nur fällige Zeilen (BodenErholen)
    }

    // Nicht Public: aus Erde erholtes Gras (BodenErholen). Es verödet erst wieder, wenn seine Kräuter
    // einmal ganz nachgewachsen sind - sonst wurde es beim ersten nachgewachsenen und gleich
    // gefressenen Kraut wieder kahl (Versuch 2026-11-28: verödete Fläche wuchs trotz Erholung weiter).
    [SpacetimeDB.Table(Accessor = "Schonung")]
    public partial struct Schonung
    {
        [PrimaryKey] public ulong TileId;
    }

    private const byte GENERATOR_VERSION = 2; // WorldMeta.GeneratorVersion neuer Karten (2 = Kartengenerator)

    // Reducer-Argument von KarteSpeichern (und Werte in WorldMeta) - gleiche Felder wie Xianxia.Welt.GeneratorParameter.
    [SpacetimeDB.Type]
    public partial struct KartenParameter
    {
        public int    Seed;
        public double WasserAnteil;
        public double Skala;
        public byte   Oktaven;
        public double Persistenz;
        public double InselFalloff;
        public double Feuchtigkeit;
        public byte   Fluesse;
    }
}
