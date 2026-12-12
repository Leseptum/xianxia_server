// Spieler: Verbindung, Registrierung/Login, Bewegung, Kultivierung, Angriff auf NPCs.
// Jeder Reducer ermittelt den handelnden Spieler selbst (SenderPlayerId) - nie eine vom Client gelieferte playerId.
public static partial class Module
{
    // Verbindung weg -> der daran gebundene Spieler gilt als offline (NPCs ignorieren ihn).
    // Bekannte Grenze: ist derselbe Account in zwei Tabs eingeloggt, setzt schon das Schließen
    // des ersten ihn offline - bis zum nächsten Login. Gibt es kein PlayerSession-Binding (z. B.
    // ein Editor-Tab), passiert nichts.
    [SpacetimeDB.Reducer(ReducerKind.ClientDisconnected)]
    public static void ClientGetrennt(ReducerContext ctx)
    {
        ctx.Db.NpcEinblick.Beobachter.Delete(ctx.Sender); // Editor-Beobachtung endet mit der Verbindung
        var session = ctx.Db.PlayerSession.Identity.Find(ctx.Sender);
        if (session == null) return;
        var player = ctx.Db.Player.PlayerId.Find(session.Value.PlayerId);
        if (player == null || !player.Value.Online) return;
        var p = player.Value;
        p.Online = false;
        ctx.Db.Player.PlayerId.Update(p);
    }

    [SpacetimeDB.Reducer]
    public static void Register(ReducerContext ctx, string name, string passwordHash)
    {
        var playerId = SenderPlayerId(ctx);
        if (ctx.Db.Player.PlayerId.Find(playerId) != null)
        {
            Log.Info("Spieler bereits registriert.");
            return;
        }

        foreach (var existing in ctx.Db.Player.Iter())
        {
            if (existing.Name != name) continue;
            Log.Info($"Name bereits vergeben: {name}");
            return;
        }

        var standard = ctx.Db.StandardMap.Id.Find(0);
        if (standard == null)
        {
            Log.Warn("Kein Standard-Kartenzeiger gesetzt - Registrierung abgelehnt.");
            return;
        }

        var (spawnX, spawnY) = SpawnPunkt(ctx, standard.Value.MapId);
        ctx.Db.Player.Insert(new Player
        {
            PlayerId  = playerId,
            MapId     = standard.Value.MapId,
            Name      = name,
            Qi        = 0,
            QiMaximum = 100,
            Stufe     = 0,
            PosX      = spawnX,
            PosY      = spawnY,
            Hp        = SpielerRegeln.SPIELER_HP_START,
            HpMaximum = SpielerRegeln.SPIELER_HP_START,
            Tode      = 0,
            Online    = true,
            Begabung  = KultivierungsRegeln.BegabungWuerfeln(ctx.Rng),
        });
        ctx.Db.Credential.Insert(new Credential { PlayerId = playerId, PasswordHash = passwordHash });
        // Eine Bindung kann schon existieren und auf ein gelöschtes Konto zeigen (Altbestand vor dem
        // SpielerLoeschen-Fix) - dann überschreiben statt einfügen.
        if (ctx.Db.PlayerSession.Identity.Find(ctx.Sender) != null)
            ctx.Db.PlayerSession.Identity.Update(new PlayerSession { Identity = ctx.Sender, PlayerId = playerId });
        else
            ctx.Db.PlayerSession.Insert(new PlayerSession { Identity = ctx.Sender, PlayerId = playerId });
        Log.Info($"Neuer Kultivator: {name}");
    }

    [SpacetimeDB.Reducer]
    public static void Login(ReducerContext ctx, string name, string passwordHash)
    {
        foreach (var player in ctx.Db.Player.Iter())
        {
            if (player.Name != name) continue;

            var cred = ctx.Db.Credential.PlayerId.Find(player.PlayerId);
            bool success = cred != null && cred.Value.PasswordHash == passwordHash;

            if (ctx.Db.LoginAttempt.PlayerId.Find(player.PlayerId) != null)
                ctx.Db.LoginAttempt.PlayerId.Update(new LoginAttempt { PlayerId = player.PlayerId, Success = success });
            else
                ctx.Db.LoginAttempt.Insert(new LoginAttempt { PlayerId = player.PlayerId, Success = success });

            if (success)
            {
                // Binds *this* connection's Identity to the target account, so subsequent
                // action reducers (UpdatePosition/QiSammeln/Durchbruch) resolve to the
                // right PlayerId even from a brand-new Identity - this is what actually
                // makes a relogin from a new tab/device/session work.
                if (ctx.Db.PlayerSession.Identity.Find(ctx.Sender) != null)
                    ctx.Db.PlayerSession.Identity.Update(new PlayerSession { Identity = ctx.Sender, PlayerId = player.PlayerId });
                else
                    ctx.Db.PlayerSession.Insert(new PlayerSession { Identity = ctx.Sender, PlayerId = player.PlayerId });

                var p = player;
                p.Online = true;
                if (p.Begabung == 0) p.Begabung = KultivierungsRegeln.BegabungWuerfeln(ctx.Rng);
                SpielerRegeln.QiAngleichen(p.Stufe, ref p.Qi, ref p.QiMaximum);
                ctx.Db.Player.PlayerId.Update(p);
            }

            Log.Info(success ? $"Login erfolgreich: {name}" : $"Falsches Passwort für: {name}");
            return;
        }
        Log.Warn($"Spieler nicht gefunden: {name}");
    }

