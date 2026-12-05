using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fantasy;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Battle.Core;

namespace Game.Network
{
    // 管理 Fantasy 客户端 Scene、KCP Session 和供 Unity 主线程消费的事件队列。
    public sealed class GameConnection : IDisposable
    {
        private static readonly Dictionary<Scene, GameConnection> Connections = new();
        private static Task _initialization;
        private readonly Queue<ClientNetEvent> _events = new();
        private Scene _scene;
        private Session _session;
        private TaskCompletionSource<bool> _connecting;
        private bool _connected;

        public ulong Generation { get; private set; }
        public bool TryDequeue(out ClientNetEvent item) => _events.TryDequeue(out item);

        public async Task<bool> Connect(string endpoint)
        {
            InvalidateSession();
            ulong generation = Generation;
            await (_initialization ??= Initialize());
            var scene = await Scene.Create();
            if (generation != Generation)
            {
                scene.Dispose();
                return false;
            }

            _scene = scene;
            Connections.Add(scene, this);
            var completion = _connecting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _session = scene.Connect(endpoint, NetworkProtocolType.KCP,
                () => { if (generation == Generation) { _connected = true; completion.TrySetResult(true); } },
                () => completion.TrySetResult(false),
                () => { if (generation == Generation) OnDisconnected(); }, false);
            bool connected = await completion.Task;
            if (connected && generation == Generation && _session != null && !_session.IsDisposed)
                _session.AddComponent<SessionHeartbeatComponent>().Start(2000, 8000);
            if (!connected && generation == Generation)
                InvalidateSession();
            return connected && generation == Generation;
        }

        private static async Task Initialize()
        {
            await Fantasy.Platform.Unity.Entry.Initialize();
        }

        // 先推进连接代数，让尚未返回的连接回调和 RPC 自动失效，再释放旧 Scene。
        public void InvalidateSession()
        {
            Generation++;
            _connected = false;
            _events.Clear();
            _connecting?.TrySetResult(false);
            _connecting = null;
            if (_scene != null)
            {
                Connections.Remove(_scene);
                _scene.Dispose();
            }
            _scene = null;
            _session = null;
        }

        private void OnDisconnected()
        {
            _connected = false;
            _connecting?.TrySetResult(false);
            _events.Enqueue(new ClientNetEvent(Generation, NetEventKind.Disconnected));
        }

        public void Dispose() => InvalidateSession();

        // 推送必须来自登记的 Scene 和当前的 Session 实例，避免旧连接的消息进入队列。
        internal static void Deliver(Session source, NetEventKind kind, object data = null)
        {
            if (source.Scene != null && Connections.TryGetValue(source.Scene, out var owner) &&
                ReferenceEquals(owner._session, source))
                owner._events.Enqueue(new ClientNetEvent(owner.Generation, kind, data));
        }

        public async Task<Reply<TValue>> Call<TRequest, TResponse, TValue>(TRequest request, Func<TResponse, TValue> copy)
            where TRequest : class, IRequest
            where TResponse : class, IResponse
        {
            var session = _session;
            ulong generation = Generation;
            if (!_connected || session == null || session.IsDisposed)
            {
                request.Dispose();
                return new Reply<TValue>(GameError.ConnectionLost);
            }

            var response = await session.Call(request);
            try
            {
                if (Generation != generation || !_connected)
                    return new Reply<TValue>(GameError.ConnectionLost);
                if (!(response is TResponse typed))
                    return new Reply<TValue>(GameError.ConnectionLost);
                // 先把响应复制成独立数据，再在 finally 中归还池化的协议对象。
                return new Reply<TValue>((GameError)typed.ErrorCode, copy(typed));
            }
            finally
            {
                response?.Dispose();
            }
        }

        public Task<Reply<(long Match, ulong Revision, uint Status)>> StartMatch(RoomData room, ulong request)
            => Call<C2G_StartMatchRequest, G2C_StartMatchResponse, (long, ulong, uint)>(
                new C2G_StartMatchRequest { RoomId = room.Id, RequestId = request, ExpectedRevision = room.Revision },
                reply => (reply.MatchId, reply.RoomRevision, reply.StartStatus));

