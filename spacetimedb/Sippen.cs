using SpacetimeDB;
using System;
using System.Collections.Generic;

// Sippen & Siedlungen: Wanderer bilden Sippen, gründen Siedlungen, sammeln Ressourcen, bauen
// Gebäude und spalten sich, wenn die Siedlung voll ist. Gleiche partielle Klasse wie Lib.cs /
// Npcs.cs. Eingehängt in den NpcTick (SippenArbeit, RaeuberPluendern) und die Ökologie-Takte im NpcTick
// (SippenOeko, SiedlungsFortpflanzung).
//
// Mitglieder einer Sippe teilen sich GruppeId (Zusammenhalt, Alarm aus Npcs.cs) und tragen
// zusätzlich die öffentliche Npc.SippeId (für die Clients). Arbeit läuft über
// NpcZustand.Aufgabe/ZielX/ZielY - eine kleine Zustandsmaschine pro Mitglied.
public static partial class Module
{
    // ---------------------------------------------------------------- Konstanten

    private const int  SIEDLUNG_RADIUS      = 6;   // Bauplätze und "zu Hause"
    private const int  SAMMEL_RADIUS        = 12;  // so weit gehen Sammler vom Zentrum weg
    private const int  SAMMEL_STICHPROBEN   = 25;  // zufällige Kacheln pro Suche nach Rohstoffen
    private const int  GRUENDUNG_ABSTAND    = 24;  // Mindestabstand zur nächsten Siedlung
    private const int  GRUENDUNG_WALD_MIN   = 8;   // Waldkacheln im SIEDLUNG_RADIUS
    private const int  AUSZUG_DISTANZ       = 32;  // so weit zieht eine abgespaltene Gruppe los
    private const byte BAU_SCHRITT          = 10;  // Fortschritt pro Bau-Tick eines Arbeiters
    private const float ARBEIT_CHANCE       = 0.3f; // pro Tick: untätiges Mitglied nimmt eine Aufgabe an
    private const uint NAHRUNG_START        = 10;
    private const uint NAHRUNG_PRO_KRAUT    = 2;
    private const uint NAHRUNG_MAX_BASIS    = 40;
    private const uint NAHRUNG_MAX_LAGER    = 40;  // + pro fertigem Lager
    private const uint NAHRUNG_PRO_GEBURT   = 3;
    private const uint RAUB_MENGE           = 5;
    private const int  KAPAZITAET_BASIS     = 4;
    private const int  KAPAZITAET_HUETTE    = 3;
    private const int  SPALTUNG_MIN         = 8;   // ab so vielen Mitgliedern kann sich eine volle Siedlung spalten
    private const int  AUSZUEGLER           = 3;

    // Ruf (Spieler <-> Sippe), -100 .. 100
    private const int    RUF_MIN            = -100;
    private const int    RUF_MAX            = 100;
    private const int    RUF_ANGRIFF        = -20;  // pro Angriff auf ein Mitglied
    private const int    RUF_FEINDLICH      = -30;  // ab hier greifen die Kämpfer der Sippe an
    private const int    RUF_FREUNDLICH     = 20;   // ab hier heilt die Siedlung
    private const ulong  QI_PRO_RUF         = 2;    // gespendetes Qi pro Rufpunkt
    private const ulong  QI_PRO_NAHRUNG     = 5;    // gespendetes Qi pro Nahrungseinheit
    private const int    SPENDE_REICHWEITE  = SIEDLUNG_RADIUS + 2;
    private const ushort SIEDLUNG_HEILUNG   = 10;   // HP pro 5 s echter Zeit bei freundlichem Ruf

    public enum GebaeudeTyp : byte
    {
        Huette = 0, // Wohnraum: +KAPAZITAET_HUETTE
        Lager  = 1, // mehr Nahrungsvorrat
        Feld   = 2  // erzeugt Nahrung, begehbar
    }

    // Baukosten [Holz, Erz], indiziert nach GebaeudeTyp.
    private static readonly uint[][] BAU_KOSTEN = { new uint[] { 8, 0 }, new uint[] { 10, 2 }, new uint[] { 4, 0 } };

    private enum Aufgabe : byte
    {
        Keine        = 0,
        SammelnHolz  = 1,
        SammelnErz   = 2,
        SammelnKraut = 3,
        TragenHolz   = 4,
        TragenErz    = 5,
        TragenKraut  = 6,
        Bauen        = 7,
        Auszug       = 8  // abgespaltene Gruppe zieht zu ZielX/ZielY
    }

    private static readonly string[] SILBEN =
        { "Lin", "Wu", "Zhao", "Bai", "Qing", "Hua", "Yun", "Shan", "Long", "Feng", "Mei", "Jin", "Lan", "Xue", "Tie", "Song" };

    // ---------------------------------------------------------------- Tabellen

    [SpacetimeDB.Table(Accessor = "Sippe", Public = true)]
    public partial struct Sippe
    {
        [PrimaryKey] [AutoInc] public ulong SippeId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public string Name;
        public uint   Farbe;       // 0xRRGGBB
        public ulong  SiedlungId;  // 0 = nomadisch
    }

