using System;
using System.Threading.Tasks;
using Game.Network;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>常驻流程允许切换的页面。加载期保留房间页以便收到退房操作。</summary>
    public enum ClientPage { Login, Lobby, Room, LoadingBattle, Battle, Settlement }

    /// <summary>持有大厅身份、页面导航和主线程联机事件入口。房间写入经 RoomModel 提交。</summary>
    public sealed class AppFlowController : MonoBehaviour
    {
        [SerializeField] private GameObject background;
        [SerializeField] private LoginPageView loginView;
        [SerializeField] private LobbyPageView lobbyView;
        [SerializeField] private RoomPageView roomView;
        [SerializeField] private SettlementPageView settlementView;
        [SerializeField] private string endpoint = "127.0.0.1:20000";
        [SerializeField] private Text feedback;
        private readonly RoomModel _roomModel = new();
        private RoomPageController _roomController;
        private readonly GameConnection _connection = new(dispatchRepliesFromQueue: true);
        private bool _busy, _manualBattle;
        private BattleConnection _battle;
        private SettlementData _settlement;
        private ulong _closeRequest;
        private readonly System.Collections.Generic.HashSet<long> _closedSettlements = new();
#if DEVELOPMENT_BUILD
        internal bool QaSnapshotFirst;
        private RoomData _qaHeldRoom;
#endif
        public BattleConnection Battle => _battle;
        private long _player, _balance, _balanceVersion;
        private Guid _operation;
        private RoomData _room => _roomModel.Current;

        public ClientPage Page { get; private set; }
        public RoomData CurrentRoom => _room;
        public long PlayerId => _player;

        /// <summary>建立常驻页面流程和当前连接独有的房间、战斗控制器。</summary>
        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            _battle = new BattleConnection(_connection);
            _roomController = new RoomPageController(_roomModel, _connection, _battle, ShowError);
            Render();
        }

        /// <summary>连接页面意图与流程。View 随自己的页面显示管理 uGUI 监听。</summary>
        private void OnEnable()
        {
            loginView.LoginRequested += OnLoginRequested;
            lobbyView.CreateRequested += OnCreateRoomRequested;
            lobbyView.JoinRequested += OnJoinRoomRequested;
            lobbyView.BackRequested += OnReturnToLoginRequested;
            roomView.PrimaryRequested += OnRoomPrimaryRequested;
            roomView.SeatRequested += OnSeatRequested;
            roomView.LeaveRequested += OnLeaveRoomRequested;
            settlementView.CloseRequested += OnCloseSettlementRequested;
            _battle.LeaveRequested = OnLeaveBattleRequested;
        }

        /// <summary>对称解绑，防止常驻流程重新启用时重复消费页面意图。</summary>
        private void OnDisable()
        {
            loginView.LoginRequested -= OnLoginRequested;
            lobbyView.CreateRequested -= OnCreateRoomRequested;
            lobbyView.JoinRequested -= OnJoinRoomRequested;
            lobbyView.BackRequested -= OnReturnToLoginRequested;
            roomView.PrimaryRequested -= OnRoomPrimaryRequested;
            roomView.SeatRequested -= OnSeatRequested;
            roomView.LeaveRequested -= OnLeaveRoomRequested;
            settlementView.CloseRequested -= OnCloseSettlementRequested;
            _battle.LeaveRequested = null;
        }

        /// <summary>登录页提交的账号交给连接和登录流程。</summary>
        private void OnLoginRequested(string account) => Run(() => Login(account));

        /// <summary>大厅建房按钮触发一次建房请求。</summary>
        private void OnCreateRoomRequested() => Run(CreateRoom);

        /// <summary>大厅按显示的房间号提交入房请求。</summary>
        private void OnJoinRoomRequested(string number) => Run(() => JoinRoom(number));

        /// <summary>返回登录时结束大厅所属会话。</summary>
        private void OnReturnToLoginRequested() => Reset("");

        /// <summary>读取控制器给出的主按钮动作，点击与显示使用同一套可用条件。</summary>
        private void OnRoomPrimaryRequested()
        {
            var button = GetRoomPrimaryButton();
            if (Page == ClientPage.Room && button.Enabled)
                Run(() => ExecuteRoomPrimaryAction(button.Action));
        }

        /// <summary>只有房间页的合法空座或本座请求会发往 Gate。</summary>
        private void OnSeatRequested(int seat)
        {
            if (Page == ClientPage.Room && _roomController.CanSelectSeat(_player, seat))
                Run(() => SelectSeat(seat));
        }

        /// <summary>房间页退房成功后回大厅。</summary>
        private void OnLeaveRoomRequested()
        {
            if (Page == ClientPage.Room || Page == ClientPage.LoadingBattle)
                Run(() => Leave(false));
        }

        /// <summary>战斗 HUD 退房成功后关闭 Player。</summary>
        private void OnLeaveBattleRequested() => Run(() => Leave(true));

        /// <summary>结算页提交关闭当前结果。</summary>
        private void OnCloseSettlementRequested() => Run(CloseSettlement);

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
                        var incomingRoom = (RoomData)item.Payload;
