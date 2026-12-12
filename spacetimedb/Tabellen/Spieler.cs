using SpacetimeDB;

// Spieler, Anmeldung und Editor-Zugang.

public static partial class Module
{
    [SpacetimeDB.Table(Accessor = "Player", Public = true)]
    public partial struct Player
    {
        [PrimaryKey] public ulong PlayerId;
        [SpacetimeDB.Index.BTree] public uint MapId;
        public string Name;
        public ulong  Qi;
        public ulong  QiMaximum;
        public byte   Stufe;
        public float  PosX;
        public float  PosY;
        public ushort Hp;
        public ushort HpMaximum;
        public uint   Tode;      // zählt Tode hoch - Clients erkennen daran Tod+Respawn (Hp allein wäre mehrdeutig)
        public bool   Online;    // Register/Login -> true, ClientDisconnected -> false; NPCs nehmen nur Online-Spieler wahr
        // Sammelbegabung 1-100 wie bei NPC-Menschen (QiFaktor). 0 = noch nicht gewürfelt (Spieler von vor dem
        // 11.12.2026) - Login und QiSammeln würfeln nach. Angehängt mit Default, damit die DB migriert.
        [SpacetimeDB.Default((byte)0)] public byte Begabung;
    }

    // Not Public: password hashes must never be readable via the public SQL/subscription
    // interface (they're the sole login credential - no server-side salting, see Register).
    [SpacetimeDB.Table(Accessor = "Credential")]
    public partial struct Credential
    {
        [PrimaryKey] public ulong PlayerId;
        public string PasswordHash;
    }

    // Public, but deliberately carries no secret: only a pass/fail bit per PlayerId so the
    // client can observe whether its own Login call matched, without ever reading a hash back.
    [SpacetimeDB.Table(Accessor = "LoginAttempt", Public = true)]
    public partial struct LoginAttempt
    {
        [PrimaryKey] public ulong PlayerId;
        public bool Success;
    }

    // Not Public, singleton (Id always 0): the map-editor password hash. Set once via
    // SetEditorPassword (meant to be called from the CLI right after publish, never from
    // web_client JS/git) - deliberately kept out of source control, unlike every other
    // "secret" in this POC.
    [SpacetimeDB.Table(Accessor = "EditorSecret")]
    public partial struct EditorSecret
    {
        [PrimaryKey] public uint Id;
        public string PasswordHash;
    }

    // Public, but carries no secret: just whether this caller's Identity is currently
    // authorized to call EditTile. Keyed by the raw Identity (not the hashed PlayerId used
    // for Player/Credential) since editor.html has no registered player to key off of.
    [SpacetimeDB.Table(Accessor = "EditorSession", Public = true)]
    public partial struct EditorSession
    {
        [PrimaryKey] public Identity Owner;
        public bool Authorized;
    }

    // Not Public: purely an internal identity->playerId link so a relogin from a new
    // connection (new browser tab/device, different Identity) can act as the target
    // account. Written only by Register (to your own new row) or by Login after a
    // successful password check - a client can never bind itself to an arbitrary
    // PlayerId without knowing the password. See SenderPlayerId.
    [SpacetimeDB.Table(Accessor = "PlayerSession")]
    public partial struct PlayerSession
    {
        [PrimaryKey] public Identity Identity;
        public ulong PlayerId;
    }
}
