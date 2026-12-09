using System;
using System.Threading.Tasks;
using Game.Network;
using Fantasy.Helper;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace Game.Client
{
    /// <summary>常驻流程允许切换的页面。加载期保留房间页以便收到退房操作。</summary>
    public enum ClientPage { Login, Lobby, Room, LoadingBattle, Battle, Settlement }

    /// <summary>组装客户端流程，协调页面导航和主线程网络消息。</summary>
    public sealed class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }
        internal ClientAppState State { get; } = new();
        internal event Action RoomChanged;
        private ClientSession _session;
        private RoomFlow _roomFlow;
        private BattleSession _battle;
        private readonly BattleSceneLoader _sceneLoader = new();
        private long _navigation;
        private ClientPage? _returnRetry;
        private SettlementFlow _settlementFlow;
        private RoomData _room => _roomFlow?.Current;

        public ClientPage Page => State.Page;
        public RoomData CurrentRoom => _room;
        public long PlayerId => State.PlayerId;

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
            _session = new ClientSession(State);
            _session.LoggedIn += AcceptLogin;
            _session.LoginRejected += ShowError;
            _battle = new BattleSession(_session.Connection);
            _battle.AdmissionReady += EnterBattle;
            _roomFlow = new RoomFlow(State, _session, _battle);
            _roomFlow.Changed += OnRoomChanged;
            _roomFlow.Rejected += ShowRoomError;
            _roomFlow.Left += OnRoomLeft;
            _settlementFlow = new SettlementFlow(State, _session, _roomFlow, _battle);
            _settlementFlow.Rejected += ShowRoomError;
        }

        internal void SetEndpoint(string endpoint) => _session.Endpoint = endpoint;
        internal SettlementData Settlement => _settlementFlow.Current;
        internal bool RequiresResume => _battle.RequiresResume;
        internal void SetFeedback(string message) => State.SetFeedback(message);

        private void AcceptLogin(LoginData login)
        {
            State.SetPlayer(login.PlayerId, login.Balance);
            if (login.Room == null)
            {
                State.SetPage(ClientPage.Lobby);
                return;
            }

            _battle.RequireResume(login.Room.MatchId);
            _roomFlow.Apply(login.Room, true, navigate: false);
            if (!AcceptSettlement(login.Settlement, true))
                State.SetPage(_room == null ? ClientPage.Lobby : ClientPage.Room);
        }

        private void OnLeaveBattleRequested() => _ = LeaveRoomAsync();

        /// <summary>依到达顺序交付服务端推送和 RPC，再推进当前帧的战斗与页面状态。</summary>
        private void Update()
        {
            // 在 Unity 主线程先消费网络事件，再推进战斗。连接切换前排队的事件不能更新当前页面。
            var connection = _session.Connection;
            while (connection.TryDequeue(out var item))
            {
                if (item.Generation != connection.Generation)
                    continue;
                switch (item.Kind)
                {
                    case NetEventKind.RpcReply:
                        ((Action)item.Payload)();
                        break;
                    case NetEventKind.Room:
                        _roomFlow.Apply((RoomData)item.Payload, false);
                        break;
                    case NetEventKind.Frame:
                        var frame = (BattleFrameUpdate)item.Payload;
                        if (_settlementFlow.BlocksFrame(frame.MatchId))
                            break;
                        _battle.OnBattleEvent(item, Time.realtimeSinceStartupAsDouble);
                        break;
                    case NetEventKind.Balance:
                        var balance = ((long Player, long Coins))item.Payload;
                        if (balance.Player == PlayerId)
                            State.SetBalance(balance.Coins);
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

            _battle.Tick(Time.realtimeSinceStartupAsDouble, TimeHelper.ServerNow);
        }

        private void EnterBattle(BattleSyncState state)
        {
            long navigation = ++_navigation;
            _returnRetry = null;
            State.SetPage(ClientPage.LoadingBattle);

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

            control.BindBattle(_battle, OnLeaveBattleRequested);
            State.SetPage(ClientPage.Battle);
        }

        private void BattleLoadFailed(long navigation, string reason)
        {
            if (navigation != _navigation)
                return;

            _battle.FailAdmission();
            Debug.LogWarning($"Battle sync failed match={_battle.MatchId} {reason}");
            SetFeedback("对局同步失败。");
            ReturnToBoot(ClientPage.Room);
        }

        private void ReturnToBoot(ClientPage destination)
        {
            long navigation = ++_navigation;
            _returnRetry = null;
            State.SetPage(destination);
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

        internal Task LoginAsync(string account) => _session.LoginAsync(account);

        internal Task CreateRoomAsync() => _roomFlow.CreateAsync();

        internal Task JoinRoomAsync(int number) => _roomFlow.JoinAsync(number);

        internal Task SelectSeatAsync(int seat) => _roomFlow.SelectSeatAsync(seat);

        internal Task SetReadyAsync(bool ready) => _roomFlow.SetReadyAsync(ready);

        internal Task StartMatchAsync() => _roomFlow.StartMatchAsync();

        internal Task ResumeMatchAsync() => _session.RunAsync(async operation =>
        {
            if (Page != ClientPage.Room)
                return;

            ulong generation = _session.Connection.Generation;
            var error = await _battle.Resume(RequestId());
            if (_session.OwnsReply(operation, generation) && Page != ClientPage.Settlement && error != GameError.None)
                ShowError(error);
        });

        internal Task CloseSettlementAsync() => _settlementFlow.CloseAsync();

        internal Task LeaveRoomAsync() => _roomFlow.LeaveAsync();

        private void OnRoomLeft()
        {
            _battle.Clear();
            ReturnToBoot(ClientPage.Lobby);
        }

        private void OnRoomChanged(bool navigate)
        {
            var view = _roomFlow.Current;
            if (view != null)
            {
                bool leftBattle = _battle.SetRoom(view.Id, view.MatchId, view.Find(PlayerId)?.Seat ?? -1);
                if (navigate)
                {
                    if (leftBattle && Page is ClientPage.Battle or ClientPage.LoadingBattle)
                        ReturnToBoot(ClientPage.Room);
                    else if (Page is ClientPage.Login or ClientPage.Lobby)
                        State.SetPage(ClientPage.Room);
                }
            }
            RoomChanged?.Invoke();
        }

        /// <summary>先使旧操作和连接失效，再清理页面与战斗并返回登录。</summary>
        internal void Reset(string message)
        {
            _session.Invalidate();
            _settlementFlow.Clear();
            _battle.Clear();
            State.SetPlayer(0, 0);
            _roomFlow.Detach();
            State.SetBusy(false);
            SetFeedback(message);
            ReturnToBoot(ClientPage.Login);
        }

        /// <summary>接收本轮对局唯一的结算，先撤销旧操作与地图资格，再展示服务端结果。</summary>
        private bool AcceptSettlement(SettlementData settlement, bool fromLogin = false)
        {
            if (!_settlementFlow.TryAccept(settlement, fromLogin))
                return false;

            _session.CancelOperation();
            _battle.Clear();
            State.SetBusy(false);
            ReturnToBoot(ClientPage.Settlement);
            return true;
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
            _session.CancelOperation();
            _sceneLoader.Dispose();
            _settlementFlow.Rejected -= ShowRoomError;
            _settlementFlow.Clear();
            _roomFlow.Changed -= OnRoomChanged;
            _roomFlow.Rejected -= ShowRoomError;
            _roomFlow.Left -= OnRoomLeft;
            _battle.AdmissionReady -= EnterBattle;
            _battle.Dispose();
            _session.LoggedIn -= AcceptLogin;
            _session.LoginRejected -= ShowError;
            _session.Dispose();
        }
    }
}
