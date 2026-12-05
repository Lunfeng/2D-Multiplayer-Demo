using System;
using System.Collections.Generic;
using Fantasy;
using Game.Battle.Core;

namespace Game.Network
{
    /// <summary>主线程队列承载的推送、断线及 RPC 回包类型。</summary>
    public enum NetEventKind { Room, Replaced, Disconnected, Balance, Finished, Snapshot, Frame, RpcReply }

    /// <summary>已经从协议复制的网络事件。代数标识它所归属的客户端会话。</summary>
    public readonly struct ClientNetEvent
    {
        public readonly ulong Generation;
        public readonly NetEventKind Kind;
        public readonly object Payload;
        /// <summary>按来源连接代数封装事件及该类型对应的载荷。</summary>
        public ClientNetEvent(ulong generation, NetEventKind kind, object payload = null)
            => (Generation, Kind, Payload) = (generation, kind, payload);
    }

    /// <summary>服务端房间成员投影。加入序号用于区分退房后重新加入的成员身份。</summary>
    public sealed class MemberData
    {
        public readonly long PlayerId, PendingSettlementMatchId;
        public readonly string AccountName;
        public readonly int Seat;
        public readonly bool Ready;
        public readonly uint JoinOrder;
        /// <summary>从池化协议复制当前房间成员信息。</summary>
        internal MemberData(RoomMemberView source)
            => (PlayerId, PendingSettlementMatchId, AccountName, Seat, Ready, JoinOrder) =
                (source.PlayerId, source.PendingSettlementMatchId, source.AccountName, source.Seat, source.Ready, source.JoinOrder);
    }

    /// <summary>服务端某版本的房间投影，包含房主、活动对局和六座归属。</summary>
    public sealed class RoomData
    {
        public readonly long Id, Host, MatchId;
        public readonly int Number;
        public readonly ulong Revision;
        public readonly RoomPhase Phase;
        public readonly long[] Seats;
        public readonly MemberData[] Members;
        /// <summary>复制房间协议，无投影时返回 null。</summary>
        public static RoomData Copy(RoomView source) => source == null ? null : new RoomData(source);

        /// <summary>从协议复制数组与成员，保证回收消息后投影仍有效。</summary>
        private RoomData(RoomView source)
        {
            Id = source.RoomId;
            Host = source.HostPlayerId;
            MatchId = source.ActiveMatchId;
            Number = source.RoomNo;
            Revision = source.Revision;
            Phase = (RoomPhase)source.Phase;
            Seats = source.SeatOwners.ToArray();
            Members = source.Members.ConvertAll(member => new MemberData(member)).ToArray();
        }

        /// <summary>按玩家 ID 查找当前版本的成员，缺席时返回 null。</summary>
        public MemberData Find(long playerId) => Array.Find(Members, member => member.PlayerId == playerId);
    }

    /// <summary>可在主线程及页面之间传递的结算结果，金额和余额版本由 Gate 提交。</summary>
    public sealed class SettlementData
    {
        public long RoomId, MatchId, Balance, BalanceVersion;
        public int FinalFrame, Reward;
        public uint UpperScore, LowerScore, Outcome;

        /// <summary>复制结算协议，无结果时返回 null。</summary>
        public static SettlementData Copy(SettlementView view) => view == null ? null : new SettlementData
        {
            RoomId = view.RoomId, MatchId = view.MatchId, Balance = view.Balance, BalanceVersion = view.BalanceVersion,
            FinalFrame = view.FinalFrame, Reward = view.RewardCoins, UpperScore = view.UpperScore,
            LowerScore = view.LowerScore, Outcome = view.PlayerOutcome
        };
    }

    /// <summary>一次 RPC 的错误码和独立回包投影，没有业务结果时使用默认值。</summary>
    public readonly struct Reply<T>
    {
        public readonly GameError Error;
        public readonly T Value;
        /// <summary>封装传输或 Gate 的错误码及已复制的业务字段。</summary>
        public Reply(GameError error, T value = default) => (Error, Value) = (error, value);
    }

    /// <summary>登录成功后的入口投影，由 GameConnection 从回包复制。</summary>
    public sealed class LoginData
    {
        public long PlayerId, Balance, BalanceVersion;
        public EntryPage Entry;
        public RoomData Room;
        public SettlementData Settlement;
    }
}
