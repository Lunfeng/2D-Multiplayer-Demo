using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Game.Network;

namespace Game.Client
{
    internal sealed class SettlementFlow
    {
        private readonly ClientAppState _state;
        private readonly ClientSession _session;
        private readonly RoomFlow _room;
        private readonly BattleSession _battle;
        private readonly HashSet<long> _closedMatches = new();

        internal SettlementData Current { get; private set; }
        internal event Action<GameError> Rejected;

        internal SettlementFlow(ClientAppState state, ClientSession session, RoomFlow room, BattleSession battle)
        {
            _state = state;
            _session = session;
            _room = room;
            _battle = battle;
        }

        internal bool BlocksFrame(long matchId) => Current?.MatchId == matchId || _closedMatches.Contains(matchId);

        internal bool TryAccept(SettlementData settlement, bool fromLogin)
        {
            var room = _room.Current;
            if (settlement == null || room?.Id != settlement.RoomId || BlocksFrame(settlement.MatchId))
                return false;

            long matchId = settlement.MatchId;
            if (!fromLogin && room.MatchId != matchId && _battle.ConfirmedStartMatchId != matchId &&
                _battle.MatchId != matchId && room.Find(_state.PlayerId)?.PendingSettlementMatchId != matchId)
                return false;

            Current = settlement;
            return true;
        }

        internal Task CloseAsync() => _session.RunAsync(async operation =>
        {
            var settlement = Current;
            if (settlement == null || _state.Page != ClientPage.Settlement)
                return;

            var connection = _session.Connection;
            ulong generation = connection.Generation;
            var reply = await connection.Api.CloseSettlement(settlement.RoomId, settlement.MatchId);
            if (!_session.OwnsReply(operation, generation) || Current != settlement || _state.Page != ClientPage.Settlement ||
                _room.Current?.Id != settlement.RoomId)
                return;

            var confirmedRoom = reply.Value.Room;
            if (reply.Error != GameError.None || reply.Value.Match != settlement.MatchId ||
                confirmedRoom?.Id != settlement.RoomId || confirmedRoom.Find(_state.PlayerId) == null)
            {
                Rejected?.Invoke(reply.Error == GameError.None ? GameError.RoomContextChanged : reply.Error);
                return;
            }

            _closedMatches.Add(settlement.MatchId);
            Current = null;
            _room.Apply(confirmedRoom, attach: true, navigate: false);
            _state.SetPage(ClientPage.Room);
        });

        internal void Clear()
        {
            Current = null;
            _closedMatches.Clear();
        }
    }
}
