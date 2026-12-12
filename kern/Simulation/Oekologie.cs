namespace Xianxia.Simulation;

// Ökologie im NpcTick, in eigenen Takten: Tod durch Hunger und Alter, Tribut, Gruppenbildung und -teilung,
// Fortpflanzung am Bau, Bauverfall, Nachfolge in Herrschaften.
public static class Oekologie
{
    public static void OekoKarte(KartenZustand k)
    {
        long jetzt = k.Jetzt;
        ulong tick = k.Tick;
        uint mapId = k.MapId;
        int n = k.Npcs.Length;
        var zaehler = Zaehler(k);
        var vz = Verhalten(k);
        var m = k.Sp.Messung;

        // Tod durch Hunger oder Alter.
        for (int i = 0; i < n; i++)
        {
            if (k.Tot[i] || !ImTakt(k.Npcs[i].NpcId, tick, TOD_TAKT)) continue;
            var p = ProfilVon(k, i);
            var z = k.Zustand[i];
            if (p.VerhungertNachS > 0 && jetzt - z.LetzteMahlzeitUs > p.VerhungertNachS * US_PRO_S)
            {
                Zaehlen(zaehler.Verhungert, k.Npcs[i].Art);
                NpcSterben(k, i);
            }
            else if (p.LebensdauerS > 0 && jetzt - z.GeburtUs > LebensdauerUs(k, i, p) // Menschen: + pro Kultivierungsstufe
                     && k.Rng.NextDouble() < ALTERSTOD_CHANCE)
            {
                Zaehlen(zaehler.Altersschwach, k.Npcs[i].Art);
                NpcSterben(k, i);
            }
        }

        HerrschaftTribut(k, tick);
        m.Punkt($"oeko_tod K{mapId}");
        GruppenBilden(k, tick);
        RudelTeilen(k);
        m.Punkt($"oeko_gruppen K{mapId}");

        // Fortpflanzung: satt, erwachsen, Cooldown abgelaufen, am Bau der eigenen Gruppe und dort ein
        // ebenfalls bereites Gruppenmitglied - geprüft alle FORTPFLANZUNG_TAKT Ticks pro NPC. Keine
        // Populationsgrenzen - begrenzt wird über Nahrung (Kräuter, Beute) und den Platz für Baue
        // (BauAbstand). Nachwuchs entsteht auf Nachbarkacheln und gehört zur Gruppe; wird sie dadurch
        // so groß wie TeilenAb, teilt sie sich im nächsten Tick (RudelTeilen).
        for (int i = 0; i < n; i++)
        {
            if (k.Tot[i] || !ImTakt(k.Npcs[i].NpcId, tick, FORTPFLANZUNG_TAKT)) continue;
            var npc = k.Npcs[i];
            var p = ProfilVon(k, i); // Liebender: kürzere Wartezeit
            if (p.Wurfgroesse == 0 || npc.Art >= NPC_ARTEN) continue;
            vz.PaarungGeprueft[npc.Art]++;
            if (!Fortpflanzungsbereit(p, k.Zustand[i], jetzt))
            {
                if (IstHungrig(p, k.Zustand[i], jetzt)) vz.PaarungHungrig[npc.Art]++;
                else if (!IstErwachsen(p, k.Zustand[i], jetzt)) vz.PaarungJung[npc.Art]++;
                else vz.PaarungCooldown[npc.Art]++;
                continue;
            }
            vz.PaarungBereit[npc.Art]++;
            ulong gid = k.Zustand[i].GruppeId;
            if (gid == 0 || !k.Baue.TryGetValue(gid, out var bau)) { vz.PaarungOhneBau[npc.Art]++; continue; }
            if (ChebZumBau(npc.PosX, npc.PosY, bau.X, bau.Y, bau.Art) > BAU_RADIUS) { vz.PaarungNichtAmBau[npc.Art]++; continue; }

            int partner = -1;
            foreach (int j in k.Raster.Umgebung(bau.X, bau.Y, BAU_RADIUS + BauBreite(bau.Art) - 1))
            {
                if (j == i || k.Tot[j] || k.Zustand[j].GruppeId != gid) continue;
                if (ChebZumBau(k.Npcs[j].PosX, k.Npcs[j].PosY, bau.X, bau.Y, bau.Art) > BAU_RADIUS) continue;
                if (!Fortpflanzungsbereit(ProfilVon(k, j), k.Zustand[j], jetzt)) continue;
                partner = j;
                break;
            }
            if (partner < 0) continue;
            vz.PaarungPartner[npc.Art]++;

            for (int w = 0; w < p.Wurfgroesse; w++)
            {
                if (!ZufaelligerSchritt(k.Rng, k.Boeden, k.Belegt, npc.PosX, npc.PosY, out short kx, out short ky)) break; // kein freies Nachbarfeld: kein (weiteres) Junges
                Belegen(k.Belegt, kx, ky);
                NpcAnlegen(k.Welt, k.Rng, mapId, npc.Art, kx, ky, jetzt, verteilt: false, gruppeId: gid,
                    qiBegabtChance: KindQiBegabtChance(k, i, partner)); // Liebende: öfter begabte Kinder
                if (k.Gruppen.TryGetValue(gid, out var gw)) gw.Anzahl++;
                k.ArtAnzahl[npc.Art]++;
                k.Lebend++;
                Zaehlen(zaehler.Geboren, npc.Art);
                vz.Kinder[npc.Art]++;
            }
            k.Zustand[i].LetzteFortpflanzungUs = jetzt;
            k.Zustand[partner].LetzteFortpflanzungUs = jetzt;
            k.ZustandGeaendert[i] = true;
            k.ZustandGeaendert[partner] = true;
        }
        BaueVerfallen(k, jetzt);
        HerrschaftPflegen(k);
        m.Punkt($"oeko_fortpflanzung K{mapId}");
    }
}