    [SpacetimeDB.Table(Accessor = "Siedlung", Public = true)]
    public partial struct Siedlung
    {
        [PrimaryKey] [AutoInc] public ulong SiedlungId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public ulong  SippeId;
        public string Name;
        public short  ZentrumX;
        public short  ZentrumY;
        public uint   Holz;
        public uint   Erz;
        public uint   Nahrung;
    }

    [SpacetimeDB.Table(Accessor = "Gebaeude", Public = true)]
    public partial struct Gebaeude
    {
        [PrimaryKey] [AutoInc] public ulong GebaeudeId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        [Unique] public ulong TileKey;  // = WorldTileId(MapId, X, Y): höchstens ein Gebäude pro Kachel
        public ulong SiedlungId;
        public byte  Typ;               // GebaeudeTyp
        public short X;
        public short Y;
        public byte  Fortschritt;       // 0-100, fertig bei 100
    }

    // Öffentlich, aber nur Spieler-eigene Daten: wie die Sippe zu einem Spieler steht.
    [SpacetimeDB.Table(Accessor = "Ruf", Public = true)]
    public partial struct Ruf
    {
        [PrimaryKey] [AutoInc] public ulong RufId;
        [SpacetimeDB.Index.BTree] public ulong PlayerId;
        public ulong SippeId;
        public int   Wert;
    }

    // Fertige Hütten/Lager blockieren die Kachel (für Spieler und NPCs), Felder und Baustellen nicht.
    private static bool GebaeudeBlockiert(in Gebaeude g) =>
        g.Fortschritt >= 100 && (g.Typ == (byte)GebaeudeTyp.Huette || g.Typ == (byte)GebaeudeTyp.Lager);

    private const byte BIOM_GEBAEUDE = 254; // Markierung im Tick-lokalen Biom-Array

    // ---------------------------------------------------------------- Laden / Speichern

    private sealed class SiedlungInfo
    {
        public Siedlung Zeile;
        public bool     Geaendert;
        public int      Mitglieder;
        public int      Huetten, Lager, Felder;
        public bool     HatBaustelle;
        public int      Kapazitaet => KAPAZITAET_BASIS + KAPAZITAET_HUETTE * Huetten;
        public uint     NahrungMax => NAHRUNG_MAX_BASIS + NAHRUNG_MAX_LAGER * (uint)Lager;
    }

    // Lädt Sippen, Siedlungen und Gebäude der Karte in den Kartenzustand und markiert
    // blockierende Gebäude in einer Tick-lokalen Kopie des Biom-Arrays.
    private static void SippenLaden(ReducerContext ctx, KartenZustand k)
    {
        foreach (var s in ctx.Db.Sippe.MapId.Filter(k.MapId)) k.Sippen[s.SippeId] = s;
        foreach (var s in ctx.Db.Siedlung.MapId.Filter(k.MapId)) k.Siedlungen[s.SiedlungId] = new SiedlungInfo { Zeile = s };

        bool kopiert = false;
        foreach (var g in ctx.Db.Gebaeude.MapId.Filter(k.MapId))
        {
            k.Gebaeude[g.X + g.Y * WELT_BREITE] = g;
            if (k.Siedlungen.TryGetValue(g.SiedlungId, out var si))
            {
                if (g.Fortschritt < 100) si.HatBaustelle = true;
                else if (g.Typ == (byte)GebaeudeTyp.Huette) si.Huetten++;
                else if (g.Typ == (byte)GebaeudeTyp.Lager) si.Lager++;
                else if (g.Typ == (byte)GebaeudeTyp.Feld) si.Felder++;
            }
            if (!GebaeudeBlockiert(g)) continue;
            if (!kopiert) { k.Biome = (byte[])k.Biome.Clone(); kopiert = true; }
            k.Biome[g.X + g.Y * WELT_BREITE] = BIOM_GEBAEUDE;
        }

        for (int i = 0; i < k.Npcs.Length; i++)
        {
            ulong sid = k.Npcs[i].SippeId;
            if (sid == 0 || !k.Sippen.TryGetValue(sid, out var sippe)) continue;
            k.SippenMitglieder[sid] = k.SippenMitglieder.GetValueOrDefault(sid) + 1;
            if (sippe.SiedlungId != 0 && k.Siedlungen.TryGetValue(sippe.SiedlungId, out var si)) si.Mitglieder++;
        }
    }

    private static void SiedlungenSpeichern(ReducerContext ctx, KartenZustand k)
    {
        foreach (var si in k.Siedlungen.Values)
            if (si.Geaendert) ctx.Db.Siedlung.SiedlungId.Update(si.Zeile);
    }

    private static SiedlungInfo? SiedlungVon(KartenZustand k, int i)
    {
        ulong sid = k.Npcs[i].SippeId;
        if (sid == 0 || !k.Sippen.TryGetValue(sid, out var sippe) || sippe.SiedlungId == 0) return null;
        return k.Siedlungen.TryGetValue(sippe.SiedlungId, out var si) ? si : null;
    }

    // ---------------------------------------------------------------- Spawn

