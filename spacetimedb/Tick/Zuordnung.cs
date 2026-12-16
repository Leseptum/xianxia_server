using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// Übersetzung zwischen Tabellenzeilen und den Structs der Simulation (Xianxia.Simulation.*Daten).
// Gleiche Felder in derselben Reihenfolge auf beiden Seiten - kommt eine Spalte dazu, hier und in Daten.cs
// nachziehen (hinten anhängen, wie in der Tabelle).
//
// Npc, NpcZustand und Kultivierung werden jeden Tick für alle NPCs übersetzt. Feldweise kostete das im
// WASM-Interpreter ~5 µs pro Zeile (Messung 12.12.2026: +16 ms pro Karte bei 3.300 NPCs). Weil die Structs
// dasselbe Speicherlayout haben, werden sie stattdessen nur umgedeutet (Unsafe.As, MemoryMarshal.Cast - ein
// Blockkopieren statt Feld für Feld). GLEICHES_LAYOUT prüft das einmal beim Start (Größe und eine Probezeile
// je Typ); weicht etwas ab, gilt automatisch wieder die feldweise Übersetzung.
public static partial class Module
{
    private static readonly bool GLEICHES_LAYOUT = LayoutPruefen();

    private static bool LayoutPruefen()
    {
        if (Unsafe.SizeOf<Npc>() != Unsafe.SizeOf<NpcDaten>()
            || Unsafe.SizeOf<NpcZustand>() != Unsafe.SizeOf<NpcZustandDaten>()
            || Unsafe.SizeOf<Kultivierung>() != Unsafe.SizeOf<KultivierungDaten>()) return false;
        var n = new Npc { NpcId = 0x0102030405060708, MapId = 0x0A0B0C0D, Art = 0x0E, PosX = 0x1112, PosY = -0x1314,
                          Hp = 0x1516, HpMaximum = 0x1718, GruppeId = 0x191A1B1C1D1E1F20 };
        var z = new NpcZustand { NpcId = 1, MapId = 2, GeburtUs = 3, LetzteMahlzeitUs = 4, LetzteFortpflanzungUs = 5,
                                 SprintSeitUs = 6, GruppeId = 7, FeindNpcId = 8, FeindSpielerId = 9, FeindBisUs = 10,
                                 ZielX = 11, ZielY = -12 };
        var q = new Kultivierung { NpcId = 1, MapId = 2, Qi = 3, QiMaximum = 4, Stufe = 5, Begabung = 6, QiBegabt = true,
                                   Charakterzug = 7 };
        return SimNpcFeldweise(n).Equals(Unsafe.As<Npc, NpcDaten>(ref n))
            && SimZustandFeldweise(z).Equals(Unsafe.As<NpcZustand, NpcZustandDaten>(ref z))
            && SimKultivierungFeldweise(q).Equals(Unsafe.As<Kultivierung, KultivierungDaten>(ref q));
    }

    // Alle Npc-Zeilen einer Karte als Simulations-Array (beim Laden des Ticks).
    private static NpcDaten[] NpcsAlsDaten(List<Npc> zeilen)
    {
        if (GLEICHES_LAYOUT) return MemoryMarshal.Cast<Npc, NpcDaten>(CollectionsMarshal.AsSpan(zeilen)).ToArray();
        var npcs = new NpcDaten[zeilen.Count];
        for (int i = 0; i < npcs.Length; i++) npcs[i] = SimNpcFeldweise(zeilen[i]);
        return npcs;
    }

    private static NpcDaten SimNpc(in Npc r) =>
        GLEICHES_LAYOUT ? Unsafe.As<Npc, NpcDaten>(ref Unsafe.AsRef(in r)) : SimNpcFeldweise(r);

    private static Npc NpcZeile(in NpcDaten d) =>
        GLEICHES_LAYOUT ? Unsafe.As<NpcDaten, Npc>(ref Unsafe.AsRef(in d)) : NpcZeileFeldweise(d);

    private static NpcZustandDaten SimZustand(in NpcZustand r) =>
        GLEICHES_LAYOUT ? Unsafe.As<NpcZustand, NpcZustandDaten>(ref Unsafe.AsRef(in r)) : SimZustandFeldweise(r);

    private static NpcZustand ZustandZeile(in NpcZustandDaten d) =>
        GLEICHES_LAYOUT ? Unsafe.As<NpcZustandDaten, NpcZustand>(ref Unsafe.AsRef(in d)) : ZustandZeileFeldweise(d);

    private static KultivierungDaten SimKultivierung(in Kultivierung r) =>
        GLEICHES_LAYOUT ? Unsafe.As<Kultivierung, KultivierungDaten>(ref Unsafe.AsRef(in r)) : SimKultivierungFeldweise(r);

    private static Kultivierung KultivierungZeile(in KultivierungDaten d) =>
        GLEICHES_LAYOUT ? Unsafe.As<KultivierungDaten, Kultivierung>(ref Unsafe.AsRef(in d)) : KultivierungZeileFeldweise(d);

    // ---- feldweise (Rückfall, und Referenz für LayoutPruefen)

