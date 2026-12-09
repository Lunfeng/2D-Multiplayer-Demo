namespace Game.Battle.Core
{
    public enum BattleEventKind : byte
    {
        PlayerRetired = 1,
        PlayerRespawned,
        PickupUsed,
        PickupSpawned,
        PickupCollected,
        BulletFired,
        BulletHit,
        PlayerDied,
        MatchEnded
    }

    public readonly struct BattleEvent
    {
        public const byte NoSeat = byte.MaxValue;
        public readonly BattleEventKind Kind;
        public readonly int Frame;
        public readonly byte Seat, TargetSeat;
        public readonly uint ObjectId, PointId;
        public readonly PickupKind Pickup;
        public readonly int Amount, Health;
        public readonly ushort UpperScore, LowerScore;
        public readonly BattleOutcome Outcome;

        /// <summary>构造一条帧事件，保存相关座位、对象编号和当时的结算或属性数据。</summary>
        public BattleEvent(BattleEventKind kind, int frame, byte seat = NoSeat, byte targetSeat = NoSeat,
            uint objectId = 0, uint pointId = 0, PickupKind pickup = PickupKind.None, int amount = 0,
            int health = 0, ushort upperScore = 0, ushort lowerScore = 0,
            BattleOutcome outcome = BattleOutcome.Pending)
        {
            Kind = kind;
            Frame = frame;
            Seat = seat;
            TargetSeat = targetSeat;
            ObjectId = objectId;
            PointId = pointId;
            Pickup = pickup;
            Amount = amount;
            Health = health;
            UpperScore = upperScore;
            LowerScore = lowerScore;
            Outcome = outcome;
        }
    }
}
