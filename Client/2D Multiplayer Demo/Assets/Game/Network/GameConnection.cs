using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Fantasy;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Battle.Core;

namespace Game.Network
{
    /// <summary>管理独占 Fantasy 客户端 Scene、KCP 会话与有序的主线程收包队列。</summary>
    public sealed class GameConnection : IDisposable
    {
        private static readonly TimeSpan ReplyDeadline = TimeSpan.FromSeconds(5);
        private static readonly Dictionary<Scene, GameConnection> Connections = new();
        private static Task _initialization;
        private readonly Queue<ClientNetEvent> _events = new();
        private readonly bool _dispatchRepliesFromQueue;
        private readonly HashSet<Action> _invalidateQueuedReplies = new();
        private Scene _scene;
        private Session _session;
        private TaskCompletionSource<bool> _connecting;
        private bool _connected;

        /// <summary>创建独占会话的连接。页面流程可将 RPC 回包和推送交给同一个主线程队列。</summary>
        /// <param name="dispatchRepliesFromQueue">由 AppFlowController 消费回包时启用。直接调用者直接等待结果。</param>
        public GameConnection(bool dispatchRepliesFromQueue = false) => _dispatchRepliesFromQueue = dispatchRepliesFromQueue;

        /// <summary>当前会话仍属于指定连接代数且可以提交回包。</summary>
        public bool IsCurrentSession(ulong generation) => generation == Generation && _connected;

        public ulong Generation { get; private set; }
        /// <summary>按接收次序读取下一条已复制的网络事件。</summary>
        public bool TryDequeue(out ClientNetEvent item) => _events.TryDequeue(out item);

        /// <summary>每次进入 Play Mode 都清除上一轮的初始化任务和场景登记。</summary>
        /// <remarks>禁用域重载时静态字段会保留，但 Fantasy 的更新组件已随上一轮 Play Mode 销毁。</remarks>
        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetPlaySession()
        {
            _initialization = null;
            Connections.Clear();
        }

        /// <summary>替换旧会话，在同一期限内等待 Fantasy 初始化、场景创建和 KCP 握手。</summary>
        public async Task<bool> Connect(string endpoint)
        {
            InvalidateSession();
            ulong generation = Generation;
            using var timer = new CancellationTokenSource();
            var deadline = Task.Delay(ReplyDeadline, timer.Token);
            var attempt = EstablishSession(endpoint, generation);
            bool connected = await Task.WhenAny(attempt, deadline) == attempt && await attempt;
            timer.Cancel();

            if (!connected && generation == Generation)
                InvalidateSession();
            return connected && IsCurrentSession(generation);
        }

        /// <summary>建立本代连接，过期初始化或场景结果只清理自己创建的资源。</summary>
        private async Task<bool> EstablishSession(string endpoint, ulong generation)
        {
            try
            {
                if (_initialization == null || _initialization.IsFaulted || _initialization.IsCanceled)
                    _initialization = Initialize();
                await _initialization;
                if (generation != Generation)
                    return false;

                var scene = await Scene.Create();
                if (generation != Generation)
                {
                    scene.Dispose();
                    return false;
                }

                _scene = scene;
                Connections.Add(scene, this);
                var completion = _connecting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _session = scene.Connect(endpoint, NetworkProtocolType.KCP, MarkConnected, MarkConnectFailed,
                    MarkDisconnected, false);
                if (!await completion.Task || !IsCurrentSession(generation) || _session == null || _session.IsDisposed)
                    return false;

                _session.AddComponent<SessionHeartbeatComponent>().Start(2000, 8000);
                return true;

                // 切换账号或超时后，旧回调不能重新标记连接成功。
                void MarkConnected()
                {
                    if (generation != Generation)
                        return;
                    _connected = true;
                    completion.TrySetResult(true);
                }

                // 失败回调只结束自己的连接等待。
                void MarkConnectFailed() => completion.TrySetResult(false);

                // 断开通知只能来自正在使用的连接代数。
                void MarkDisconnected()
                {
                    if (generation == Generation)
                        OnDisconnected();
                }
            }
            catch (Exception error)
            {
                // 即使页面已经超时，仍消费异步异常。只报告当前尝试的失败。
                if (generation == Generation)
                    UnityEngine.Debug.LogException(error);
                return false;
            }
        }

        /// <summary>初始化所有连接共享的 Fantasy Unity 运行环境。</summary>
        private static async Task Initialize()
        {
            await Fantasy.Platform.Unity.Entry.Initialize();
        }

