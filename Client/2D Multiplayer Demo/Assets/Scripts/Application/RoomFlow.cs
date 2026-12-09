using System;
using System.Threading.Tasks;
using Game.Network;

namespace Game.Client
{
    internal sealed class RoomFlow
    {
        private enum StartReplyStatus : uint { Pending = 1, Active = 2 }

        private readonly ClientAppState _state;
        private readonly ClientSession _session;
        private readonly BattleSession _battle;
        private readonly RoomModel _model = new();
        private GameConnection Connection => _session.Connection;
        private GameApi Api => Connection.Api;

        internal event Action<bool> Changed;
        internal event Action Left;
        internal event Action<GameError> Rejected;

        internal RoomData Current => _model.Current;

        internal RoomFlow(ClientAppState state, ClientSession session, BattleSession battle)
        {
            _state = state;
            _session = session;
            _battle = battle;
        }

        internal Task CreateAsync()
            => _state.Page == ClientPage.Lobby ? RequestRoomAsync(Api.Create, attach: true) : Task.CompletedTask;

        internal Task JoinAsync(int number)
            => _state.Page == ClientPage.Lobby ? RequestRoomAsync(() => Api.Join(number), attach: true) : Task.CompletedTask;

        internal Task SelectSeatAsync(int seat)
        {
            var room = Current;
            long player = _state.PlayerId;
            if (!CanEditWaitingRoom(room, player) || seat < 0 || seat >= room.Seats.Length ||
                (room.Seats[seat] != 0 && room.Seats[seat] != player))
                return Task.CompletedTask;

            return RequestRoomAsync(() => Api.Seat(room.Id, seat), attach: false);
        }

        internal Task SetReadyAsync(bool ready)
        {
            var room = Current;
            return CanEditWaitingRoom(room, _state.PlayerId)
                ? RequestRoomAsync(() => Api.Ready(room.Id, ready), attach: false)
                : Task.CompletedTask;
        }

        private bool CanEditWaitingRoom(RoomData room, long player)
            => _state.Page == ClientPage.Room && room?.Phase == RoomPhase.Waiting && room.Find(player) != null;

        private Task RequestRoomAsync(Func<Task<Reply<RoomData>>> send, bool attach) => _session.RunAsync(async operation =>
        {
            ulong generation = Connection.Generation;
            long? roomId = Current?.Id;
            var reply = await send();
            if (!OwnsRoomReply(operation, generation, roomId))
                return;

            if (reply.Error != GameError.None)
                Rejected?.Invoke(reply.Error);
            if (reply.Value != null)
                Apply(reply.Value, attach && reply.Error == GameError.None);
        });

        internal Task StartMatchAsync() => _session.RunAsync(async operation =>
        {
            var room = Current;
            if (_state.Page != ClientPage.Room || room?.Host != _state.PlayerId)
                return;

            ulong generation = Connection.Generation;
            var reply = await Api.StartMatch(room);
            if (!OwnsRoomReply(operation, generation, room.Id))
                return;

            if (reply.Error != GameError.None)
            {
                _battle.ForgetStartCandidate();
                Rejected?.Invoke(reply.Error);
                return;
            }

            var current = Current;
            if (reply.Value.Match > 0 && reply.Value.Revision > room.Revision &&
                (StartReplyStatus)reply.Value.Status is StartReplyStatus.Pending or StartReplyStatus.Active &&
                (current.MatchId == reply.Value.Match || current.MatchId == 0 && current.Revision < reply.Value.Revision))
                _battle.ConfirmStartMatch(reply.Value.Match);
        });

        internal Task LeaveAsync() => _session.RunAsync(async operation =>
        {
            var room = Current;
            if (room?.Find(_state.PlayerId) == null)
                return;

            ulong generation = Connection.Generation;
            if (room.MatchId != 0 || _battle.MatchId != 0)
                _battle.BeginLeave(true);
            var reply = await Api.Leave(room.Id);
            if (!OwnsRoomReply(operation, generation, room.Id))
                return;

            if (reply.Error != GameError.None || reply.Value != room.Id)
            {
                _battle.BeginLeave(false);
                Rejected?.Invoke(reply.Error == GameError.None ? GameError.RoomContextChanged : reply.Error);
                return;
            }

            Detach();
            Left?.Invoke();
        });

        private bool OwnsRoomReply(Guid operation, ulong generation, long? roomId)
            => _session.OwnsReply(operation, generation) && Current?.Id == roomId;

        internal void Apply(RoomData incoming, bool attach, bool navigate = true)
        {
            if (_model.TryApply(incoming, _state.PlayerId, attach))
                Changed?.Invoke(navigate);
        }

        internal void Detach()
        {
            if (Current == null)
                return;

            _model.Detach();
            Changed?.Invoke(false);
        }
    }
}
