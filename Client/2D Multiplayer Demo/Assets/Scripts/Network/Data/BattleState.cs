using System;
using Game.Network;

namespace Game.Client
{
    /// <summary>一帧由服务端确认的完整战斗快照。</summary>
    public sealed class BattleState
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

        /// <summary>判断候选帧是否属于同局同地图且比当前帧更新，终局帧拒绝推进。</summary>
        internal bool CanAdvanceTo(BattleState next)
            => next != null && Phase != BattlePhase.Finished && next.MatchId == MatchId &&
                next.CompletedFrame > CompletedFrame && next.SceneKey == SceneKey;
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
