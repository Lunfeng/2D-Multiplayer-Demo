using System;
using System.Threading.Tasks;
using Game.Network;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace Game.Client
{
    /// <summary>常驻流程允许切换的页面。加载期保留房间页以便收到退房操作。</summary>
    public enum ClientPage { Login, Lobby, Room, LoadingBattle, Battle, Settlement }

    /// <summary>持有大厅身份、页面导航和主线程联机事件入口。房间写入经 RoomModel 提交。</summary>
    public sealed class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }
        internal event Action PageChanged;
        internal event Action BusyChanged;
        internal event Action BalanceChanged;
        internal event Action FeedbackChanged;
        internal event Action RoomChanged;
        private string _feedback = "";
        private string _endpoint;
        private readonly RoomModel _roomModel = new();
        private readonly GameConnection _connection = new(dispatchRepliesFromQueue: true);
        private bool _busy;
        private BattleSession _battle;
        private readonly BattleSceneLoader _sceneLoader = new();
        private long _navigation;
        private ClientPage? _returnRetry;
        private SettlementData _settlement;
        private readonly System.Collections.Generic.HashSet<long> _closedSettlements = new();
        private long _player, _balance;
        private Guid _operation;
        private RoomData _room => _roomModel.Current;

        public ClientPage Page { get; private set; }
        public RoomData CurrentRoom => _room;
        public long PlayerId => _player;

        /// <summary>建立常驻页面流程和当前连接独有的房间、战斗控制器。</summary>
        internal static GameManager GetOrCreate() => Instance != null
            ? Instance : new GameObject(nameof(GameManager)).AddComponent<GameManager>();

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            _battle = new BattleSession(_connection);
            _battle.LeaveRequested = OnLeaveBattleRequested;
            _battle.AdmissionReady += EnterBattle;
        }

        internal void SetEndpoint(string endpoint) => _endpoint = endpoint;
        internal bool Busy => _busy;
        internal string Feedback => _feedback;
        internal long Balance => _balance;
        internal SettlementData Settlement => _settlement;
        internal bool RequiresResume => _battle.RequiresResume;
        internal void SetFeedback(string message)
        {
            if (_feedback == message)
                return;
            _feedback = message;
            FeedbackChanged?.Invoke();
        }

        private void SetBusy(bool busy)
        {
            if (_busy == busy)
                return;
            _busy = busy;
            BusyChanged?.Invoke();
        }

        private void SetPage(ClientPage page)
        {
            if (Page == page)
                return;
            Page = page;
            PageChanged?.Invoke();
        }

        private void SetBalance(long balance)
        {
            if (_balance == balance)
                return;
            _balance = balance;
            BalanceChanged?.Invoke();
        }

        private void AcceptLogin(LoginData login)
        {
            _player = login.PlayerId;
            SetBalance(login.Balance);
            if (login.Room == null)
            {
                SetPage(ClientPage.Lobby);
                return;
            }

            _battle.RequireResume(login.Room.MatchId);
            ApplyRoom(login.Room, true, navigate: false);
            if (!AcceptSettlement(login.Settlement, true))
                SetPage(_room == null ? ClientPage.Lobby : ClientPage.Room);
        }

        private void OnLeaveBattleRequested() => _ = LeaveRoomAsync();

        /// <summary>依到达顺序交付服务端推送和 RPC，再推进当前帧的战斗与页面状态。</summary>
        private void Update()
        {
            // 在 Unity 主线程先消费网络事件，再推进战斗。连接切换前排队的事件不能更新当前页面。
            while (_connection.TryDequeue(out var item))
            {
                if (item.Generation != _connection.Generation)
                    continue;
                switch (item.Kind)
                {
                    case NetEventKind.RpcReply:
                        ((Action)item.Payload)();
                        break;
                    case NetEventKind.Room:
                        ApplyRoom((RoomData)item.Payload, false);
                        break;
                    case NetEventKind.Frame:
                        var frame = (BattleFrameUpdate)item.Payload;
                        if (_closedSettlements.Contains(frame.MatchId) || _settlement?.MatchId == frame.MatchId)
                            break;
                        _battle.OnBattleEvent(item);
                        break;
                    case NetEventKind.Balance:
                        var balance = ((long Player, long Coins))item.Payload;
                        if (balance.Player == _player)
                            SetBalance(balance.Coins);
                        break;
                    case NetEventKind.Finished:
                        AcceptSettlement((SettlementData)item.Payload);
                        break;
                    case NetEventKind.Replaced:
                        Reset("此账号已在另一客户端登录。");
                        break;
                    case NetEventKind.Disconnected:
                        Reset("连接已断开，请重新登录。");
                        break;
                }
            }

            _battle.Tick(Time.realtimeSinceStartupAsDouble);
        }

        private void EnterBattle(BattleSyncState state)
        {
            long navigation = ++_navigation;
            _returnRetry = null;
            SetPage(ClientPage.LoadingBattle);

            _sceneLoader.Load(state.SceneKey, loaded => BindBattle(navigation, state.MatchId, loaded),
                error => BattleLoadFailed(navigation, error));
        }

        private void BindBattle(long navigation, long matchId, Scene scene)
        {
            if (navigation != _navigation || Page != ClientPage.LoadingBattle || _battle.MatchId != matchId)
                return;

            var control = FindBattleControl(scene);
            if (control == null)
            {
                BattleLoadFailed(navigation, $"Scene {scene.path} is missing {nameof(BattleSceneControl)}.");
                return;
            }

            _battle.BindLoadedMap(control);
            SetPage(ClientPage.Battle);
        }

        private void BattleLoadFailed(long navigation, string reason)
        {
            if (navigation != _navigation)
                return;

            _battle.FailAdmission(reason);
            SetFeedback("对局同步失败。");
            ReturnToBoot(ClientPage.Room);
        }

        private void ReturnToBoot(ClientPage destination)
        {
            long navigation = ++_navigation;
            _returnRetry = null;
            SetPage(destination);
            _sceneLoader.Load(BattleSceneLoader.BootScene, _ => { },
                error => ShowReturnFailure(navigation, destination, error));
        }

        private void ShowReturnFailure(long navigation, ClientPage destination, string error)
        {
            if (navigation != _navigation)
                return;

            Debug.LogError(error);
            var control = FindBattleControl(SceneManager.GetActiveScene());
            if (control == null)
            {
                _returnRetry = destination;
                return;
            }

            control.SetSyncStatus("无法返回大厅，请点击退出重试。");
            control.BindLeave(() => ReturnToBoot(destination));
            control.SetLeaveEnabled(true);
        }

        private void OnGUI()
        {
            if (_returnRetry is ClientPage destination &&
                GUI.Button(new Rect(16, 16, 230, 40), "无法返回大厅，点击重试"))
                ReturnToBoot(destination);
        }

        private static BattleSceneControl FindBattleControl(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var control = root.GetComponentInChildren<BattleSceneControl>();
                if (control != null)
                    return control;
            }
            return null;
        }

        private async Task Run(Func<Guid, Task> action)
        {
            if (_busy)
                return;

            var operation = _operation = Guid.NewGuid();
            SetFeedback("");
            SetBusy(true);
            try
            {
                await action(operation);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                if (operation == _operation)
                    SetFeedback("连接暂不可用。");
            }
            finally
            {
                if (operation == _operation)
                    SetBusy(false);
            }
        }

        private bool OwnsReply(Guid operation, ulong generation)
            => _operation == operation && _connection.IsCurrentSession(generation);

        internal Task LoginAsync(string account) => Run(async operation =>
        {
            if (Page != ClientPage.Login)
                return;

            bool connected = await _connection.Connect(_endpoint);
            if (operation != _operation)
                return;
            if (!connected)
            {
                ShowError(GameError.ConnectionLost);
                return;
            }

            ulong generation = _connection.Generation;
            var result = await _connection.Login(account);
            if (!OwnsReply(operation, generation))
                return;
            if (result.Error == GameError.None)
                AcceptLogin(result.Value);
            else
                ShowError(result.Error);
        });

        internal Task CreateRoomAsync()
            => Page == ClientPage.Lobby ? RequestRoomAsync(_connection.Create, true) : Task.CompletedTask;

        internal Task JoinRoomAsync(int number)
            => Page == ClientPage.Lobby ? RequestRoomAsync(() => _connection.Join(number), true) : Task.CompletedTask;

        internal Task SelectSeatAsync(int seat)
        {
            var room = _room;
            if (Page != ClientPage.Room || room?.Phase != RoomPhase.Waiting || room.Find(_player) == null ||
                seat < 0 || seat >= room.Seats.Length || (room.Seats[seat] != 0 && room.Seats[seat] != _player))
                return Task.CompletedTask;

            return RequestRoomAsync(() => _connection.Seat(room.Id, seat), false);
        }

        internal Task SetReadyAsync(bool ready)
        {
            var room = _room;
            if (Page != ClientPage.Room || room?.Phase != RoomPhase.Waiting || room.Find(_player) == null)
                return Task.CompletedTask;

            return RequestRoomAsync(() => _connection.Ready(room.Id, ready), false);
        }

        private Task RequestRoomAsync(Func<Task<Reply<RoomData>>> send, bool attach) => Run(async operation =>
        {
            ulong generation = _connection.Generation;
            long? roomId = _room?.Id;
            var result = await send();
            if (OwnsReply(operation, generation) && _room?.Id == roomId)
                ApplyRoomReply(result, attach);
        });

        private enum StartReplyStatus : uint { Pending = 1, Active = 2 }

        internal Task StartMatchAsync() => Run(async operation =>
        {
            var room = _room;
            if (Page != ClientPage.Room || room?.Host != _player)
                return;

            ulong generation = _connection.Generation;
            var reply = await _connection.StartMatch(room);
            var current = _room;
            if (!OwnsReply(operation, generation) || current?.Id != room.Id)
                return;
            if (reply.Error != GameError.None)
            {
                _battle.ForgetStartCandidate();
                ShowRoomError(reply.Error);
                return;
            }

            if (reply.Value.Match > 0 && reply.Value.Revision > room.Revision &&
                (StartReplyStatus)reply.Value.Status is StartReplyStatus.Pending or StartReplyStatus.Active &&
                (current.MatchId == reply.Value.Match || current.MatchId == 0 && current.Revision < reply.Value.Revision))
                _battle.ConfirmStartMatch(reply.Value.Match);
        });

        internal Task ResumeMatchAsync() => Run(async operation =>
        {
            if (Page != ClientPage.Room)
                return;

            ulong generation = _connection.Generation;
            var error = await _battle.Resume(RequestId());
            if (OwnsReply(operation, generation) && Page != ClientPage.Settlement && error != GameError.None)
                ShowError(error);
        });

        internal Task CloseSettlementAsync() => Run(async operation =>
        {
            var settlement = _settlement;
            if (settlement == null || Page != ClientPage.Settlement)
                return;

            ulong generation = _connection.Generation;
            var result = await _connection.CloseSettlement(settlement.RoomId, settlement.MatchId);
            if (OwnsReply(operation, generation))
                ApplyCloseSettlementReply(settlement, result);
        });

        internal Task LeaveRoomAsync() => Run(async operation =>
        {
            var room = _room;
            if (room?.Find(_player) == null)
                return;

            ulong generation = _connection.Generation;
            if (room.MatchId != 0 || _battle.MatchId != 0)
                _battle.BeginLeave(true);
            var result = await _connection.Leave(room.Id);
            if (!OwnsReply(operation, generation) || _room?.Id != room.Id)
                return;
            if (result.Error != GameError.None || result.Value != room.Id)
            {
                _battle.BeginLeave(false);
                ShowRoomError(result.Error == GameError.None ? GameError.RoomContextChanged : result.Error);
                return;
            }

            DetachRoom();
            _battle.Clear();
            ReturnToBoot(ClientPage.Lobby);
        });

        /// <summary>处理房间 RPC 的反馈，采用响应中通过版本校验的房间投影。</summary>
        private void ApplyRoomReply(Reply<RoomData> reply, bool attach)
        {
            if (reply.Error != GameError.None)
                ShowRoomError(reply.Error);
            if (reply.Value != null)
                ApplyRoom(reply.Value, attach && reply.Error == GameError.None);
        }

        /// <summary>提交更新的房间投影，并同步战斗资格与页面状态。</summary>
        private void ApplyRoom(RoomData view, bool attach, bool navigate = true)
        {
            if (!_roomModel.TryApply(view, _player, attach))
                return;

            bool leftBattle = _battle.SetRoom(view.Id, view.MatchId, view.Find(_player)?.Seat ?? -1);
            if (navigate)
            {
                if (leftBattle && Page is ClientPage.Battle or ClientPage.LoadingBattle)
                    ReturnToBoot(ClientPage.Room);
                else if (Page is ClientPage.Login or ClientPage.Lobby)
                    SetPage(ClientPage.Room);
            }
            RoomChanged?.Invoke();
        }

        private void DetachRoom()
        {
            if (_room == null)
                return;

            _roomModel.Detach();
            RoomChanged?.Invoke();
        }

        /// <summary>先使旧操作和连接失效，再清理页面与战斗并返回登录。</summary>
        internal void Reset(string message)
        {
            _operation = Guid.Empty;
            _connection.InvalidateSession();
            _player = 0;
            _settlement = null;
            _closedSettlements.Clear();
            _battle.Clear();
            DetachRoom();
            SetBalance(0);
            SetBusy(false);
            SetFeedback(message);
            ReturnToBoot(ClientPage.Login);
        }

        /// <summary>接收本轮对局唯一的结算，先撤销旧操作与地图资格，再展示服务端结果。</summary>
        private bool AcceptSettlement(SettlementData settlement, bool fromLogin = false)
        {
            // 结算可能早于等待房间视图，也可能在关页后重送。用房间、对局与已关闭记录判断是否显示。
            if (settlement == null || _closedSettlements.Contains(settlement.MatchId) || _settlement?.MatchId == settlement.MatchId || _room == null || _room.Id != settlement.RoomId ||
                (!fromLogin && _room.MatchId != settlement.MatchId && _battle.ConfirmedStartMatchId != settlement.MatchId && _battle.MatchId != settlement.MatchId &&
                 _room.Find(_player)?.PendingSettlementMatchId != settlement.MatchId))
                return false;

            _operation = Guid.Empty;
            _battle.Clear();
            SetBusy(false);
            _settlement = settlement;
            ReturnToBoot(ClientPage.Settlement);
            return true;
        }

        /// <summary>核对回包仍与当前操作、房间和结算一致，成功后返回原房。</summary>
        private void ApplyCloseSettlementReply(SettlementData settlement, Reply<(long Match, RoomData Room)> result)
        {
            // 关页回包只属于发请求时展示的那份结算，不能关闭后来打开的页面。
            if (_settlement != settlement || Page != ClientPage.Settlement ||
                _room?.Id != settlement.RoomId)
                return;
            if (result.Error != GameError.None || result.Value.Match != settlement.MatchId ||
                result.Value.Room?.Id != settlement.RoomId || result.Value.Room.Find(_player) == null)
            {
                ShowRoomError(result.Error == GameError.None ? GameError.RoomContextChanged : result.Error);
                return;
            }
            _closedSettlements.Add(settlement.MatchId);
            _settlement = null;
            ApplyRoom(result.Value.Room, true, navigate: false);
            SetPage(ClientPage.Room);
        }

        private void ShowRoomError(GameError error)
        {
            if (error is GameError.RequestTimedOut or GameError.ConnectionLost)
                Reset("房间操作结果未确认，请重新登录以恢复当前状态。");
            else
                ShowError(error);
        }

        /// <summary>将 Gate 或网络层错误转换成当前页面可显示的反馈。</summary>
        private void ShowError(GameError error)
        {
            SetFeedback(error switch
            {
                GameError.RoomFull => "房间已满。",
                GameError.RoomNotFound => "房间不存在。",
                GameError.SeatOccupied => "这个座位已被占用。",
                GameError.StaleRoomRevision => "房间状态已更新，请重试。",
                GameError.InvalidAccount => "账号需为 1 到 32 个字符。",
                GameError.RequestTimedOut => "服务器响应超时，请重试。",
                GameError.ConnectionLost => "无法连接到服务器。",
                GameError.GateNotReady or GameError.DatabaseUnavailable => "服务暂不可用，请重试。",
                _ => $"操作失败  ({(uint)error})"
            });
        }

        /// <summary>生成用于匹配战斗恢复 RPC 回包的请求 ID。</summary>
        private static ulong RequestId()
        {
            ulong value = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            return value == 0 ? 1 : value;
        }

        /// <summary>先撤销应用操作，再取消本局地图和释放会话，防止晚到回包更新已销毁的页面。</summary>
        private void OnDestroy()
        {
            if (Instance != this)
                return;

            Instance = null;
            _operation = Guid.Empty;
            _settlement = null;
            _sceneLoader.Dispose();
            _battle.Dispose();
            _connection.Dispose();
        }
    }
}
