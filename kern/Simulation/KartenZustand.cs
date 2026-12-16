namespace Xianxia.Simulation;

// Momentaufnahme einer Karte für einen Tick und zugleich der Kontext, mit dem alle Teile der Simulation
// arbeiten: NPC-Arrays (werden verändert und am Ende einmal pro geänderter Zeile zurückgeschrieben),
// Gelände aus dem Terrain-Cache, Gruppen, Baue, Kultivierung, Herrschaft - dazu Welt (Datenbank),
// Zufall und das Gedächtnis zwischen den Ticks (SimSpeicher).
public sealed class KartenZustand
{
    public uint         MapId;
    public long         Jetzt;               // Spielzeit dieses Ticks
    public ulong        Tick;                // Tick-Nummer (gestaffelte Takte, Meditationsblöcke)
    public ISimWelt     Welt = null!;
    public Random       Rng = null!;
    public SimSpeicher  Sp = null!;

    // Gelände aus dem Terrain-Cache. Geteilt = das Array gehört dem Cache und wird vor der ersten Änderung
    // kopiert (BodenAendern/KraeuterAendern) - der Cache selbst wird nie verändert.
    public byte[]       Boeden = Array.Empty<byte>();
    public bool         BoedenGeteilt;
    public List<(int Idx, byte Boden)> BodenAenderungen = new(); // Überweidung, Baue in diesem Tick
    public byte[]       Kraeuter = Array.Empty<byte>();
    public bool         KraeuterGeteilt;
    public List<(int Idx, byte Menge)> KraeuterAenderungen = new(); // gefressen in diesem Tick
    public byte[]       Steine = Array.Empty<byte>(); // Spirit Stones pro Kachel (Editor, Magier ab Stufe 10)
    public bool         SteineGeteilt;
    public List<(int Idx, byte Menge)> SteineAenderungen = new(); // vom Magier erschaffen in diesem Tick
    public byte[]       Belegt = new byte[WELT_BREITE * WELT_HOEHE]; // NPCs je Kachel (Frei/Belegen)

    public NpcDaten[]        Npcs = Array.Empty<NpcDaten>();
    public NpcZustandDaten[] Zustand = Array.Empty<NpcZustandDaten>();
    public bool[]       Tot = Array.Empty<bool>();
    public bool[]       NpcGeaendert = Array.Empty<bool>();
    public bool[]       ZustandGeaendert = Array.Empty<bool>();
    public bool[]       ZustandNeu = Array.Empty<bool>();
    // Nur für den Editor-Einblick und die Statistik: Entscheidung und Laufziel dieses Ticks.
    public byte[]       Aktionen = Array.Empty<byte>();
    public bool[]       AktZielGesetzt = Array.Empty<bool>();
    public short[]      AktZielX = Array.Empty<short>();
    public short[]      AktZielY = Array.Empty<short>();
    public List<SpielerDaten> Spieler = new();  // Online-Spieler der Karte
    public Raster       Raster = new();
    public int[]        ArtAnzahl = new int[NPC_ARTEN];
    public int          Lebend;
    public Dictionary<ulong, int>    IndexVonId = new();
    public Dictionary<ulong, Gruppe> Gruppen = new();   // nur Gruppen mit lebenden Mitgliedern (NpcSterben pflegt Anzahl)
    public Dictionary<ulong, (short X, short Y, byte Art)> Baue = new(); // GruppeId -> Bau (Tabelle Bau)
    public int          UmwegBudget = UMWEG_BUDGET_TICK; // A*-Knoten, die in diesem Tick noch erlaubt sind

    // Kultivierung der Menschen: NpcId -> Zeile, nur auf Karten mit Menschen geladen.
    public Dictionary<ulong, KultivierungDaten> Qi = new();
    public HashSet<ulong> QiGeaendert = new();
    public HashSet<ulong> QiNeu = new(); // Bestand ohne Zeile, beim Laden nachgerüstet

