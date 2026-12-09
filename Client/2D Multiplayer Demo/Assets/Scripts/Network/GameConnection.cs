using System;
using System.Collections.Generic;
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
        private Scene _scene;
        private Session _session;
        private TaskCompletionSource<bool> _connecting;

        private string endpoint = "127.0.0.1:8081";

        //public long ServerNowMs => _scene?.GetComponent<SessionHeartbeatComponent>() ?? 0;

        /// <summary>按接收次序读取下一条已复制的网络事件。</summary>
        public bool TryDequeue(out ClientNetEvent item)
        {
            return _events.TryDequeue(out item);
        }

        public async Task<bool> Connect()
        {
            Disconnect();
            try
            {
                if (_initialization == null || _initialization.IsFaulted || _initialization.IsCanceled)
                    _initialization = Initialize();
                await _initialization;

                _scene = await Scene.Create();
                Connections.Add(_scene, this);
                var completion = _connecting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _session = _scene.Connect(endpoint, NetworkProtocolType.KCP,
                    () => completion.TrySetResult(true), () => completion.TrySetResult(false), OnDisconnected, false);
                if (!await completion.Task || _session == null)
                {
                    Disconnect();
                    return false;
                }

                _connecting = null;
                _session.AddComponent<SessionHeartbeatComponent>().Start(2000, 8000);
                return true;
            }
            catch
            {
                Disconnect();
                throw;
            }
        }

        private static async Task Initialize()
        {
            await Fantasy.Platform.Unity.Entry.Initialize();
        }

        public void Disconnect()
        {
            _connecting?.TrySetResult(false);
            _connecting = null;
            if (_scene != null)
            {
                Connections.Remove(_scene);
                _scene.Dispose();
                _scene = null;
            }
            _session = null;
            _events.Clear();
        }

        private void OnDisconnected()
        {
            _connecting?.TrySetResult(false);
            _events.Enqueue(new ClientNetEvent(NetEventKind.Disconnected));
        }

        public void Dispose()
        {
            Disconnect();
        }

        internal static void Deliver(Session source, NetEventKind kind, object data = null)
        {
            if (source.Scene != null && Connections.TryGetValue(source.Scene, out var owner))
                owner._events.Enqueue(new ClientNetEvent(kind, data));
        }

        internal async Task<Reply<TValue>> Call<TRequest, TResponse, TValue>(TRequest request, Func<TResponse, TValue> copy)
            where TRequest : class, IRequest
            where TResponse : class, IResponse
        {
            if (_session == null)
            {
                request.Dispose();
                return new Reply<TValue>(GameError.ConnectionLost);
            }

            var reply = ReadReply(_session, request, copy);
            return await Task.WhenAny(reply, Task.Delay(ReplyDeadline)) == reply
                ? await reply
                : new Reply<TValue>(GameError.RequestTimedOut);
        }

        private static async Task<Reply<TValue>> ReadReply<TRequest, TResponse, TValue>(
            Session session, TRequest request, Func<TResponse, TValue> copy)
            where TRequest : class, IRequest
            where TResponse : class, IResponse
        {
            try
            {
                using var response = await session.Call(request);
                return response is TResponse typed
                    ? new Reply<TValue>((GameError)typed.ErrorCode, copy(typed))
                    : new Reply<TValue>(GameError.ConnectionLost);
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogWarning($"读取联机回包失败：{error.Message}");
                return new Reply<TValue>(GameError.ConnectionLost);
            }
        }

        internal bool TrySend<T>(T message) where T : IMessage
        {
            if (_session == null || _session.IsDisposed)
            {
                message.Dispose();
                return false;
            }

            _session.Send(message);
            return true;
        }
    }
}