#if DEVELOPMENT_BUILD
                        if (QaSnapshotFirst && incomingRoom.MatchId != 0)
                        {
                            _qaHeldRoom = incomingRoom;
                            break;
                        }
#endif
                        ApplyRoom(incomingRoom, false);
                        break;
                    case NetEventKind.Snapshot:
                        var snapshot = (Game.Battle.Core.BattleSnapshot)item.Payload;
                        if (_closedSettlements.Contains(snapshot.MatchId) || _settlement?.MatchId == snapshot.MatchId)
                            break;
                        _battle.OnBattleEvent(item);
#if DEVELOPMENT_BUILD
                        if (QaSnapshotFirst && _qaHeldRoom != null)
                        {
                            QaSnapshotFirst = false;
                            ApplyRoom(_qaHeldRoom, false);
                            _qaHeldRoom = null;
                            Debug.Log("QA delivered frame 0 snapshot before active room view.");
                        }
#endif
                        break;
                    case NetEventKind.Frame:
                        _battle.OnBattleEvent(item);
                        break;
                    case NetEventKind.Balance:
                        var balance = ((long Player, long Coins, long Version))item.Payload;
                        if (balance.Player == _player && balance.Version > _balanceVersion)
                        {
                            _balance = balance.Coins;
                            _balanceVersion = balance.Version;
                            Render();
                        }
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
            if (_battle.Running && Page != ClientPage.Battle && Page != ClientPage.Settlement)
            {
                Page = ClientPage.Battle;
                Render();
            }
            else if (_battle.Loading && Page == ClientPage.Room)
            {
                Page = ClientPage.LoadingBattle;
                Render();
            }
            if (_battle.Failed && (Page == ClientPage.LoadingBattle ||
                (Page == ClientPage.Room && feedback.text != _battle.SyncFailureMessage)))
            {
                Page = ClientPage.Room;
                feedback.text = _battle.SyncFailureMessage;
                Render();
            }
        }

        /// <summary>同一页面仅等待一个由按钮发起的操作。仅拥有该操作的回调可以解除忙碌状态。</summary>
        private async void Run(Func<Task> action)
        {
            if (_busy)
                return;
            // 操作标识用于识别迟到的异步回调。切账户或收到结算后，旧操作不能解除新操作的忙碌状态。
            var operation = _operation = Guid.NewGuid();
            _busy = true;
            feedback.text = "";
            Render();
            try
            {
                await action();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                if (operation == _operation)
                    feedback.text = "连接暂不可用。";
            }
            finally
            {
                if (operation == _operation)
                {
                    _busy = false;
                    Render();
                }
            }
        }

        /// <summary>连接 Gate 并按登录投影进入大厅、原房间或待结算。</summary>
        private async Task Login(string account)
        {
            string name = account.Trim();
            if (name.Length == 0)
            {
                feedback.text = "请输入账号。";
                return;
            }
            var operation = _operation;
            bool connected = await _connection.Connect(endpoint);
            if (operation != _operation)
                return;
            if (!connected)
            {
                ShowError(GameError.ConnectionLost);
                return;
            }
            ulong generation = _connection.Generation;
            var result = await _connection.Login(name);
            if (!OwnsReply(operation, generation))
                return;
            if (result.Error != GameError.None)
            {
                ShowError(result.Error);
                return;
            }

            _player = result.Value.PlayerId;
            _balance = result.Value.Balance;
            _balanceVersion = result.Value.BalanceVersion;
            Page = ClientPage.Lobby;
            if (result.Value.Room != null)
            {
                _manualBattle = result.Value.Room.MatchId != 0;
                ApplyRoom(result.Value.Room, true);
                AcceptSettlement(result.Value.Settlement, true);
            }
        }

        /// <summary>提交建房，成功回包可以建立新的房间归属。</summary>
        private async Task CreateRoom()
        {
            var operation = _operation;
            ulong generation = _connection.Generation;
            var result = await _connection.Create(RequestId());
            if (OwnsReply(operation, generation))
                ApplyRoomReply(result, true);
        }

        /// <summary>校验房间号并提交入房请求，仍属于原会话的回包才允许切页。</summary>
        private async Task JoinRoom(string roomNumber)
        {
            if (!int.TryParse(roomNumber, out int number) || number <= 0)
            {
                feedback.text = "请输入有效房间号。";
                return;
            }
            var operation = _operation;
            ulong generation = _connection.Generation;
            var result = await _connection.Join(number, RequestId());
            if (OwnsReply(operation, generation))
                ApplyRoomReply(result, true);
        }

        /// <summary>提交选座，控制器携带当前房间版本和成员身份。</summary>
        private async Task SelectSeat(int seat)
        {
            var operation = _operation;
            ulong generation = _connection.Generation;
            var result = await _roomController.SelectSeat(_player, seat, RequestId());
            if (OwnsReply(operation, generation))
                ApplyRoomReply(result, false);
        }

        /// <summary>按点击时的按钮动作调用具名的业务流程。</summary>
        private async Task ExecuteRoomPrimaryAction(RoomPrimaryAction action)
        {
            switch (action)
            {
                case RoomPrimaryAction.Reconnect:
                    await RequestBattleReconnect();
                    break;
                case RoomPrimaryAction.StartMatch:
                    var operation = _operation;
                    await _roomController.RequestStartMatch(_player, RequestId(), () => _operation == operation);
                    break;
                case RoomPrimaryAction.ToggleReady:
                    await ToggleReady();
                    break;
            }
        }

        /// <summary>请求恢复原对局，战斗流程核对快照与同一操作的回包。</summary>
        private async Task RequestBattleReconnect()
        {
            var operation = _operation;
            ulong generation = _connection.Generation;
            var error = await _battle.Resume(RequestId());
            if (OwnsReply(operation, generation) && Page != ClientPage.Settlement && error != GameError.None)
                ShowError(error);
        }

        /// <summary>切换本人准备状态。当前成员和版本随请求送交 Gate 核对。</summary>
        private async Task ToggleReady()
        {
            var operation = _operation;
            ulong generation = _connection.Generation;
            var result = await _roomController.ToggleReady(_player, RequestId());
            if (OwnsReply(operation, generation))
                ApplyRoomReply(result, false);
        }

        /// <summary>检查操作和连接仍归当前页面所有，避免迟到回包写入新账号或结算。</summary>
        private bool OwnsReply(Guid operation, ulong generation)
            => _operation == operation && _connection.IsCurrentSession(generation);

        /// <summary>等待房间控制器确认退房后，再清理战斗并跨页回大厅。</summary>
        private async Task Leave(bool quitAfterLeaving)
        {
            var operation = _operation;
            var outcome = await _roomController.RequestLeaveRoom(_player, quitAfterLeaving, RequestId(), () => _operation == operation);
            if (outcome == LeaveRoomOutcome.AwaitingConfirmation)
                return;

            _roomModel.Detach();
            _manualBattle = false;
            _roomController.InvalidateRequests();
            _battle.Clear();
            Page = ClientPage.Lobby;
            //if (outcome == LeaveRoomOutcome.QuitPlayer)
            //    Application.Quit();
        }

        /// <summary>处理房间 RPC 的反馈，采用响应中通过版本校验的房间投影。</summary>
        private void ApplyRoomReply(Reply<RoomData> reply, bool attach)
        {
            if (reply.Error != GameError.None)
                ShowError(reply.Error);
            if (reply.Value != null)
                ApplyRoom(reply.Value, attach && reply.Error == GameError.None);
        }

        /// <summary>提交更新的房间投影，并同步战斗资格与页面状态。</summary>
        private void ApplyRoom(RoomData view, bool attach)
        {
            var previous = _room;
            if (!_roomModel.TryApply(view, _player, attach))
                return;
            if (previous != null && (previous.Id != view.Id || previous.Find(_player)?.JoinOrder != view.Find(_player).JoinOrder))
            {
                _roomController.InvalidateRequests();
                _battle.Clear();
            }

            if (view.MatchId == 0 && previous?.MatchId > 0)
                _roomController.ForgetStartRequest();
            if (Page != ClientPage.LoadingBattle && Page != ClientPage.Battle)
                if (Page != ClientPage.Settlement)
                    Page = ClientPage.Room;
            if (view.MatchId == 0)
                _manualBattle = false;
            _battle.SetRoom(view, _player, _manualBattle);
            Render();
        }

        /// <summary>先使旧操作和连接失效，再清理页面与战斗并返回登录。</summary>
        private void Reset(string message)
        {
            _operation = Guid.Empty;
            _connection.InvalidateSession();
            _player = 0;
            _roomModel.Detach();
            _manualBattle = false;
            _roomController.InvalidateRequests();
            _settlement = null;
            _closeRequest = 0;
            _closedSettlements.Clear();
#if DEVELOPMENT_BUILD
            _qaHeldRoom = null;
#endif
            _battle.Clear();
            _busy = false;
            Page = ClientPage.Login;
            feedback.text = message;
            Render();
        }

        /// <summary>用已提交的页面与业务投影刷新各 View。</summary>
        private void Render()
        {
            background.SetActive(Page != ClientPage.Battle);
            loginView.gameObject.SetActive(Page == ClientPage.Login);
            lobbyView.gameObject.SetActive(Page == ClientPage.Lobby);
            roomView.gameObject.SetActive(Page == ClientPage.Room || Page == ClientPage.LoadingBattle);
            settlementView.gameObject.SetActive(Page == ClientPage.Settlement);

            loginView.Render(_busy);
            lobbyView.Render(_balance, _busy);
            settlementView.Render(_settlement, _balance, _busy, _room?.Find(_player)?.Seat ?? -1);
            roomView.Render(_room, _player, GetRoomPrimaryButton(), !_busy,
                !_busy && Page == ClientPage.Room && _room?.Phase == RoomPhase.Waiting);
        }

        /// <summary>房间显示和按钮点击都向控制器读取当前主按钮状态。</summary>
        private RoomPrimaryButton GetRoomPrimaryButton()
            => _roomController.GetPrimaryButton(_player, _busy || Page != ClientPage.Room,
                _manualBattle, !_manualBattle && _roomController.CanRetryStart);

        /// <summary>接收本轮对局唯一的结算，先撤销旧操作与地图资格，再展示服务端结果。</summary>
        private void AcceptSettlement(SettlementData settlement, bool fromLogin = false)
        {
            // 结算可能早于等待房间视图，也可能在关页后重送。用房间、对局与已关闭记录判断是否显示。
            if (settlement == null || _closedSettlements.Contains(settlement.MatchId) || _settlement?.MatchId == settlement.MatchId || _room == null || _room.Id != settlement.RoomId ||
                (!fromLogin && _room.MatchId != settlement.MatchId && _battle.ConfirmedStartMatchId != settlement.MatchId && _battle.MatchId != settlement.MatchId &&
                 _room.Find(_player)?.PendingSettlementMatchId != settlement.MatchId))
                return;

            _operation = Guid.Empty;
            _roomController.InvalidateRequests();
            _battle.Clear();
            _manualBattle = false;
            _busy = false;
            _settlement = settlement;
            _closeRequest = 0;
            if (settlement.BalanceVersion >= _balanceVersion)
            {
                _balanceVersion = settlement.BalanceVersion;
                _balance = settlement.Balance;
            }
            Page = ClientPage.Settlement;
            Render();
        }

        /// <summary>以同一结算和请求 ID 关闭结算，超时仍可重试。</summary>
        private async Task CloseSettlement()
        {
            if (_settlement == null)
                return;
            var operation = _operation;
            var settlement = _settlement;
            ulong generation = _connection.Generation;
            if (_closeRequest == 0)
                _closeRequest = RequestId();
            var result = await _connection.CloseSettlement(settlement.RoomId, settlement.MatchId, _closeRequest);
            if (OwnsReply(operation, generation))
                ApplyCloseSettlementReply(operation, settlement, result);
        }

        /// <summary>核对回包仍与当前操作、房间和结算一致，成功后返回原房。</summary>
        private void ApplyCloseSettlementReply(Guid operation, SettlementData settlement, Reply<(long Match, RoomData Room)> result)
        {
            // 关页回包只属于发请求时展示的那份结算，不能关闭后来打开的页面。
            if (_operation != operation || _settlement != settlement || Page != ClientPage.Settlement ||
                _room?.Id != settlement.RoomId)
                return;
            if (result.Error != GameError.None || result.Value.Match != settlement.MatchId ||
                result.Value.Room?.Id != settlement.RoomId || result.Value.Room.Find(_player) == null)
            {
                ShowError(result.Error == GameError.None ? GameError.RoomContextChanged : result.Error);
                return;
            }
            _closedSettlements.Add(settlement.MatchId);
            _settlement = null;
            _closeRequest = 0;
            _roomController.ForgetStartRequest();
            Page = ClientPage.Room;
            if (result.Value.Room != null)
                ApplyRoom(result.Value.Room, true);
        }

        /// <summary>将 Gate 或网络层错误转换成当前页面可显示的反馈。</summary>
        private void ShowError(GameError error)
        {
            feedback.text = error switch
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
            };
        }

        /// <summary>生成 Gate 用于幂等判断的非零请求 ID。</summary>
        private static ulong RequestId()
        {
            ulong value = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            return value == 0 ? 1 : value;
        }

        /// <summary>先撤销应用操作，再取消本局地图和释放会话，防止晚到回包更新已销毁的页面。</summary>
        private void OnDestroy()
        {
            _operation = Guid.Empty;
            _roomController.InvalidateRequests();
            _settlement = null;
            _battle?.Clear();
            _connection.Dispose();
        }
    }
}