    // Charakterzüge: Profil pro Mensch unter einer Aura (NpcIndex -> Profil, ProfilVon), Charakterzug erwachter
    // Menschen (ProfilVon -> MENSCH_ZUG_PROFIL), Aura-Bits, "Tiere vertrauen ihm" - leer, solange es keine gibt.
    // Arrays statt Dictionary, ProfilVon gibt eine Referenz zurück (keine Kopie pro Abfrage).
    public NpcVerhalten[] Profile = Array.Empty<NpcVerhalten>();
    public bool[]       HatProfil = Array.Empty<bool>();
    public byte[]       Zug = Array.Empty<byte>();
    public ushort[]     Aura = Array.Empty<ushort>();
    public bool[]       Vertraut = Array.Empty<bool>();
    // Fähigkeits-Bits erwachter Menschen (FAEHIG_*, ZuegeAnwenden) - die Zweige fragen ein Array statt
    // jedes Mal Kultivierungszeile und Zugwirkung nachzuschlagen. Leer, solange niemand erwacht ist.
    public uint[]       Faehig = Array.Empty<uint>();
    // Jedermann ab Stufe 3: Familie (GruppeId) bzw. Herrscher (NpcId) -> Indizes der Jedermänner, um die sich ihre
    // Leute sammeln (Versammeln). null, solange es keinen gibt.
    public Dictionary<ulong, List<int>>? VersammlerFamilie;
    public Dictionary<ulong, List<int>>? VersammlerHerrschaft;
    // Pro Tick vorberechnet (Kultivierung.Aufbereiten), damit nicht jeder Mensch seine Umgebung absucht:
    public List<int>    Empfaenger = new();  // Menschen, die Qi empfangen können (Spendensuche)
    public List<int>    Angegriffen = new(); // Menschen mit aktivem Alarm (HeldenAlarm); NpcGreiftNpcAn ergänzt

    // Herrschaft, nur auf Karten mit Menschen geladen:
    public Dictionary<ulong, ulong> LehenVon = new();     // Familie (GruppeId) -> Herrscher (NpcId)
    public HashSet<ulong> LehenGeaendert = new();          // zu schreibende Lehen-Zeilen
    public HashSet<ulong> LehenGeloescht = new();
    public Dictionary<ulong, int> Oberhaupt = new();       // Familie -> Index ihres Oberhaupts
    public Dictionary<ulong, ulong> Herausgefordert = new(); // Oberhaupt (NpcId) -> herausfordernder Herrscher
    public Dictionary<ulong, List<(short X, short Y)>>? HerrschaftsHaeuser; // Herrscher -> Langhäuser, bei Bedarf (HerrschaftsSuchmitte)

    // Kartenzustand ohne NPCs (Statistik einer leer gewordenen Karte).
    public static KartenZustand Leer(uint mapId, SimSpeicher sp) => new KartenZustand { MapId = mapId, Sp = sp };

    // Aufbau aus den geladenen Zeilen: Raster, Belegung, Artzählung, Gruppen (Mittelpunkt, Alarm).
    // NPCs ohne Zustand (z. B. aus einer DB von vor der Ökologie) werden mit verteiltem Alter/Hunger
    // nachgerüstet (ZustandNeu), damit nicht alle gleichzeitig hungern oder sterben.
    public static KartenZustand Aufbauen(uint mapId, NpcDaten[] npcs, Dictionary<ulong, NpcZustandDaten> zustaende,
        List<SpielerDaten> spieler, byte[] boeden, byte[] kraeuter, byte[] steine, bool terrainGeteilt,
        long jetzt, ulong tick, ISimWelt welt, Random rng, SimSpeicher sp)
    {
        int n = npcs.Length;
        var k = new KartenZustand
        {
            MapId            = mapId,
            Jetzt            = jetzt,
            Tick             = tick,
            Welt             = welt,
            Rng              = rng,
            Sp               = sp,
            Boeden           = boeden,
            BoedenGeteilt    = terrainGeteilt,
            Kraeuter         = kraeuter,
            KraeuterGeteilt  = terrainGeteilt,
            Steine           = steine,
            SteineGeteilt    = terrainGeteilt,
            Npcs             = npcs,
            Zustand          = new NpcZustandDaten[n],
            Tot              = new bool[n],
            NpcGeaendert     = new bool[n],
            ZustandGeaendert = new bool[n],
            ZustandNeu       = new bool[n],
            Aktionen         = new byte[n],
            AktZielGesetzt   = new bool[n],
            AktZielX         = new short[n],
            AktZielY         = new short[n],
            Spieler          = spieler,
            Lebend           = n,
        };
        for (int i = 0; i < n; i++)
        {
            var npc = k.Npcs[i];
            if (zustaende.TryGetValue(npc.NpcId, out var z))
            {
                k.Zustand[i] = z;
            }
            else
            {
                k.Zustand[i] = ZustandInitial(rng, npc.NpcId, mapId, npc.Art, jetzt, verteilt: true);
                k.ZustandNeu[i] = true;
            }
            k.Raster.Hinzufuegen(i, npc.PosX, npc.PosY);
            if (npc.PosX >= 0 && npc.PosX < WELT_BREITE && npc.PosY >= 0 && npc.PosY < WELT_HOEHE) Belegen(k.Belegt, npc.PosX, npc.PosY);
            k.IndexVonId[npc.NpcId] = i;
            if (npc.Art < NPC_ARTEN) k.ArtAnzahl[npc.Art]++;

            var zi = k.Zustand[i];
            if (zi.GruppeId != 0)
            {
                if (!k.Gruppen.TryGetValue(zi.GruppeId, out var g)) k.Gruppen[zi.GruppeId] = g = new Gruppe { Art = npc.Art };
                g.Anzahl++;
                g.SummeX += npc.PosX;
                g.SummeY += npc.PosY;
                if (zi.FeindBisUs > jetzt && zi.FeindBisUs > g.FeindBisUs)
                {
                    g.FeindBisUs = zi.FeindBisUs;
                    g.FeindNpcId = zi.FeindNpcId;
                    g.FeindSpielerId = zi.FeindSpielerId;
                }
            }
        }
        return k;
    }

