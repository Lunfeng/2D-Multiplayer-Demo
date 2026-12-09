using System;
using System.Threading.Tasks;
using Game.Network;
using UnityEngine;

namespace Game.Client
{
    internal sealed class ClientSession : IDisposable
    {
        private readonly ClientAppState _state;
        private Guid _operation;

        internal GameConnection Connection { get; } = new(dispatchRepliesFromQueue: true);
        internal string Endpoint { get; set; }
        internal event Action<LoginData> LoggedIn;
        internal event Action<GameError> LoginRejected;

        internal ClientSession(ClientAppState state) => _state = state;

        internal Task LoginAsync(string account) => RunAsync(async operation =>
        {
            if (_state.Page != ClientPage.Login)
                return;

            bool connected = await Connection.Connect(Endpoint);
            if (operation != _operation)
                return;
            if (!connected)
            {
                LoginRejected?.Invoke(GameError.ConnectionLost);
                return;
            }

            ulong generation = Connection.Generation;
            var reply = await Connection.Api.Login(account);
            if (!OwnsReply(operation, generation))
                return;

            if (reply.Error == GameError.None)
                LoggedIn?.Invoke(reply.Value);
            else
                LoginRejected?.Invoke(reply.Error);
        });

        internal async Task RunAsync(Func<Guid, Task> action)
        {
            if (_state.Busy)
                return;

            var operation = _operation = Guid.NewGuid();
            _state.SetFeedback("");
            _state.SetBusy(true);
            try
            {
                await action(operation);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                if (operation == _operation)
                    _state.SetFeedback("连接暂不可用。");
            }
            finally
            {
                if (operation == _operation)
                    _state.SetBusy(false);
            }
        }

        internal bool OwnsReply(Guid operation, ulong generation)
            => _operation == operation && Connection.IsCurrentSession(generation);

        internal void CancelOperation() => _operation = Guid.Empty;

        internal void Invalidate()
        {
            CancelOperation();
            Connection.InvalidateSession();
        }

        public void Dispose()
        {
            CancelOperation();
            Connection.Dispose();
        }
    }
}
