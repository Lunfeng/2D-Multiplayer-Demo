using System.Collections.Generic;

namespace Game.Battle.Core
{
    public sealed class BattleState
    {
        public long MatchId { get; internal set; }
        public int CompletedFrame { get; internal set; }
        public BattlePhase Phase { get; internal set; }
        public BattleOutcome Outcome { get; internal set; }
        public int LastPrepareFrame { get; internal set; }
        public int LastBattleFrame { get; internal set; }
        public ushort UpperScore { get; internal set; }
        public ushort LowerScore { get; internal set; }
        public uint RandomState { get; internal set; }
        public int NextPickupFrame { get; internal set; }
        public uint NextObjectId { get; internal set; }
        public byte RosterMask { get; internal set; }
        public byte RetiredMask { get; internal set; }

        internal readonly PlayerState[] PlayerSlots = new PlayerState[6];
        internal readonly List<BulletState> LiveBullets = new();
        internal readonly List<PickupState> LivePickups = new();
        /// <summary>创建空的模拟状态，由模拟入口填入地图及参赛数据。</summary>
        internal BattleState() { }

        /// <summary>读取指定座位的玩家状态副本。</summary>
        public PlayerState GetPlayer(int seat) => PlayerSlots[seat];
        public int BulletCount => LiveBullets.Count;
        /// <summary>读取当前活动子弹列表中指定位置的状态副本。</summary>
        public BulletState GetBullet(int index) => LiveBullets[index];
        public int PickupCount => LivePickups.Count;
        /// <summary>读取当前地面道具列表中指定位置的状态副本。</summary>
        public PickupState GetPickup(int index) => LivePickups[index];
    }
}