    public bool HatMenschen => ArtAnzahl[(int)NpcArt.Mensch] > 0;

    public bool Lebt(ulong npcId) => IndexVonId.TryGetValue(npcId, out int i) && !Tot[i];

    // Boden-Änderung durch die Simulation (Überweidung, Bau): sofort im Tick-lokalen Array sichtbar
    // (bei Bedarf vorher kopiert) und für den Terrain-Cache vorgemerkt. Die WorldTile-Zeile schreibt der Aufrufer.
    public void BodenAendern(int x, int y, byte boden)
    {
        int idx = x + y * WELT_BREITE;
        if (BoedenGeteilt) { Boeden = (byte[])Boeden.Clone(); BoedenGeteilt = false; }
        Boeden[idx] = boden;
        BodenAenderungen.Add((idx, boden));
    }

    // Kräutermenge durch die Simulation (Fressen, Bau): wie BodenAendern.
    public void KraeuterAendern(int idx, byte menge)
    {
        if (KraeuterGeteilt) { Kraeuter = (byte[])Kraeuter.Clone(); KraeuterGeteilt = false; }
        Kraeuter[idx] = menge;
        KraeuterAenderungen.Add((idx, menge));
    }

    // Spirit Stones durch die Simulation (Magier ab Stufe 10): wie KraeuterAendern.
    public void SteineAendern(int idx, byte menge)
    {
        if (SteineGeteilt || Steine.Length == 0)
        {
            Steine = Steine.Length == 0 ? new byte[WELT_BREITE * WELT_HOEHE] : (byte[])Steine.Clone();
            SteineGeteilt = false;
        }
        Steine[idx] = menge;
        SteineAenderungen.Add((idx, menge));
    }
}

// Pro Tick aus den Mitgliedern berechnet: Mittelpunkt (Zusammenhalt) und Alarm (Verteidigung).
public sealed class Gruppe
{
    public byte  Art;
    public int   Anzahl;
    public long  SummeX, SummeY;
    public ulong FeindNpcId, FeindSpielerId;
    public long  FeindBisUs;
    public int MitteX => (int)(SummeX / Anzahl);
    public int MitteY => (int)(SummeY / Anzahl);
}

// Ergebnis einer Zielsuche: ein NPC (NpcIndex) oder ein Spieler (SpielerIndex).
public struct Ziel
{
    public bool Gefunden;
    public int  X, Y;
    public int  NpcIndex;     // -1, wenn das Ziel ein Spieler ist
    public int  SpielerIndex; // -1, wenn das Ziel ein NPC ist

    public static Ziel Keins => new Ziel { NpcIndex = -1, SpielerIndex = -1 };
}
