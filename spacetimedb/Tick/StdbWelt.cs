public static partial class Module
{
    // Die Datenbankseite der Simulation (Xianxia.Simulation.ISimWelt) über ReducerContext.Db. Eine Instanz pro
    // Reducer-Aufruf; sie hält nur die zuletzt gelesene Kachel, damit Lesen + Schreiben derselben Kachel
    // (Fressen, Graben, Bauverfall) nur ein Find kostet.
    private sealed class StdbWelt : ISimWelt
    {
        private readonly ReducerContext ctx;
        private WorldTile? letzteKachel;

        public StdbWelt(ReducerContext ctx) { this.ctx = ctx; }

        public KachelDaten? KachelLesen(ulong tileId)
        {
            letzteKachel = ctx.Db.WorldTile.TileId.Find(tileId);
            return letzteKachel == null ? null : SimKachel(letzteKachel.Value);
        }

        public void KachelSchreiben(in KachelDaten kachel)
        {
            var zeile = letzteKachel != null && letzteKachel.Value.TileId == kachel.TileId
                ? letzteKachel : ctx.Db.WorldTile.TileId.Find(kachel.TileId);
            if (zeile == null) return;
            var t = zeile.Value;
            t.Boden = kachel.Boden;
            t.KraeuterMenge = kachel.KraeuterMenge;
            t.Holz = kachel.Holz;
            t.SpiritStones = kachel.SpiritStones;
            ctx.Db.WorldTile.TileId.Update(t);
            letzteKachel = t;
        }

        public bool IstGeschont(ulong tileId) => ctx.Db.Schonung.TileId.Find(tileId) != null;

        public void ErholungPlanen(ulong tileId, long faelligAbUs)
        {
            var erholung = new Erholung { TileId = tileId, FaelligAbUs = faelligAbUs };
            if (ctx.Db.Erholung.TileId.Find(tileId) == null) ctx.Db.Erholung.Insert(erholung);
            else ctx.Db.Erholung.TileId.Update(erholung);
        }

        public bool NachwachsenGeplant(ulong tileId) => ctx.Db.Nachwuchs.TileId.Find(tileId) != null;

        public void NachwachsenEinfuegen(ulong tileId, long faelligAbUs) =>
            ctx.Db.Nachwuchs.Insert(new Nachwuchs { TileId = tileId, FaelligAbUs = faelligAbUs });

        public void PflegeLoeschen(ulong tileId)
        {
            ctx.Db.Nachwuchs.TileId.Delete(tileId);
            ctx.Db.Erholung.TileId.Delete(tileId);
            ctx.Db.Schonung.TileId.Delete(tileId);
        }

        public void BauEinfuegen(in BauDaten bau)
        {
            var zeile = new Bau { GruppeId = bau.GruppeId, MapId = bau.MapId, Art = bau.Art, X = bau.X, Y = bau.Y };
            EinfuegenGeprueft("Bau", bau.GruppeId, () => ctx.Db.Bau.Insert(zeile));
        }

        public void BauLoeschen(ulong gruppeId) => ctx.Db.Bau.GruppeId.Delete(gruppeId);

        public NpcDaten NpcEinfuegen(NpcDaten npc) => SimNpc(ctx.Db.Npc.Insert(NpcZeile(npc)));

        public void NpcAktualisieren(in NpcDaten npc) => ctx.Db.Npc.NpcId.Update(NpcZeile(npc));

        public void ZustandEinfuegen(in NpcZustandDaten zustand) => ctx.Db.NpcZustand.Insert(ZustandZeile(zustand));

        public void KultivierungEinfuegen(in KultivierungDaten kultivierung)
        {
            var zeile = KultivierungZeile(kultivierung);
            EinfuegenGeprueft("Kultivierung (Geburt)", zeile.NpcId, () => ctx.Db.Kultivierung.Insert(zeile));
        }

        public void NpcEntfernen(ulong npcId)
        {
            ctx.Db.Npc.NpcId.Delete(npcId);
            ctx.Db.NpcZustand.NpcId.Delete(npcId);
            ctx.Db.Kultivierung.NpcId.Delete(npcId);
        }

        public SpielerDaten? SpielerLesen(ulong playerId)
        {
            var p = ctx.Db.Player.PlayerId.Find(playerId);
            return p == null ? null : SimSpieler(p.Value);
        }

        public void SpielerSchreiben(in SpielerDaten spieler)
        {
            var zeile = ctx.Db.Player.PlayerId.Find(spieler.PlayerId);
            if (zeile == null) return;
            var p = zeile.Value;
            p.PosX = spieler.PosX;
            p.PosY = spieler.PosY;
            p.Hp   = spieler.Hp;
            p.Qi   = spieler.Qi;
            p.Tode = spieler.Tode;
            ctx.Db.Player.PlayerId.Update(p);
        }

        public (int X, int Y) SpawnPunkt(uint mapId) => Module.SpawnPunkt(ctx, mapId);
    }
}