    // Neue nomadische Sippe für eine gerade gespawnte Wanderer-Gruppe.
    private static Sippe SippeAnlegen(ReducerContext ctx, uint mapId)
    {
        string name = SILBEN[ctx.Rng.Next(SILBEN.Length)];
        // Kräftige, gut unterscheidbare Farbe: zufälliger Farbton, volle Sättigung.
        double h = ctx.Rng.NextDouble() * 6;
        int sektor = (int)h; double f = h - sektor;
        byte hoch = 230, tief = 60, mitte = (byte)(tief + (hoch - tief) * (sektor % 2 == 0 ? f : 1 - f));
        (byte r, byte g, byte b) = sektor switch
        {
            0 => (hoch, mitte, tief), 1 => (mitte, hoch, tief), 2 => (tief, hoch, mitte),
            3 => (tief, mitte, hoch), 4 => (mitte, tief, hoch), _ => (hoch, tief, mitte),
        };
        return ctx.Db.Sippe.Insert(new Sippe
        {
            SippeId    = 0, // AutoInc
            MapId      = mapId,
            Name       = $"Sippe {name}",
            Farbe      = ((uint)r << 16) | ((uint)g << 8) | b,
            SiedlungId = 0,
        });
    }

    private static void NpcSippeSetzen(ReducerContext ctx, ulong npcId, ulong sippeId)
    {
        var npc = ctx.Db.Npc.NpcId.Find(npcId);
        if (npc == null) return;
        var n = npc.Value;
        n.SippeId = sippeId;
        ctx.Db.Npc.NpcId.Update(n);
    }

    // ---------------------------------------------------------------- NpcTick: Arbeit

    // Verhalten eines Sippenmitglieds, sofern es eines hat - true, wenn der NPC diesen Tick
    // damit beschäftigt war. Läuft nach Alarm und Flucht, vor Jagd/Futtersuche.
    private static bool SippenArbeit(ReducerContext ctx, KartenZustand k, int i, long jetzt, bool hungrig)
    {
        if (k.Npcs[i].SippeId == 0) return false;
        ref var z = ref k.Zustand[i];

        if (z.Aufgabe == (byte)Aufgabe.Auszug)
        {
            var n0 = k.Npcs[i];
            if (Cheb(n0.PosX, n0.PosY, z.ZielX, z.ZielY) <= 2) AufgabeSetzen(k, i, Aufgabe.Keine, 0, 0);
            else Laufen(ctx, k, i, z.ZielX, z.ZielY, weg: false, sprint: false, jetzt);
            return true;
        }

        var si = SiedlungVon(k, i);
        if (si == null) return false; // nomadisch: normales Gruppenverhalten

        var n = k.Npcs[i];
        int zx = si.Zeile.ZentrumX, zy = si.Zeile.ZentrumY;

        if (hungrig)
        {
            if (si.Zeile.Nahrung == 0) return false; // Vorrat leer: selbst Futter suchen/jagen
            if (Cheb(n.PosX, n.PosY, zx, zy) <= 1)
            {
                si.Zeile.Nahrung--;
                si.Geaendert = true;
                z.LetzteMahlzeitUs = jetzt;
                k.ZustandGeaendert[i] = true;
            }
            else
            {
                Laufen(ctx, k, i, zx, zy, weg: false, sprint: false, jetzt);
            }
            return true;
        }

        switch ((Aufgabe)z.Aufgabe)
        {
            case Aufgabe.SammelnHolz:
            case Aufgabe.SammelnErz:
            case Aufgabe.SammelnKraut:
                if (Cheb(n.PosX, n.PosY, z.ZielX, z.ZielY) > 1)
                {
                    Laufen(ctx, k, i, z.ZielX, z.ZielY, weg: false, sprint: false, jetzt);
                    return true;
                }
                if (Ernten(ctx, k, (Aufgabe)z.Aufgabe, z.ZielX, z.ZielY, jetzt))
                    AufgabeSetzen(k, i, (Aufgabe)(z.Aufgabe + 3), (short)zx, (short)zy); // Sammeln* -> Tragen*
                else
                    AufgabeSetzen(k, i, Aufgabe.Keine, 0, 0);
                return true;

            case Aufgabe.TragenHolz:
            case Aufgabe.TragenErz:
            case Aufgabe.TragenKraut:
                if (Cheb(n.PosX, n.PosY, zx, zy) > 1)
                {
                    Laufen(ctx, k, i, zx, zy, weg: false, sprint: false, jetzt);
                    return true;
                }
                if (z.Aufgabe == (byte)Aufgabe.TragenHolz) si.Zeile.Holz++;
                else if (z.Aufgabe == (byte)Aufgabe.TragenErz) si.Zeile.Erz++;
                else si.Zeile.Nahrung = Math.Min(si.Zeile.Nahrung + NAHRUNG_PRO_KRAUT, si.NahrungMax);
                si.Geaendert = true;
                AufgabeSetzen(k, i, Aufgabe.Keine, 0, 0);
                return true;

            case Aufgabe.Bauen:
                if (!k.Gebaeude.TryGetValue(z.ZielX + z.ZielY * WELT_BREITE, out var g) || g.Fortschritt >= 100)
                {
                    AufgabeSetzen(k, i, Aufgabe.Keine, 0, 0);
                    return false;
                }
                if (Cheb(n.PosX, n.PosY, g.X, g.Y) > 1)
                {
                    Laufen(ctx, k, i, g.X, g.Y, weg: false, sprint: false, jetzt);
                    return true;
                }
                g.Fortschritt = (byte)Math.Min(g.Fortschritt + BAU_SCHRITT, 100);
                ctx.Db.Gebaeude.GebaeudeId.Update(g);
                k.Gebaeude[g.X + g.Y * WELT_BREITE] = g;
                if (g.Fortschritt >= 100)
                {
                    AufgabeSetzen(k, i, Aufgabe.Keine, 0, 0);
                    Log.Info($"Karte {k.MapId}: {si.Zeile.Name}: {(GebaeudeTyp)g.Typ} fertig bei ({g.X}, {g.Y}).");
                }
                return true;
        }

        // Untätig: gelegentlich eine Aufgabe annehmen, sonst in der Nähe des Zentrums bleiben.
        if (ctx.Rng.NextDouble() < ARBEIT_CHANCE && AufgabeWaehlen(ctx, k, i, si)) return true;
        if (Cheb(n.PosX, n.PosY, zx, zy) > SIEDLUNG_RADIUS)
        {
            Laufen(ctx, k, i, zx, zy, weg: false, sprint: false, jetzt);
            return true;
        }
        return false; // Wandern/Zusammenhalt aus NpcHandeln
    }