    [SpacetimeDB.Reducer]
    public static void UpdatePosition(ReducerContext ctx, float x, float y)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;

        var p = player.Value;
        float ix = Math.Clamp(x, 0, WELT_BREITE - 1);
        float iy = Math.Clamp(y, 0, WELT_HOEHE - 1);
        // Nur ein Feld pro Aufruf (auch diagonal): verhindert Teleport-Cheats und verwirft
        // Schritte, die noch vor einem Tod/Respawn abgeschickt wurden - die sind von der
        // neuen Position aus nicht mehr benachbart. Beide Clients senden ohnehin Einzelschritte.
        if (Math.Abs((int)ix - (int)p.PosX) > 1 || Math.Abs((int)iy - (int)p.PosY) > 1) return;
        if (!IstBegehbar(ctx, p.MapId, (int)ix, (int)iy)) return;

        p.PosX = ix;
        p.PosY = iy;
        ctx.Db.Player.PlayerId.Update(p);
    }

    [SpacetimeDB.Reducer]
    public static void QiSammeln(ReducerContext ctx)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;
        var p = player.Value;
        if (p.Begabung == 0) p.Begabung = KultivierungsRegeln.BegabungWuerfeln(ctx.Rng);
        SpielerRegeln.QiAngleichen(p.Stufe, ref p.Qi, ref p.QiMaximum);
        // Begabung und Stufe bestimmen die Menge (QiFaktor, gleiche Formel wie bei NPC-Menschen), mindestens 1.
        ulong menge = SpielerRegeln.QiProSammeln(p.Begabung, p.Stufe);
        p.Qi  = Math.Min(p.Qi + menge, p.QiMaximum);
        ctx.Db.Player.PlayerId.Update(p);
    }

    [SpacetimeDB.Reducer]
    public static void Durchbruch(ReducerContext ctx)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;
        var p = player.Value;
        if (SpielerRegeln.QiAngleichen(p.Stufe, ref p.Qi, ref p.QiMaximum)) ctx.Db.Player.PlayerId.Update(p);
        if (p.Qi < p.QiMaximum) return;

        // Gleiche Chancen wie bei NPC-Menschen (Kultivierung.cs); ctx.Rng hält den Reducer deterministisch.
        bool erfolg = ctx.Rng.NextDouble() < KultivierungsRegeln.DurchbruchChance(p.Stufe);

        if (erfolg)
        {
            p.Stufe++;
            p.QiMaximum = KultivierungsRegeln.QiMaximumFuerStufe(p.Stufe);
            p.Qi        = 0;
            p.HpMaximum = (ushort)Math.Min(p.HpMaximum + SpielerRegeln.SPIELER_HP_PRO_STUFE, ushort.MaxValue);
            p.Hp        = p.HpMaximum;
            Log.Info($"{p.Name} Durchbruch! Stufe {p.Stufe}");
        }
        else
        {
            p.Qi = p.QiMaximum / 2;
            Log.Info($"{p.Name} Durchbruch fehlgeschlagen.");
        }
        ctx.Db.Player.PlayerId.Update(p);
    }

    [SpacetimeDB.Reducer]
    public static void Angreifen(ReducerContext ctx, ulong npcId)
    {
        var player = ctx.Db.Player.PlayerId.Find(SenderPlayerId(ctx));
        if (player == null) return;

        var npc = ctx.Db.Npc.NpcId.Find(npcId);
        if (npc == null) return;

        var p = player.Value;
        var n = npc.Value;
        if (n.MapId != p.MapId) return;
        if (Math.Abs(p.PosX - n.PosX) > Regeln.NPC_ANGRIFF_REICHWEITE ||
            Math.Abs(p.PosY - n.PosY) > Regeln.NPC_ANGRIFF_REICHWEITE)
            return;

        int neuesHp = n.Hp - Regeln.NPC_ANGRIFF_SCHADEN;
        if (neuesHp <= 0)
        {
            NpcLeben.NpcEntfernen(new StdbWelt(ctx), SIM, npcId);
            Statistik.Zaehlen(Statistik.Zaehler(SIM, n.MapId).DurchSpieler, n.Art);
            Log.Info($"NPC {n.Art} (#{n.NpcId}) wurde besiegt.");
            return;
        }

        n.Hp = (ushort)neuesHp;
        ctx.Db.Npc.NpcId.Update(n);

        // Opfer merkt sich den Spieler als Feind -> seine Gruppe verteidigt es (AlarmZiel).
        var zustand = ctx.Db.NpcZustand.NpcId.Find(npcId);
        if (zustand != null)
        {
            var z = zustand.Value;
            z.FeindNpcId = 0;
            z.FeindSpielerId = p.PlayerId;
            z.FeindBisUs = KartenJetzt(ctx, n.MapId) + Regeln.ALARM_S * US_PRO_S;
            ctx.Db.NpcZustand.NpcId.Update(z);
        }
    }
}