        /// <summary>推进连接代数，结束旧回包等待，再销毁 Fantasy Scene。</summary>
        public void InvalidateSession()
        {
            Generation++;
            _connected = false;
            _events.Clear();
            var invalidations = new List<Action>(_invalidateQueuedReplies);
            _invalidateQueuedReplies.Clear();
            foreach (var invalidate in invalidations)
                invalidate();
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

        /// <summary>把当前连接的物理断开排入事件队列。</summary>
        private void OnDisconnected()
        {
            _connected = false;
            _connecting?.TrySetResult(false);
            _events.Enqueue(new ClientNetEvent(Generation, NetEventKind.Disconnected));
        }

        /// <summary>令该连接当前会话失效并释放资源。</summary>
        public void Dispose() => InvalidateSession();

        /// <summary>只接收当前 Scene 登记的当前 Session 推送，避免旧连接消息进入主线程。</summary>
        internal static void Deliver(Session source, NetEventKind kind, object data = null)
        {
            if (source.Scene != null && Connections.TryGetValue(source.Scene, out var owner) &&
                ReferenceEquals(owner._session, source))
                owner._events.Enqueue(new ClientNetEvent(owner.Generation, kind, data));
        }

        /// <summary>等待当前会话的一次 RPC。界面超时最多等待五秒，协议响应仍由接收任务负责清理。</summary>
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

            var received = ReceiveReply(session, generation, request, copy);
            using var timer = new CancellationTokenSource();
            var deadline = Task.Delay(ReplyDeadline, timer.Token);
            if (await Task.WhenAny(received, deadline) != received)
                return new Reply<TValue>(IsCurrentSession(generation) ? GameError.RequestTimedOut : GameError.ConnectionLost);

            timer.Cancel();
            return await received;
        }

        /// <summary>即使界面结束等待，也消费 Fantasy 的最终回复并归还协议对象。</summary>
        private async Task<Reply<TValue>> ReceiveReply<TRequest, TResponse, TValue>(
            Session session, ulong generation, TRequest request, Func<TResponse, TValue> copy)
            where TRequest : class, IRequest
            where TResponse : class, IResponse
        {
            Reply<TValue> result;
            IResponse response = null;
            try
            {
                response = await session.Call(request);
                // 回复先复制为独立数据，才能离开 Fantasy 的协议对象生命周期。
                result = IsCurrentSession(generation) && response is TResponse typed
                    ? new Reply<TValue>((GameError)typed.ErrorCode, copy(typed))
                    : new Reply<TValue>(GameError.ConnectionLost);
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogWarning($"读取联机回包失败：{error.Message}");
                result = new Reply<TValue>(GameError.ConnectionLost);
            }
            finally
            {
                response?.Dispose();
            }

            if (!_dispatchRepliesFromQueue || !IsCurrentSession(generation))
                return result;

            // 让已排在回复之前的房间推送、顶号或结算先变更业务上下文。
            var completion = new TaskCompletionSource<Reply<TValue>>();
            // 会话销毁时结束仍排队的等待者，旧回包无权提交业务结果。
            void InvalidateReply() => completion.TrySetResult(new Reply<TValue>(GameError.ConnectionLost));
            _invalidateQueuedReplies.Add(InvalidateReply);
            // 主线程按到达次序交付回包，然后唤醒当前操作。
            void DeliverReply()
            {
                _invalidateQueuedReplies.Remove(InvalidateReply);
                completion.TrySetResult(result);
            }
            _events.Enqueue(new ClientNetEvent(generation, NetEventKind.RpcReply, (Action)DeliverReply));
            return await completion.Task;
        }

        /// <summary>按原房间 ID、版本和请求 ID 提交开局或原样重试。</summary>
        public Task<Reply<(long Match, ulong Revision, uint Status)>> StartMatch(RoomData room, ulong request)
            => Call<C2G_StartMatchRequest, G2C_StartMatchResponse, (long, ulong, uint)>(
                new C2G_StartMatchRequest { RoomId = room.Id, RequestId = request, ExpectedRevision = room.Revision },
                reply => (reply.MatchId, reply.RoomRevision, reply.StartStatus));

        /// <summary>提交手动重连，回包携带用于与快照会合的对局和请求 ID。</summary>
        public Task<Reply<(long Match, ulong Request)>> Resume(long match, ulong request)
            => Call<C2G_ResumeBattleRequest, G2C_ResumeBattleResponse, (long, ulong)>(
                new C2G_ResumeBattleRequest { MatchId = match, RequestId = request }, reply => (reply.MatchId, reply.RequestId));