    private static void AufgabeSetzen(KartenZustand k, int i, Aufgabe aufgabe, short x, short y)
    {
        ref var z = ref k.Zustand[i];
        z.Aufgabe = (byte)aufgabe;
        z.ZielX = x;
        z.ZielY = y;
        k.ZustandGeaendert[i] = true;
    }

    // Was braucht die Siedlung gerade am dringendsten? Baustelle > Nahrung > Holz > Erz.
    private static bool AufgabeWaehlen(ReducerContext ctx, KartenZustand k, int i, SiedlungInfo si)
    {
        if (si.HatBaustelle && ctx.Rng.NextDouble() < 0.5)
        {
            foreach (var g in k.Gebaeude.Values)
            {
                if (g.SiedlungId != si.Zeile.SiedlungId || g.Fortschritt >= 100) continue;
                AufgabeSetzen(k, i, Aufgabe.Bauen, g.X, g.Y);
                return true;
            }
        }

        Aufgabe aufgabe;
        if (si.Zeile.Nahrung < (uint)Math.Max(si.Mitglieder * 3, 6) && si.Zeile.Nahrung < si.NahrungMax) aufgabe = Aufgabe.SammelnKraut;
        else if (si.Zeile.Holz < 30) aufgabe = Aufgabe.SammelnHolz;
        else if (si.Zeile.Erz < 10) aufgabe = Aufgabe.SammelnErz;
        else return false;

        if (!RohstoffSuchen(ctx, k, si, aufgabe, out short rx, out short ry))
        {
            // Erz ist knapp (fast nur am Berg) - dann wenigstens Holz/Kräuter sammeln.
            if (aufgabe == Aufgabe.SammelnErz && RohstoffSuchen(ctx, k, si, Aufgabe.SammelnHolz, out rx, out ry))
                aufgabe = Aufgabe.SammelnHolz;
            else
                return false;
        }
        AufgabeSetzen(k, i, aufgabe, rx, ry);
        return true;
    }

    // Stichprobe zufälliger Kacheln im SAMMEL_RADIUS - nimmt die nächste mit dem Rohstoff.
    // Erz liegt fast nur auf (unbegehbaren) Bergen: geerntet wird vom Nachbarfeld aus.
    private static bool RohstoffSuchen(ReducerContext ctx, KartenZustand k, SiedlungInfo si, Aufgabe aufgabe,
        out short rx, out short ry)
    {
        rx = 0; ry = 0;
        int beste = int.MaxValue;
        int zx = si.Zeile.ZentrumX, zy = si.Zeile.ZentrumY;
        for (int s = 0; s < SAMMEL_STICHPROBEN; s++)
        {
            int x = zx + ctx.Rng.Next(-SAMMEL_RADIUS, SAMMEL_RADIUS + 1);
            int y = zy + ctx.Rng.Next(-SAMMEL_RADIUS, SAMMEL_RADIUS + 1);
            if (x < 0 || x >= WELT_BREITE || y < 0 || y >= WELT_HOEHE) continue;
            var tile = ctx.Db.WorldTile.TileId.Find(WorldTileId(k.MapId, x, y));
            if (tile == null || RohstoffMenge(tile.Value, aufgabe) == 0) continue;
            int d = Cheb(x, y, zx, zy);
            if (d < beste) { beste = d; rx = (short)x; ry = (short)y; }
        }
        return beste != int.MaxValue;
    }

