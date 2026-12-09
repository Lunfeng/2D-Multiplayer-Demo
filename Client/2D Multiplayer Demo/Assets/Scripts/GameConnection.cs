using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Fantasy;
using Fantasy.Network;
using Fantasy.Network.Interface;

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
        /// <param name="dispatchRepliesFromQueue">由 GameManager 消费回包时启用。直接调用者直接等待结果。</param>
        public GameConnection(bool dispatchRepliesFromQueue = false)
        {
            _dispatchRepliesFromQueue = dispatchRepliesFromQueue;
            Api = new GameApi(this);
        }

        public GameApi Api { get; }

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
        internal async Task<Reply<TValue>> Call<TRequest, TResponse, TValue>(TRequest request, Func<TResponse, TValue> copy)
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

        internal bool TrySend<T>(T message) where T : IMessage
        {
            if (!_connected || _session == null || _session.IsDisposed)
            {
                message.Dispose();
                return false;
            }

            _session.Send(message);
            return true;
        }
    }
}