        /// <summary>按最后核验帧请求在线恢复快照。</summary>
        public Task<Reply<(long Match, ulong Request)>> Resync(long match, ulong request, int frame)
            => Call<C2G_GetBattleSnapshotRequest, G2C_GetBattleSnapshotResponse, (long, ulong)>(
                new C2G_GetBattleSnapshotRequest { MatchId = match, RequestId = request, LastVerifiedFrame = frame },
                reply => (reply.MatchId, reply.RequestId));

        /// <summary>提交关闭指定房间与对局的结算，复制当前房间投影。</summary>
        public Task<Reply<(long Match, RoomData Room)>> CloseSettlement(long room, long match, ulong request)
            => Call<C2G_CloseSettlementRequest, G2C_CloseSettlementResponse, (long, RoomData)>(
                new C2G_CloseSettlementRequest { RoomId = room, MatchId = match, RequestId = request },
                reply => (reply.MatchId, RoomData.Copy(reply.Room)));

        /// <summary>把输入及其目标帧和序号交给当前 Session，返回是否已接手发送。</summary>
        public bool SendInput(long id, int frame, uint sequence, in FrameInput input)
        {
            if (!_connected || _session == null || _session.IsDisposed)
                return false;
            _session.Send(new C2B_BattleInput
                { MatchId = id, TargetFrame = frame, InputSequence = sequence, Input = BattleWire.Pack(input) });
            return true;
        }

        /// <summary>登录账号并复制入口、身份、余额及可能附带的房间和结算。</summary>
        public Task<Reply<LoginData>> Login(string account)
            => Call<C2G_LoginRequest, G2C_LoginResponse, LoginData>(new C2G_LoginRequest { AccountName = account },
                reply => new LoginData { PlayerId = reply.PlayerId, Balance = reply.Balance, BalanceVersion = reply.BalanceVersion,
                    Entry = (EntryPage)reply.EntryPage, Room = RoomData.Copy(reply.Room), Settlement = SettlementData.Copy(reply.Settlement) });

        /// <summary>以给定幂等请求 ID 创建房间。</summary>
        public Task<Reply<RoomData>> Create(ulong request)
            => Call<C2G_CreateRoomRequest, G2C_CreateRoomResponse, RoomData>(new C2G_CreateRoomRequest { RequestId = request }, reply => RoomData.Copy(reply.Room));

        /// <summary>按公开房间号加入并复制房间投影。</summary>
        public Task<Reply<RoomData>> Join(int code, ulong request)
            => Call<C2G_JoinRoomRequest, G2C_JoinRoomResponse, RoomData>(new C2G_JoinRoomRequest { RoomNo = code, RequestId = request }, reply => RoomData.Copy(reply.Room));

        /// <summary>带成员序号和预期版本请求变更座位。</summary>
        public Task<Reply<RoomData>> Seat(RoomData room, uint joinOrder, int seat, ulong request)
            => Call<C2G_SelectSeatRequest, G2C_SelectSeatResponse, RoomData>(new C2G_SelectSeatRequest
                { RoomId = room.Id, JoinOrder = joinOrder, ExpectedRevision = room.Revision, Seat = seat, RequestId = request },
                reply => RoomData.Copy(reply.Room));

        /// <summary>带成员序号和预期版本请求更新准备标记。</summary>
        public Task<Reply<RoomData>> Ready(RoomData room, uint joinOrder, bool ready, ulong request)
            => Call<C2G_SetReadyRequest, G2C_SetReadyResponse, RoomData>(new C2G_SetReadyRequest
                { RoomId = room.Id, JoinOrder = joinOrder, ExpectedRevision = room.Revision, Ready = ready, RequestId = request },
                reply => RoomData.Copy(reply.Room));

        /// <summary>按已保存房间投影提交退房。</summary>
        public Task<Reply<(long Room, long Match)>> Leave(RoomData room, uint joinOrder, ulong request)
            => Leave(room.Id, joinOrder, room.MatchId, request);

        /// <summary>按退房第一次提交的房间、成员和对局身份重发同一个请求。</summary>
        public Task<Reply<(long Room, long Match)>> Leave(long room, uint joinOrder, long match, ulong request)
            => Call<C2G_LeaveRoomRequest, G2C_LeaveRoomResponse, (long, long)>(new C2G_LeaveRoomRequest
                { RoomId = room, JoinOrder = joinOrder, MatchId = match, RequestId = request },
                reply => (reply.RoomId, reply.MatchId));
    }
}