    private static byte RohstoffMenge(in WorldTile t, Aufgabe aufgabe) => aufgabe switch
    {
        Aufgabe.SammelnHolz  => t.Holz,
        Aufgabe.SammelnErz   => t.Erz,
        Aufgabe.SammelnKraut => t.KraeuterMenge,
        _ => 0,
    };

    // Eine Einheit von der Kachel abbauen. Holz/Kräuter wachsen nach (Nachwuchs), Erz nicht.
    // Wald, dessen Holz vollständig abgeerntet ist, wird Ebene (Kräuter auf deren Maximum gekappt) -
    // der einzige Weg vom Wald zur Ebene; Fressen allein lässt den Wald stehen.
    private static bool Ernten(ReducerContext ctx, KartenZustand k, Aufgabe aufgabe, int x, int y, long jetzt)
    {
        ulong tileId = WorldTileId(k.MapId, x, y);
        var tile = ctx.Db.WorldTile.TileId.Find(tileId);
        if (tile == null || RohstoffMenge(tile.Value, aufgabe) == 0) return false;
        var t = tile.Value;
        if (aufgabe == Aufgabe.SammelnHolz)
        {
            t.Holz--;
            if (t.Holz == 0 && t.BiomTyp == (byte)Biom.Wald)
            {
                t.BiomTyp = (byte)Biom.Ebene;
                BiomAendern(k, x, y, t.BiomTyp);
                byte maxK = KRAEUTER_MAX[t.BiomTyp];
                if (t.KraeuterMenge > maxK)
                {
                    t.KraeuterMenge = maxK;
                    KraeuterAendern(k, x + y * WELT_BREITE, maxK);
                }
            }
        }
        else if (aufgabe == Aufgabe.SammelnErz) t.Erz--;
        else
        {
            t.KraeuterMenge--;
            KraeuterAendern(k, x + y * WELT_BREITE, t.KraeuterMenge);
        }
        ctx.Db.WorldTile.TileId.Update(t);
        if (aufgabe != Aufgabe.SammelnErz) NachwachsenPlanen(ctx, tileId, jetzt);
        return true;
    }

    // Hungriger Räuber in der Nähe einer Siedlung mit Vorrat: hin, plündern, Sippe alarmieren.
    private static bool RaeuberPluendern(ReducerContext ctx, KartenZustand k, int i, long jetzt, int radius)
    {
        var n = k.Npcs[i];
        SiedlungInfo? ziel = null;
        int beste = radius + 1;
        foreach (var si in k.Siedlungen.Values)
        {
            if (si.Zeile.Nahrung == 0) continue;
            int d = Cheb(n.PosX, n.PosY, si.Zeile.ZentrumX, si.Zeile.ZentrumY);
            if (d < beste) { beste = d; ziel = si; }
        }
        if (ziel == null) return false;

        if (beste > 1)
        {
            Laufen(ctx, k, i, ziel.Zeile.ZentrumX, ziel.Zeile.ZentrumY, weg: false, sprint: true, jetzt);
            return true;
        }

        uint beute = Math.Min(RAUB_MENGE, ziel.Zeile.Nahrung);
        ziel.Zeile.Nahrung -= beute;
        ziel.Geaendert = true;
        k.Zustand[i].LetzteMahlzeitUs = jetzt;
        k.ZustandGeaendert[i] = true;

        // Ein Mitglied in der Nähe als Opfer markieren - über die gemeinsame GruppeId wird
        // daraus der Alarm der ganzen Sippe (AlarmZiel).
        for (int j = 0; j < k.Npcs.Length; j++)
        {
            if (k.Tot[j] || k.Npcs[j].SippeId != ziel.Zeile.SippeId) continue;
            if (Cheb(k.Npcs[j].PosX, k.Npcs[j].PosY, n.PosX, n.PosY) > ALARM_RADIUS) continue;
            ref var zj = ref k.Zustand[j];
            zj.FeindNpcId = n.NpcId;
            zj.FeindSpielerId = 0;
            zj.FeindBisUs = jetzt + ALARM_S * US_PRO_S;
            k.ZustandGeaendert[j] = true;
            break;
        }
        Log.Info($"Karte {k.MapId}: Räuber #{n.NpcId} plündert {ziel.Zeile.Name} (-{beute} Nahrung).");
        return true;
    }

    // ---------------------------------------------------------------- Ökologie (alle SIPPEN_TAKT Ticks)

    private static void SippenOeko(ReducerContext ctx, KartenZustand k, long jetzt)
    {
        // Ausgestorbene Sippen samt Siedlung und Gebäuden entfernen.
        var leer = new List<ulong>();
        foreach (var sid in k.Sippen.Keys)
            if (k.SippenMitglieder.GetValueOrDefault(sid) == 0) leer.Add(sid);
        foreach (var sid in leer) SippeAufloesen(ctx, k, sid);

        // Nomadische Sippen: geeigneten Ort suchen und Siedlung gründen.
        foreach (var sippe in new List<Sippe>(k.Sippen.Values))
            if (sippe.SiedlungId == 0) GruendungVersuchen(ctx, k, sippe);

        foreach (var si in k.Siedlungen.Values)
        {
            // Felder: +1 Nahrung pro SIPPEN_TAKT.
            if (si.Felder > 0 && si.Zeile.Nahrung < si.NahrungMax)
            {
                si.Zeile.Nahrung = Math.Min(si.Zeile.Nahrung + (uint)si.Felder, si.NahrungMax);
                si.Geaendert = true;
            }
            if (!si.HatBaustelle) BauPlanen(ctx, k, si);
            if (si.Mitglieder > si.Kapazitaet && si.Mitglieder >= SPALTUNG_MIN) Abspalten(ctx, k, si, jetzt);
        }
    }