    private static NpcDaten SimNpcFeldweise(in Npc r) => new NpcDaten
    {
        NpcId = r.NpcId, MapId = r.MapId, Art = r.Art, PosX = r.PosX, PosY = r.PosY,
        Hp = r.Hp, HpMaximum = r.HpMaximum, GruppeId = r.GruppeId,
    };

    private static Npc NpcZeileFeldweise(in NpcDaten d) => new Npc
    {
        NpcId = d.NpcId, MapId = d.MapId, Art = d.Art, PosX = d.PosX, PosY = d.PosY,
        Hp = d.Hp, HpMaximum = d.HpMaximum, GruppeId = d.GruppeId,
    };

    private static NpcZustandDaten SimZustandFeldweise(in NpcZustand r) => new NpcZustandDaten
    {
        NpcId = r.NpcId, MapId = r.MapId, GeburtUs = r.GeburtUs, LetzteMahlzeitUs = r.LetzteMahlzeitUs,
        LetzteFortpflanzungUs = r.LetzteFortpflanzungUs, SprintSeitUs = r.SprintSeitUs, GruppeId = r.GruppeId,
        FeindNpcId = r.FeindNpcId, FeindSpielerId = r.FeindSpielerId, FeindBisUs = r.FeindBisUs,
        ZielX = r.ZielX, ZielY = r.ZielY,
    };

    private static NpcZustand ZustandZeileFeldweise(in NpcZustandDaten d) => new NpcZustand
    {
        NpcId = d.NpcId, MapId = d.MapId, GeburtUs = d.GeburtUs, LetzteMahlzeitUs = d.LetzteMahlzeitUs,
        LetzteFortpflanzungUs = d.LetzteFortpflanzungUs, SprintSeitUs = d.SprintSeitUs, GruppeId = d.GruppeId,
        FeindNpcId = d.FeindNpcId, FeindSpielerId = d.FeindSpielerId, FeindBisUs = d.FeindBisUs,
        ZielX = d.ZielX, ZielY = d.ZielY,
    };

    private static KultivierungDaten SimKultivierungFeldweise(in Kultivierung r) => new KultivierungDaten
    {
        NpcId = r.NpcId, MapId = r.MapId, Qi = r.Qi, QiMaximum = r.QiMaximum, Stufe = r.Stufe,
        Begabung = r.Begabung, QiBegabt = r.QiBegabt, Charakterzug = r.Charakterzug,
    };

    private static Kultivierung KultivierungZeileFeldweise(in KultivierungDaten d) => new Kultivierung
    {
        NpcId = d.NpcId, MapId = d.MapId, Qi = d.Qi, QiMaximum = d.QiMaximum, Stufe = d.Stufe,
        Begabung = d.Begabung, QiBegabt = d.QiBegabt, Charakterzug = d.Charakterzug,
    };

    private static SpielerDaten SimSpieler(in Player r) => new SpielerDaten
    {
        PlayerId = r.PlayerId, MapId = r.MapId, Name = r.Name, PosX = r.PosX, PosY = r.PosY,
        Qi = r.Qi, Hp = r.Hp, HpMaximum = r.HpMaximum, Tode = r.Tode,
    };

    private static KachelDaten SimKachel(in WorldTile r) => new KachelDaten
    {
        TileId = r.TileId, MapId = r.MapId, X = r.X, Y = r.Y, Boden = r.Boden, KraeuterMenge = r.KraeuterMenge, Holz = r.Holz,
        SpiritStones = r.SpiritStones,
    };

    private static BauDaten SimBau(in Bau r) => new BauDaten { GruppeId = r.GruppeId, MapId = r.MapId, Art = r.Art, X = r.X, Y = r.Y };

    private static NpcEinblick EinblickZeile(Identity beobachter, in EinblickDaten d) => new NpcEinblick
    {
        Beobachter       = beobachter,
        NpcId            = d.NpcId,
        MapId            = d.MapId,
        Aktion           = d.Aktion,
        HatZiel          = d.HatZiel,
        ZielX            = d.ZielX,
        ZielY            = d.ZielY,
        Hungrig          = d.Hungrig,
        SattSeitS        = d.SattSeitS,
        AlterS           = d.AlterS,
        Erwachsen        = d.Erwachsen,
        Ausdauer         = d.Ausdauer,
        AusdauerRestS    = d.AusdauerRestS,
        GruppeId         = d.GruppeId,
        GruppenGroesse   = d.GruppenGroesse,
        FeindNpcId       = d.FeindNpcId,
        FeindSpielerId   = d.FeindSpielerId,
        AlarmRestS       = d.AlarmRestS,
        StreifzielX      = d.StreifzielX,
        StreifzielY      = d.StreifzielY,
        FortpflanzungInS = d.FortpflanzungInS,
        StandUs          = d.StandUs,
    };

    private static GeneratorParameter GeneratorParameterVon(in KartenParameter p) => new GeneratorParameter
    {
        Seed = p.Seed, WasserAnteil = p.WasserAnteil, Skala = p.Skala, Oktaven = p.Oktaven, Persistenz = p.Persistenz,
        InselFalloff = p.InselFalloff, Feuchtigkeit = p.Feuchtigkeit, Fluesse = p.Fluesse,
    };
}
