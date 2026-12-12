namespace Xianxia.Simulation;

// Anlegen und Entfernen von NPCs - die einzigen Wege dafür, damit Npc, NpcZustand, Kultivierung und das
// Gedächtnis der Simulation zusammenpassen. Genutzt vom Tick (Geburt, Tod) und von Editor-Reducern.
public static class NpcLeben
{
    // Npc-Zeile + passende NpcZustand-Zeile (+ Kultivierung bei Menschen).
    // gruendetGruppe: der NPC wird Gründer einer neuen Gruppe (GruppeId = eigene NpcId),
    // sonst tritt er der Gruppe gruppeId bei (0 = Einzelgänger).
    public static NpcDaten NpcAnlegen(ISimWelt welt, Random rng, uint mapId, byte art, short x, short y,
        long jetzt, bool verteilt, ulong gruppeId = 0, bool gruendetGruppe = false, double qiBegabtChance = QI_BEGABT_CHANCE)
    {
        ushort hp = NPC_HP[art];
        var npc = welt.NpcEinfuegen(new NpcDaten
        {
            NpcId     = 0, // AutoInc
            MapId     = mapId,
            Art       = art,
            PosX      = x,
            PosY      = y,
            Hp        = hp,
            HpMaximum = hp,
            GruppeId  = gruendetGruppe ? 0 : gruppeId, // Gründer: eigene NpcId erst nach dem Insert bekannt
        });
        if (gruendetGruppe) { npc.GruppeId = npc.NpcId; welt.NpcAktualisieren(npc); }
        welt.ZustandEinfuegen(ZustandInitial(rng, npc.NpcId, mapId, art, jetzt, verteilt,
            gruendetGruppe ? npc.NpcId : gruppeId));
        if (art == (byte)NpcArt.Mensch)
            welt.KultivierungEinfuegen(KultivierungInitial(rng, npc.NpcId, mapId, qiBegabtChance));
        return npc;
    }

    // Räumt immer alle Zeilen und das Gedächtnis des NPCs mit ab.
    public static void NpcEntfernen(ISimWelt welt, SimSpeicher sp, ulong npcId)
    {
        welt.NpcEntfernen(npcId);
        sp.NpcVergessen(npcId);
    }

    // Innerhalb eines Ticks: Zeile sofort löschen und im Kartenzustand als tot markieren.
    public static void NpcSterben(KartenZustand k, int i)
    {
        if (k.Tot[i]) return;
        k.Tot[i] = true;
        k.Lebend--;
        var npc = k.Npcs[i];
        if (npc.Art < NPC_ARTEN) k.ArtAnzahl[npc.Art]--;
        k.Raster.Entfernen(i, npc.PosX, npc.PosY);
        Freigeben(k.Belegt, npc.PosX, npc.PosY);
        // Gruppengröße aktuell halten: Rudelteilung und Bauverfall (BaueVerfallen) lesen sie im selben Tick.
        ulong gid = k.Zustand[i].GruppeId;
        if (gid != 0 && k.Gruppen.TryGetValue(gid, out var g))
        {
            g.Anzahl--; g.SummeX -= npc.PosX; g.SummeY -= npc.PosY;
            if (g.Anzahl <= 0) k.Gruppen.Remove(gid);
        }
        NpcEntfernen(k.Welt, k.Sp, npc.NpcId);
    }
}