    private static void SippeAufloesen(ReducerContext ctx, KartenZustand k, ulong sippeId)
    {
        var sippe = k.Sippen[sippeId];
        if (sippe.SiedlungId != 0)
        {
            var gebaeude = new List<ulong>();
            foreach (var g in k.Gebaeude.Values)
                if (g.SiedlungId == sippe.SiedlungId) gebaeude.Add(g.GebaeudeId);
            foreach (var id in gebaeude) ctx.Db.Gebaeude.GebaeudeId.Delete(id);
            ctx.Db.Siedlung.SiedlungId.Delete(sippe.SiedlungId);
            if (k.Siedlungen.TryGetValue(sippe.SiedlungId, out var si))
                Log.Info($"Karte {k.MapId}: {si.Zeile.Name} ist verlassen.");
            k.Siedlungen.Remove(sippe.SiedlungId);
        }
        ctx.Db.Sippe.SippeId.Delete(sippeId);
        k.Sippen.Remove(sippeId);
    }

    private static void GruendungVersuchen(ReducerContext ctx, KartenZustand k, Sippe sippe)
    {
        long sx = 0, sy = 0; int anzahl = 0;
        for (int i = 0; i < k.Npcs.Length; i++)
        {
            if (k.Tot[i] || k.Npcs[i].SippeId != sippe.SippeId) continue;
            if (k.Zustand[i].Aufgabe == (byte)Aufgabe.Auszug) return; // noch unterwegs
            sx += k.Npcs[i].PosX; sy += k.Npcs[i].PosY; anzahl++;
        }
        if (anzahl < 2) return;
        int cx = (int)(sx / anzahl), cy = (int)(sy / anzahl);

        if (k.Biome[cx + cy * WELT_BREITE] != (byte)Biom.Ebene) return;
        foreach (var si in k.Siedlungen.Values)
            if (Cheb(cx, cy, si.Zeile.ZentrumX, si.Zeile.ZentrumY) < GRUENDUNG_ABSTAND) return;

        int wald = 0;
        for (int y = cy - SIEDLUNG_RADIUS; y <= cy + SIEDLUNG_RADIUS; y++)
        for (int x = cx - SIEDLUNG_RADIUS; x <= cx + SIEDLUNG_RADIUS; x++)
            if (x >= 0 && x < WELT_BREITE && y >= 0 && y < WELT_HOEHE && k.Biome[x + y * WELT_BREITE] == (byte)Biom.Wald)
                wald++;
        if (wald < GRUENDUNG_WALD_MIN) return;

        string stamm = sippe.Name.StartsWith("Sippe ") ? sippe.Name.Substring(6) : sippe.Name;
        string[] endungen = { "-Dorf", "-Tal", "-Hain", "-Furt" };
        var siedlung = ctx.Db.Siedlung.Insert(new Siedlung
        {
            SiedlungId = 0, // AutoInc
            MapId      = k.MapId,
            SippeId    = sippe.SippeId,
            Name       = stamm + SILBEN[ctx.Rng.Next(SILBEN.Length)].ToLowerInvariant() + endungen[ctx.Rng.Next(endungen.Length)],
            ZentrumX   = (short)cx,
            ZentrumY   = (short)cy,
            Holz       = 0,
            Erz        = 0,
            Nahrung    = NAHRUNG_START,
        });
        sippe.SiedlungId = siedlung.SiedlungId;
        ctx.Db.Sippe.SippeId.Update(sippe);
        k.Sippen[sippe.SippeId] = sippe;
        k.Siedlungen[siedlung.SiedlungId] = new SiedlungInfo { Zeile = siedlung, Mitglieder = anzahl };
        Log.Info($"Karte {k.MapId}: {sippe.Name} gründet {siedlung.Name} bei ({cx}, {cy}).");
    }

