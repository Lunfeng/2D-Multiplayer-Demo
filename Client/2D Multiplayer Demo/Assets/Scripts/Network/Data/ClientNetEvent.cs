using System;
using Game.Client;

namespace Game.Network
{
    /// <summary>主线程队列承载的推送、断线及 RPC 回包类型。</summary>
    public enum NetEventKind { Room, Replaced, Disconnected, Balance, Finished, Frame }

    /// <summary>已经从协议复制的网络推送或断开通知。</summary>
    public readonly struct ClientNetEvent
    {
        public readonly NetEventKind Kind;
        public readonly object Payload;
        /// <summary>封装事件及该类型对应的载荷。</summary>
        public ClientNetEvent(NetEventKind kind, object payload = null)
            => (Kind, Payload) = (kind, payload);
    }

    /// <summary>可在主线程及页面之间传递的结算结果，金额和发奖时的余额由 Gate 提交。</summary>
    public sealed class SettlementData
    {
        public long RoomId, MatchId, Balance;
        public int Reward;
        public uint BlueScore, RedScore, Outcome;
    }

    /// <summary>一次 RPC 的错误码和独立回包投影，没有业务结果时使用默认值。</summary>
    public readonly struct Reply<T>
    {
        public readonly GameError Error;
        public readonly T Value;
        /// <summary>封装传输或 Gate 的错误码及已复制的业务字段。</summary>
        public Reply(GameError error, T value = default) => (Error, Value) = (error, value);
    }

    /// <summary>登录成功后的入口投影。</summary>
    public sealed class LoginData
    {
        public long PlayerId, Balance;
        public EntryPage Entry;
        public RoomData Room;
        public SettlementData Settlement;
    }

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

        /// <summary>构造一条战斗表现事件，携带参与座位、对象和结果等可选数据。</summary>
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
