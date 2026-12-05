using System;
using System.Collections.Generic;
using Fantasy;
using Game.Battle.Core;

namespace Game.Network
{
    public enum NetEventKind { Room, Replaced, Disconnected, Balance, Finished, Snapshot, Frame }

    public readonly struct ClientNetEvent
    {
        public readonly ulong Generation;
        public readonly NetEventKind Kind;
        public readonly object Payload;
        public ClientNetEvent(ulong generation, NetEventKind kind, object payload = null)
            => (Generation, Kind, Payload) = (generation, kind, payload);
    }

    public sealed class MemberData
    {
        public readonly long PlayerId, PendingSettlementMatchId;
        public readonly string AccountName;
        public readonly int Seat;
        public readonly bool Ready;
        public readonly uint JoinOrder;
        internal MemberData(RoomMemberView source)
            => (PlayerId, PendingSettlementMatchId, AccountName, Seat, Ready, JoinOrder) =
                (source.PlayerId, source.PendingSettlementMatchId, source.AccountName, source.Seat, source.Ready, source.JoinOrder);
    }

    public sealed class RoomData
    {
        public readonly long Id, Host, MatchId;
        public readonly int Number;
        public readonly ulong Revision;
        public readonly RoomPhase Phase;
        public readonly long[] Seats;
        public readonly MemberData[] Members;
        public static RoomData Copy(RoomView source) => source == null ? null : new RoomData(source);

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

        public MemberData Find(long playerId) => Array.Find(Members, member => member.PlayerId == playerId);
    }

    public sealed class SettlementData
    {
        public long RoomId, MatchId, Balance, BalanceVersion;
        public int FinalFrame, Reward;
        public uint UpperScore, LowerScore, Outcome;

        public static SettlementData Copy(SettlementView view) => view == null ? null : new SettlementData
        {
            RoomId = view.RoomId, MatchId = view.MatchId, Balance = view.Balance, BalanceVersion = view.BalanceVersion,
            FinalFrame = view.FinalFrame, Reward = view.RewardCoins, UpperScore = view.UpperScore,
            LowerScore = view.LowerScore, Outcome = view.PlayerOutcome
        };
    }

    public readonly struct Reply<T>
    {
        public readonly GameError Error;
        public readonly T Value;
        public Reply(GameError error, T value = default) => (Error, Value) = (error, value);
    }

    public sealed class LoginData
    {
        public long PlayerId, Balance, BalanceVersion;
        public EntryPage Entry;
        public RoomData Room;
        public SettlementData Settlement;
    }
}