    // Höchstens eine Baustelle pro Siedlung. Reihenfolge: Lager, Hütte (wenn bald voll), Feld.
    private static void BauPlanen(ReducerContext ctx, KartenZustand k, SiedlungInfo si)
    {
        GebaeudeTyp typ;
        if (si.Lager == 0) typ = GebaeudeTyp.Lager;
        else if (si.Mitglieder >= si.Kapazitaet - 1) typ = GebaeudeTyp.Huette;
        else if (si.Felder * 3 < si.Mitglieder) typ = GebaeudeTyp.Feld;
        else return;

        var kosten = BAU_KOSTEN[(int)typ];
        if (si.Zeile.Holz < kosten[0] || si.Zeile.Erz < kosten[1]) return;

        for (int versuch = 0; versuch < 15; versuch++)
        {
            int x = si.Zeile.ZentrumX + ctx.Rng.Next(-SIEDLUNG_RADIUS, SIEDLUNG_RADIUS + 1);
            int y = si.Zeile.ZentrumY + ctx.Rng.Next(-SIEDLUNG_RADIUS, SIEDLUNG_RADIUS + 1);
            if (Cheb(x, y, si.Zeile.ZentrumX, si.Zeile.ZentrumY) < 2) continue; // Zentrum (Lagerplatz) frei halten
            if (!Begehbar(k.Biome, x, y) || k.Gebaeude.ContainsKey(x + y * WELT_BREITE)) continue;

            var g = ctx.Db.Gebaeude.Insert(new Gebaeude
            {
                GebaeudeId  = 0, // AutoInc
                MapId       = k.MapId,
                TileKey     = WorldTileId(k.MapId, x, y),
                SiedlungId  = si.Zeile.SiedlungId,
                Typ         = (byte)typ,
                X           = (short)x,
                Y           = (short)y,
                Fortschritt = 0,
            });
            k.Gebaeude[x + y * WELT_BREITE] = g;
            si.Zeile.Holz -= kosten[0];
            si.Zeile.Erz -= kosten[1];
            si.Geaendert = true;
            si.HatBaustelle = true;
            return;
        }
    }

    // Volle Siedlung: AUSZUEGLER Mitglieder ziehen als neue, nomadische Sippe weit weg.
    private static void Abspalten(ReducerContext ctx, KartenZustand k, SiedlungInfo si, long jetzt)
    {
        var mitglieder = new List<int>();
        for (int i = 0; i < k.Npcs.Length && mitglieder.Count < AUSZUEGLER; i++)
            if (!k.Tot[i] && k.Npcs[i].SippeId == si.Zeile.SippeId && !IstHungrig(NPC_VERHALTEN[k.Npcs[i].Art], k.Zustand[i], jetzt))
                mitglieder.Add(i);
        if (mitglieder.Count < 2) return;

        // Ziel: zufällige begehbare Kachel in AUSZUG_DISTANZ.
        short zx = 0, zy = 0; bool gefunden = false;
        for (int versuch = 0; versuch < 20 && !gefunden; versuch++)
        {
            double winkel = ctx.Rng.NextDouble() * Math.PI * 2;
            int x = si.Zeile.ZentrumX + (int)(Math.Cos(winkel) * AUSZUG_DISTANZ);
            int y = si.Zeile.ZentrumY + (int)(Math.Sin(winkel) * AUSZUG_DISTANZ);
            if (Begehbar(k.Biome, x, y)) { zx = (short)x; zy = (short)y; gefunden = true; }
        }
        if (!gefunden) return;

        var neu = SippeAnlegen(ctx, k.MapId);
        ulong gruppe = k.Npcs[mitglieder[0]].NpcId;
        foreach (int i in mitglieder)
        {
            k.Npcs[i].SippeId = neu.SippeId;
            k.NpcGeaendert[i] = true;
            k.Zustand[i].GruppeId = gruppe;
            AufgabeSetzen(k, i, Aufgabe.Auszug, zx, zy);
        }
        si.Mitglieder -= mitglieder.Count;
        k.Sippen[neu.SippeId] = neu;
        k.SippenMitglieder[neu.SippeId] = mitglieder.Count;
        k.SippenMitglieder[si.Zeile.SippeId] = k.SippenMitglieder.GetValueOrDefault(si.Zeile.SippeId) - mitglieder.Count;
        Log.Info($"Karte {k.MapId}: {mitglieder.Count} Mitglieder verlassen {si.Zeile.Name} als {neu.Name} Richtung ({zx}, {zy}).");
    }

    // Fortpflanzung in einer Siedlung: nur mit freiem Wohnraum, kostet Nahrung aus dem Lager.
    // Nomaden und Nicht-Sippen-NPCs: immer erlaubt (die Artgrenzen gelten weiterhin).
    private static bool SiedlungErlaubtGeburt(KartenZustand k, int i)
    {
        var si = SiedlungVon(k, i);
        if (si == null) return true;
        if (si.Mitglieder >= si.Kapazitaet || si.Zeile.Nahrung < NAHRUNG_PRO_GEBURT) return false;
        si.Zeile.Nahrung -= NAHRUNG_PRO_GEBURT;
        si.Mitglieder++;
        si.Geaendert = true;
        return true;
    }

    // ---------------------------------------------------------------- Ruf

    private static int RufWert(ReducerContext ctx, ulong playerId, ulong sippeId)
    {
        foreach (var r in ctx.Db.Ruf.PlayerId.Filter(playerId))
            if (r.SippeId == sippeId) return r.Wert;
        return 0;
    }

    private static int RufAendern(ReducerContext ctx, ulong playerId, ulong sippeId, int delta)
    {
        foreach (var r in ctx.Db.Ruf.PlayerId.Filter(playerId))
        {
            if (r.SippeId != sippeId) continue;
            var neu = r;
            neu.Wert = Math.Clamp(r.Wert + delta, RUF_MIN, RUF_MAX);
            ctx.Db.Ruf.RufId.Update(neu);
            return neu.Wert;
        }
        int wert = Math.Clamp(delta, RUF_MIN, RUF_MAX);
        ctx.Db.Ruf.Insert(new Ruf { RufId = 0, PlayerId = playerId, SippeId = sippeId, Wert = wert });
        return wert;
    }

