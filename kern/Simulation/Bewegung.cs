using Xianxia.Welt.Wege;

namespace Xianxia.Simulation;

// Laufen mit Ausdauer (Sprintfenster) und Wegfindung: gierig, A*-Umweg nur bei Blockade durch Gelände.
public static class Bewegung
{
    // Ein bis SprintSchritte Felder auf ein Ziel zu (weg=false) oder davon weg (weg=true).
    // Ausdauer als festes Fenster: ab dem ersten Sprint darf SprintDauerS lang gesprintet
    // werden, danach ist der NPC ErholungS lang erschöpft (1 Feld/Tick), erst dann beginnt ein
    // neues Fenster. Pausen setzen das Fenster bewusst NICHT zurück - sonst hielte sich Beute,
    // die am Rand der Wahrnehmung pendelt, ewig frisch (so verhungerten im ersten Langzeittest
    // alle Raubtiere). So können Jagden gelingen (Beute erschöpft zuerst) oder scheitern.
    // betreten: auf die Zielkachel selbst treten (Futter liegt auf der Kachel) statt davor stehen
    // zu bleiben (Beute, Spieler).
    public static void Laufen(KartenZustand k, int i, int zx, int zy, bool weg, bool sprint, bool betreten = false)
    {
        long jetzt = k.Jetzt;
        ref readonly var p = ref ProfilVon(k, i);
        k.AktZielGesetzt[i] = true;
        k.AktZielX[i] = (short)zx;
        k.AktZielY[i] = (short)zy;
        int schritte = 1;
        if (sprint && p.SprintSchritte > 1)
        {
            ref var z = ref k.Zustand[i];
            long ende = z.SprintSeitUs + p.SprintDauerS * US_PRO_S;
            if (z.SprintSeitUs != 0 && jetzt >= ende + p.ErholungS * US_PRO_S) z.SprintSeitUs = 0; // erholt
            if (z.SprintSeitUs == 0)
            {
                z.SprintSeitUs = jetzt;
                k.ZustandGeaendert[i] = true;
                schritte = p.SprintSchritte;
            }
            else if (jetzt < ende)
            {
                schritte = p.SprintSchritte;
            }
        }

        int stopp = betreten ? 0 : 1;
        for (int s = 0; s < schritte; s++)
        {
            var n = k.Npcs[i];
            int abstand = Cheb(n.PosX, n.PosY, zx, zy);
            if (!weg && abstand <= stopp) break; // schon dran - nicht aufs Ziel treten
            short nx, ny;
            bool geschafft = weg
                ? SchrittRichtung(k.Boeden, k.Belegt, n.PosX, n.PosY, zx, zy, weg: true, out nx, out ny) // Flucht bleibt gierig
                : SchrittMitUmweg(k, i, zx, zy, stopp, jetzt, out nx, out ny);
            if (!geschafft) break;
            Bewegen(k, i, nx, ny);
        }
    }

    public static void Bewegen(KartenZustand k, int i, short nx, short ny)
    {
        ref var n = ref k.Npcs[i];
        k.Raster.Verschieben(i, n.PosX, n.PosY, nx, ny);
        Freigeben(k.Belegt, n.PosX, n.PosY);
        Belegen(k.Belegt, nx, ny);
        n.PosX = nx;
        n.PosY = ny;
        k.NpcGeaendert[i] = true;
    }

    // ---------------------------------------------------------------- Umwege (A* nur bei Blockade)