        public Task<Reply<(long Match, ulong Request)>> Resume(long match, ulong request)
            => Call<C2G_ResumeBattleRequest, G2C_ResumeBattleResponse, (long, ulong)>(
                new C2G_ResumeBattleRequest { MatchId = match, RequestId = request }, reply => (reply.MatchId, reply.RequestId));

        public Task<Reply<(long Match, ulong Request)>> Resync(long match, ulong request, int frame)
            => Call<C2G_GetBattleSnapshotRequest, G2C_GetBattleSnapshotResponse, (long, ulong)>(
                new C2G_GetBattleSnapshotRequest { MatchId = match, RequestId = request, LastVerifiedFrame = frame },
                reply => (reply.MatchId, reply.RequestId));

        public Task<Reply<(long Match, RoomData Room)>> CloseSettlement(long room, long match, ulong request)
            => Call<C2G_CloseSettlementRequest, G2C_CloseSettlementResponse, (long, RoomData)>(
                new C2G_CloseSettlementRequest { RoomId = room, MatchId = match, RequestId = request },
                reply => (reply.MatchId, RoomData.Copy(reply.Room)));

        public bool SendInput(long id, int frame, uint sequence, in FrameInput input)
        {
            if (!_connected || _session == null || _session.IsDisposed)
                return false;
            _session.Send(new C2B_BattleInput
                { MatchId = id, TargetFrame = frame, InputSequence = sequence, Input = BattleWire.Pack(input) });
            return true;
        }

        public Task<Reply<LoginData>> Login(string account)
            => Call<C2G_LoginRequest, G2C_LoginResponse, LoginData>(new C2G_LoginRequest { AccountName = account },
                reply => new LoginData { PlayerId = reply.PlayerId, Balance = reply.Balance, BalanceVersion = reply.BalanceVersion,
                    Entry = (EntryPage)reply.EntryPage, Room = RoomData.Copy(reply.Room), Settlement = SettlementData.Copy(reply.Settlement) });

        public Task<Reply<RoomData>> Create(ulong request)
            => Call<C2G_CreateRoomRequest, G2C_CreateRoomResponse, RoomData>(new C2G_CreateRoomRequest { RequestId = request }, reply => RoomData.Copy(reply.Room));

        public Task<Reply<RoomData>> Join(int code, ulong request)
            => Call<C2G_JoinRoomRequest, G2C_JoinRoomResponse, RoomData>(new C2G_JoinRoomRequest { RoomNo = code, RequestId = request }, reply => RoomData.Copy(reply.Room));

        public Task<Reply<RoomData>> Seat(RoomData room, uint joinOrder, int seat, ulong request)
            => Call<C2G_SelectSeatRequest, G2C_SelectSeatResponse, RoomData>(new C2G_SelectSeatRequest
                { RoomId = room.Id, JoinOrder = joinOrder, ExpectedRevision = room.Revision, Seat = seat, RequestId = request },
                reply => RoomData.Copy(reply.Room));

        public Task<Reply<RoomData>> Ready(RoomData room, uint joinOrder, bool ready, ulong request)
            => Call<C2G_SetReadyRequest, G2C_SetReadyResponse, RoomData>(new C2G_SetReadyRequest
                { RoomId = room.Id, JoinOrder = joinOrder, ExpectedRevision = room.Revision, Ready = ready, RequestId = request },
                reply => RoomData.Copy(reply.Room));

        public Task<Reply<(long Room, long Match)>> Leave(RoomData room, uint joinOrder, ulong request)
            => Call<C2G_LeaveRoomRequest, G2C_LeaveRoomResponse, (long, long)>(new C2G_LeaveRoomRequest
                { RoomId = room.Id, JoinOrder = joinOrder, MatchId = room.MatchId, RequestId = request },
                reply => (reply.RoomId, reply.MatchId));
    }
}
