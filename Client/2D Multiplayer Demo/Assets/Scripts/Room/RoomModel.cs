using Fantasy.Network;
using Game.Network;
using System;
using System.Collections.Generic;

namespace Game.Client
{
    /// <summary>保存当前账号附着的房间投影，只在主线程由房间流程写入。</summary>
    public sealed class RoomModel
    {
        private readonly HashSet<long> _closedMatches = new();

        public RoomData Current { get; private set; }
        public SettlementData CurrentSettlement { get; private set; }

        /// <summary>登录恢复或进房成功后建立房间归属。</summary>
        public bool TryAttach(RoomData snapshot, long playerId)
        {
            if (snapshot?.Find(playerId) == null)
                return false;
            if (Current?.Id == snapshot.Id)
                return TryUpdate(snapshot, playerId);

            Detach();
            Current = snapshot;
            return true;
        }

        /// <summary>提交当前房间的新版本。</summary>
        public bool TryUpdate(RoomData snapshot, long playerId)
        {
            if (Current == null || snapshot == null || Current.Id != snapshot.Id ||
                snapshot.Revision <= Current.Revision || snapshot.Find(playerId) == null)
                return false;

            Current = snapshot;
            return true;
        }

        public bool CanSelectSeat(int seat, long playerId)
            => Current?.Phase == RoomPhase.Waiting && Current.Find(playerId) is { Ready: false } &&
                Current.IsSeatAvailable(seat);

        public bool BlocksFrame(long matchId)
            => CurrentSettlement?.MatchId == matchId || _closedMatches.Contains(matchId);

        public bool TryAcceptSettlement(SettlementData settlement, long playerId, long battleMatchId, bool fromLogin)
        {
            if (settlement == null || Current == null || Current.Id != settlement.RoomId || BlocksFrame(settlement.MatchId))
                return false;

            long matchId = settlement.MatchId;
            if (!fromLogin && Current.MatchId != matchId && battleMatchId != matchId &&
                Current.Find(playerId)?.PendingSettlementMatchId != matchId)
                return false;

            CurrentSettlement = settlement;
            return true;
        }

        public void CompleteSettlement(long matchId, RoomData snapshot, long playerId)
        {
            _closedMatches.Add(matchId);
            CurrentSettlement = null;
            TryUpdate(snapshot, playerId);
        }

        public void Detach()
        {
            Current = null;
            CurrentSettlement = null;
            _closedMatches.Clear();
        }
    }
    /// <summary>服务端房间成员投影。加入序号用于区分退房后重新加入的成员身份。</summary>
    public sealed class MemberData
    {
        public readonly long PlayerId, PendingSettlementMatchId;
        public readonly string AccountName;
        public readonly int Seat;
        public readonly bool Ready;
        internal MemberData(long playerId, long pendingSettlementMatchId, string accountName, int seat, bool ready)
            => (PlayerId, PendingSettlementMatchId, AccountName, Seat, Ready) =
                (playerId, pendingSettlementMatchId, accountName, seat, ready);
    }

    /// <summary>服务端某版本的房间投影，包含房主、活动对局和六座归属。</summary>
    public sealed class RoomData
    {
        internal const int SeatsPerTeam = 3;

        public readonly long Id, Host, MatchId;
        public readonly int Number;
        public readonly ulong Revision;
        public readonly RoomPhase Phase;
        public readonly long[] Seats;
        public readonly MemberData[] Members;
        internal RoomData(long id, long host, long matchId, int number, ulong revision, RoomPhase phase,
            long[] seats, MemberData[] members)
        {
            (Id, Host, MatchId, Number, Revision, Phase) = (id, host, matchId, number, revision, phase);
            Seats = seats;
            Members = members;
        }

        /// <summary>按玩家 ID 查找当前版本的成员，缺席时返回 null。</summary>
        public MemberData Find(long playerId) => Array.Find(Members, member => member.PlayerId == playerId);

        internal static Team TeamForSeat(int seat) => seat < SeatsPerTeam ? Team.Blue : Team.Red;

        public bool IsSeatAvailable(int seat)
        {
            if (seat < 0 || seat >= Seats.Length)
                return false;
            var playerId = Seats[seat];
            return playerId == 0 || Find(playerId) == null;
        }
    }
}