    // Ein Schritt Richtung Ziel: gierig wie bisher (SchrittRichtung) - nur wenn das Gelände (Wasser, Fels)
    // jeden verkürzenden Schritt versperrt, wird ein Umweg per A* gesucht und gespeichert; die folgenden
    // Ticks laufen ihn ab. Versperren nur andere NPCs den Weg, wird gewartet (die ziehen meist weiter).
    // Vorher blieben Tiere an Seeufern und Felsriegeln stehen: auf der offenen Karte (08.12.2026) steckten
    // 9 % der Hasen auf dem Weg zum Bau und 15 % der Streifzüge so fest, obwohl ein Weg existierte.
    internal static bool SchrittMitUmweg(KartenZustand k, int i, int zx, int zy, int stopp, long jetzt, out short nx, out short ny)
    {
        var n = k.Npcs[i];
        ulong id = n.NpcId;
        var v = Verhalten(k);
        var umwege = k.Sp.Umwege;

        if (umwege.TryGetValue(id, out var u))
        {
            bool gilt = u.MapId == k.MapId && u.BisUs > jetzt && Cheb(u.ZielX, u.ZielY, zx, zy) <= UMWEG_ZIEL_TOLERANZ;
            if (gilt && u.Pfad.Length == 0) { nx = n.PosX; ny = n.PosY; return false; } // kein Weg, Sperrzeit läuft
            if (gilt)
            {
                // Bis zum ersten Wegpunkt vorspulen, der noch vor uns liegt (seitlich abgedrängt oder abgekürzt).
                int letzter = u.Pfad.Length / 2 - 1;
                for (int w = letzter; w >= u.Index; w--)
                    if (Cheb(n.PosX, n.PosY, u.Pfad[2 * w], u.Pfad[2 * w + 1]) <= 1) { u.Index = w; break; }
                while (u.Index <= letzter && n.PosX == u.Pfad[2 * u.Index] && n.PosY == u.Pfad[2 * u.Index + 1]) u.Index++;
                if (u.Index <= letzter)
                {
                    int wx = u.Pfad[2 * u.Index], wy = u.Pfad[2 * u.Index + 1];
                    if (Cheb(n.PosX, n.PosY, wx, wy) == 1 && Frei(k.Boeden, k.Belegt, wx, wy))
                    {
                        nx = (short)wx; ny = (short)wy; u.Index++;
                        return true;
                    }
                    if (SchrittRichtung(k.Boeden, k.Belegt, n.PosX, n.PosY, wx, wy, weg: false, out nx, out ny)) return true;
                    if (SchrittRichtung(k.Boeden, null, n.PosX, n.PosY, wx, wy, weg: false, out _, out _))
                    {
                        v.Blockiert[n.Art]++; // nur NPCs im Weg: warten
                        return false;
                    }
                    // Gelände versperrt auch den Wegpunkt (Boden geändert, weit abgedrängt): neu planen.
                }
            }
            umwege.Remove(id);
        }

        if (SchrittRichtung(k.Boeden, k.Belegt, n.PosX, n.PosY, zx, zy, weg: false, out nx, out ny)) return true;
        if (SchrittRichtung(k.Boeden, null, n.PosX, n.PosY, zx, zy, weg: false, out _, out _))
        {
            v.Blockiert[n.Art]++;
            return false;
        }

        // Gelände versperrt den direkten Weg: Umweg suchen (Belegung ignoriert - NPCs ziehen weiter).
        // Liegt kein Feld am Ziel im eigenen Landstück (Gruppenmitte im See, Bau hinter dem Meer), gibt es
        // keinen Weg - ohne Suche; sonst lief A* jedes Mal sein ganzes Knotenbudget leer (Messung 08.12.2026:
        // 400 erfolglose Suchen pro Spielminute fraßen ~90 % der Knoten, +70 % Zeit in "handeln").
        if (!Landstuecke.ZielImLandstueck(LandstueckeVon(k), n.PosX, n.PosY, zx, zy, stopp))
        {
            v.UmwegKeiner[n.Art]++;
            umwege[id] = new Umweg { MapId = k.MapId, ZielX = (short)zx, ZielY = (short)zy, BisUs = jetzt + KEIN_WEG_S * US_PRO_S };
            return false;
        }
        if (k.UmwegBudget <= 0) return false; // Budget dieses Ticks verbraucht: nächsten Tick wieder
        var pfad = k.Sp.AStern.Suchen(k.Boeden, n.PosX, n.PosY, zx, zy, stopp, UMWEG_KNOTEN_MAX, out int knoten);
        k.UmwegBudget -= knoten;
        v.UmwegKnoten[n.Art] += knoten;
        if (pfad == null)
        {
            v.UmwegKeiner[n.Art]++;
            umwege[id] = new Umweg { MapId = k.MapId, ZielX = (short)zx, ZielY = (short)zy, BisUs = jetzt + KEIN_WEG_S * US_PRO_S };
            return false;
        }
        v.UmwegGefunden[n.Art]++;
        var neu = new Umweg { MapId = k.MapId, ZielX = (short)zx, ZielY = (short)zy, Pfad = pfad, Index = 0,
                              BisUs = jetzt + (pfad.Length / 2 + 30) * US_PRO_S };
        umwege[id] = neu;
        int ex = pfad[0], ey = pfad[1];
        if (!Frei(k.Boeden, k.Belegt, ex, ey)) return false; // erster Wegpunkt gerade besetzt
        nx = (short)ex; ny = (short)ey; neu.Index = 1;
        return true;
    }

    // Landstücke der Karte (SimSpeicher). Die Simulation ändert die Begehbarkeit nie (Gras, Erde, Baue sind
    // alle begehbar) - neu berechnet wird nur nach Editor-Änderungen am Boden und nach einem Publish.
    internal static int[] LandstueckeVon(KartenZustand k)
    {
        if (k.Sp.Landstuecke.TryGetValue(k.MapId, out var stuecke)) return stuecke;
        stuecke = Landstuecke.Berechnen(k.Boeden);
        k.Sp.Landstuecke[k.MapId] = stuecke;
        return stuecke;
    }

    internal static void UmwegeAufraeumen(SimSpeicher sp, long jetzt)
    {
        List<ulong>? alt = null;
        foreach (var e in sp.Umwege) if (e.Value.BisUs <= jetzt) (alt ??= new()).Add(e.Key);
        if (alt != null) foreach (var id in alt) sp.Umwege.Remove(id);
    }
}

// Ein gespeicherter Umweg pro NPC: Wegpunkte vom Start bis neben das Ziel. Pfad leer = es gibt keinen Weg
// (bis BisUs nicht erneut suchen).
internal sealed class Umweg
{
    public uint    MapId;
    public short   ZielX, ZielY;
    public short[] Pfad = Array.Empty<short>(); // x0, y0, x1, y1, ... (ohne Startfeld)
    public int     Index;                       // nächster Wegpunkt (Paarindex)
    public long    BisUs;
}