    // Ruf aller Online-Spieler der Karte gegenüber allen Sippen - für Angriff und Heilung.
    private static void RufLaden(ReducerContext ctx, KartenZustand k)
    {
        foreach (var sp in k.Spieler)
            foreach (var r in ctx.Db.Ruf.PlayerId.Filter(sp.PlayerId))
                k.Ruf[(sp.PlayerId, r.SippeId)] = r.Wert;
    }

    // Kämpfer einer Sippe greifen Spieler mit feindlichem Ruf in Sichtweite an.
    private static bool FeindlicheSpielerAngreifen(ReducerContext ctx, KartenZustand k, int i, long jetzt)
    {
        var n = k.Npcs[i];
        var p = NPC_VERHALTEN[n.Art];
        if (n.SippeId == 0 || p.Schaden == 0 || k.Spieler.Count == 0) return false;

        int beste = p.Wahrnehmungsradius + 1, ziel = -1;
        for (int s = 0; s < k.Spieler.Count; s++)
        {
            var sp = k.Spieler[s];
            if (k.Ruf.GetValueOrDefault((sp.PlayerId, n.SippeId)) > RUF_FEINDLICH) continue;
            int d = Cheb(n.PosX, n.PosY, (int)Math.Round(sp.PosX), (int)Math.Round(sp.PosY));
            if (d < beste) { beste = d; ziel = s; }
        }
        if (ziel < 0) return false;

        var t = k.Spieler[ziel];
        var zielInfo = new Ziel { Gefunden = true, X = (int)Math.Round(t.PosX), Y = (int)Math.Round(t.PosY), NpcIndex = -1, SpielerIndex = ziel };
        Laufen(ctx, k, i, zielInfo.X, zielInfo.Y, weg: false, sprint: true, jetzt);
        ZielAngreifenWennNah(ctx, k, i, zielInfo, jetzt);
        return true;
    }

    // Freundlicher Ruf: Online-Spieler in der Nähe der Siedlung werden geheilt.
    private static void SiedlungenHeilen(ReducerContext ctx, KartenZustand k)
    {
        foreach (var si in k.Siedlungen.Values)
        for (int s = 0; s < k.Spieler.Count; s++)
        {
            var sp = k.Spieler[s];
            if (sp.Hp >= sp.HpMaximum) continue;
            if (Cheb((int)Math.Round(sp.PosX), (int)Math.Round(sp.PosY), si.Zeile.ZentrumX, si.Zeile.ZentrumY) > SPENDE_REICHWEITE) continue;
            if (k.Ruf.GetValueOrDefault((sp.PlayerId, si.Zeile.SippeId)) < RUF_FREUNDLICH) continue;
            var frisch = ctx.Db.Player.PlayerId.Find(sp.PlayerId);
            if (frisch == null) continue;
            var neu = frisch.Value;
            neu.Hp = (ushort)Math.Min(neu.Hp + SIEDLUNG_HEILUNG, neu.HpMaximum);
            ctx.Db.Player.PlayerId.Update(neu);
            k.Spieler[s] = neu;
        }
    }

    // Spieler spendet Qi an eine Siedlung in Reichweite: wird zu Nahrung, verbessert den Ruf.
    [SpacetimeDB.Reducer]
    public static void QiSpenden(ReducerContext ctx, ulong siedlungId, ulong menge)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null || menge == 0) return;
        var siedlung = ctx.Db.Siedlung.SiedlungId.Find(siedlungId);
        if (siedlung == null) return;
        var sp = player.Value;
        var si = siedlung.Value;
        if (si.MapId != sp.MapId || sp.Qi < menge) return;
        if (Cheb((int)Math.Round(sp.PosX), (int)Math.Round(sp.PosY), si.ZentrumX, si.ZentrumY) > SPENDE_REICHWEITE) return;

        int lager = 0;
        foreach (var g in ctx.Db.Gebaeude.MapId.Filter(si.MapId))
            if (g.SiedlungId == siedlungId && g.Typ == (byte)GebaeudeTyp.Lager && g.Fortschritt >= 100) lager++;
        uint nahrungMax = NAHRUNG_MAX_BASIS + NAHRUNG_MAX_LAGER * (uint)lager;

        sp.Qi -= menge;
        ctx.Db.Player.PlayerId.Update(sp);
        si.Nahrung = (uint)Math.Min(si.Nahrung + menge / QI_PRO_NAHRUNG, nahrungMax);
        ctx.Db.Siedlung.SiedlungId.Update(si);
        int ruf = RufAendern(ctx, sp.PlayerId, si.SippeId, (int)Math.Min(menge / QI_PRO_RUF, (ulong)RUF_MAX));
        Log.Info($"{sp.Name} spendet {menge} Qi an {si.Name} (Ruf jetzt {ruf}).");
    }
}
