using System;

namespace Game.Network
{
    public sealed class BattleSyncState
    {
        public long MatchId, StartAtMs, EndAtMs;
        public int CompletedFrame;
        public string SceneKey;
        public BattlePhase Phase;
        public BattleOutcome Outcome;
        public byte RosterMask, RetiredMask;
        public ushort UpperScore, LowerScore, MaxHealth;
        public readonly BattleSyncPlayer[] Players = new BattleSyncPlayer[6];
        public BattleSyncBullet[] Bullets = Array.Empty<BattleSyncBullet>();
        public BattleSyncPickup[] Pickups = Array.Empty<BattleSyncPickup>();
    }

    public struct BattleSyncPlayer
    {
        public FixVec2 Position, Facing;
        public ushort Health;
        public int RespawnFrame;
        public PickupKind HeldPickup;
    }

    public struct BattleSyncBullet
    {
        public uint Id;
        public FixVec2 Position;
    }

    public struct BattleSyncPickup
    {
        public uint Id;
        public PickupKind Kind;
        public FixVec2 Position;
    }
}
