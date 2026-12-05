using System;
using System.Linq;
using System.Threading.Tasks;
using Game.Network;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    public enum ClientPage { Login, Lobby, Room, LoadingBattle, Battle, Settlement }

    // 常驻页面流程的入口。页面状态、登录身份和服务端房间视图都由这里更新。
    public sealed class AppFlowController : MonoBehaviour
    {
        [SerializeField] private string endpoint = "127.0.0.1:20000";
        [SerializeField] private GameObject loginPage, lobbyPage, roomPage, joinDialog;
        [SerializeField] private InputField accountInput, roomNumberInput;
        [SerializeField] private Text balanceText, roomTitle, roomStatus, feedback, primaryLabel;
        [SerializeField] private Button login, create, join, openJoin, closeJoin, back, leave, primary;
        [SerializeField] private Button[] quitButtons, seats;
        [SerializeField] private Text[] seatLabels;
        private readonly GameConnection _connection = new();
        private bool _busy, _modal, _manualBattle;
        private BattleConnection _battle;
        private RoomData _startParameters;
        private ulong _startRequest, _leaveRequest;
        private SettlementData _settlement;
        [SerializeField] private GameObject settlementPage;
        [SerializeField] private Text settlementText;
        [SerializeField] private Button closeSettlement;
        private ulong _closeRequest;
        private readonly System.Collections.Generic.HashSet<long> _closedSettlements = new();
#if DEVELOPMENT_BUILD
        internal bool QaSnapshotFirst;
        private RoomData _qaHeldRoom;
#endif
        public BattleConnection Battle => _battle;
        private long _player, _balance, _balanceVersion;
        private Guid _operation;
        private RoomData _room;

        public ClientPage Page { get; private set; }
        public RoomData CurrentRoom => _room;
        public long PlayerId => _player;

        private void Awake()
        {
            DontDestroyOnLoad(gameObject);
            _battle = new BattleConnection(_connection);
            _battle.LeaveRequested = () => Run(() => Leave(true));
            closeSettlement?.onClick.AddListener(() => Run(CloseSettlement));
            login.onClick.AddListener(() => Run(Login));
            accountInput.onEndEdit.AddListener(_ => { if (Input.GetKeyDown(KeyCode.Return)) Run(Login); });
            create.onClick.AddListener(() => Run(Create));
            join.onClick.AddListener(() => Run(Join));
            leave.onClick.AddListener(() => Run(() => Leave(false)));
            primary.onClick.AddListener(() => Run(Primary));
            openJoin.onClick.AddListener(() => { _modal = true; roomNumberInput.text = ""; Render(); roomNumberInput.ActivateInputField(); });
            closeJoin.onClick.AddListener(() => { _modal = false; Render(); });
            back.onClick.AddListener(() => Reset(" "));
            foreach (var button in quitButtons)
                button.onClick.AddListener(Application.Quit);
            for (int index = 0; index < seats.Length; index++)
            {
                int seat = index;
                seats[index].onClick.AddListener(() => Run(() => Select(seat)));
            }
            Render();
        }

        private void Update()
        {
            // 在 Unity 主线程先消费网络事件，再推进战斗。连接切换前排队的事件不能更新当前页面。
            while (_connection.TryDequeue(out var item))
            {
                if (item.Generation != _connection.Generation)
                    continue;
                switch (item.Kind)
                {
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

            _battle.Tick();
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

        private async Task Login()
        {
            string name = accountInput.text.Trim();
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
            var result = await _connection.Login(name);
            if (operation != _operation)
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

        private async Task Create()
        {
            var operation = _operation;
            var result = await _connection.Create(RequestId());
            if (operation == _operation)
                ApplyRoomReply(result, true);
        }

        private async Task Join()
        {
            if (!int.TryParse(roomNumberInput.text, out int number) || number <= 0)
            {
                feedback.text = "请输入有效房间号。";
                return;
            }
            var operation = _operation;
            var result = await _connection.Join(number, RequestId());
            if (operation == _operation)
                ApplyRoomReply(result, true);
        }

        private async Task Select(int seat)
        {
            var member = _room?.Find(_player);
            if (member == null)
                return;
            var operation = _operation;
            var result = await _connection.Seat(_room, member.JoinOrder, seat, RequestId());
            if (operation == _operation)
                ApplyRoomReply(result, false);
        }

        private async Task Primary()
        {
            var member = _room?.Find(_player);
            if (member == null)
                return;
            if (_manualBattle && _room.MatchId != 0)
            {
                var resumeOperation = _operation;
                var error = await _battle.Resume(RequestId());
                if (_operation == resumeOperation && Page != ClientPage.Settlement && error != GameError.None)
                    ShowError(error);
                return;
            }
            if (_room.Host == _player && !_manualBattle)
            {
                if (_startParameters == null)
                {
                    // 开局超时后复用原请求 ID 和房间版本，以便 Gate 查询或继续处理同一局。
                    _startParameters = _room;
                    _startRequest = RequestId();
                }
                var start = await _connection.StartMatch(_startParameters, _startRequest);
                if (start.Error != GameError.None)
                {
                    ShowError(start.Error);
                    if (start.Error != GameError.ConnectionLost)
                        _startParameters = null;
                }
                return;
            }
            if (_room.Phase != RoomPhase.Waiting)
                return;

            var operation = _operation;
            var result = await _connection.Ready(_room, member.JoinOrder, !member.Ready, RequestId());
            if (operation == _operation)
                ApplyRoomReply(result, false);
        }

        private async Task Leave(bool quitAfterLeaving)
        {
            var member = _room?.Find(_player);
            if (member == null)
                return;
            var operation = _operation;
            if (_leaveRequest == 0)
                _leaveRequest = RequestId();
            if (quitAfterLeaving)
                _battle.BeginLeave(true);
            // 对局中先暂停本地输入，等 Gate 确认退房，再清理战斗场景。
            var result = await _connection.Leave(_room, member.JoinOrder, _leaveRequest);
            if (operation != _operation)
                return;
            if (result.Error != GameError.None)
            {
                _battle.BeginLeave(false);
                if (result.Error != GameError.ConnectionLost)
                    _leaveRequest = 0;
                ShowError(result.Error);
                return;
            }
            _leaveRequest = 0;
            if (_room == null || result.Value.Room != _room.Id || result.Value.Match != _room.MatchId)
                return;

            _room = null;
            _manualBattle = false;
            _startParameters = null;
            _battle.Clear();
            Page = ClientPage.Lobby;
            //if (quitAfterLeaving)
            //    // Windows Player 在这里结束进程。Editor 忽略 Quit，因此会停在上面设置的大厅。
            //    Application.Quit();
        }

        private void ApplyRoomReply(Reply<RoomData> reply, bool attach)
        {
            if (reply.Error != GameError.None)
                ShowError(reply.Error);
            if (reply.Value != null)
                ApplyRoom(reply.Value, attach && reply.Error == GameError.None);
        }

        private void ApplyRoom(RoomData view, bool attach)
        {
            if (view?.Find(_player) == null)
                return;
            // 主动加入或登录可以建立房间上下文。推送只能更新当前房间，并且版本必须更新。
            if (!attach && (_room == null || view.Id != _room.Id))
                return;
            if (_room != null && view.Id == _room.Id && view.Revision <= _room.Revision)
                return;

            if (_room != null && _room.MatchId != 0 && view.MatchId == 0)
                _startParameters = null;
            _room = view;
            _modal = false;
            if (Page != ClientPage.LoadingBattle && Page != ClientPage.Battle)
                if (Page != ClientPage.Settlement)
                    Page = ClientPage.Room;
            if (view.MatchId == 0)
                _manualBattle = false;
            _battle.SetRoom(view, _player, _manualBattle);
            Render();
        }

        private void Reset(string message)
        {
            _operation = Guid.Empty;
            _connection.InvalidateSession();
            _player = 0;
            _room = null;
            _manualBattle = false;
            _startParameters = null;
            _leaveRequest = 0;
            _settlement = null;
            _closeRequest = 0;
            _closedSettlements.Clear();
            _battle.Clear();
            _busy = false;
            _modal = false;
            Page = ClientPage.Login;
            feedback.text = message;
            Render();
        }

        private void Render()
        {
            var background = loginPage.transform.parent.Find("Background");
            background.gameObject.SetActive(Page != ClientPage.Battle);
            loginPage.SetActive(Page == ClientPage.Login);
            lobbyPage.SetActive(Page == ClientPage.Lobby);
            roomPage.SetActive(Page == ClientPage.Room || Page == ClientPage.LoadingBattle);
            settlementPage?.SetActive(Page == ClientPage.Settlement);
            if (closeSettlement != null)
                closeSettlement.interactable = !_busy;
            if (_settlement != null && settlementText != null)
            {
                string result = _settlement.Outcome == 1 ? "胜利" : _settlement.Outcome == 2 ? "失败" : "平局";
                settlementText.text = $"{result}\n\n上队  {_settlement.UpperScore}    {_settlement.LowerScore}  下队\n\n奖励  +{_settlement.Reward}\n金币  {_balance}";
            }
            joinDialog.SetActive(Page == ClientPage.Lobby && _modal);
            login.interactable = !_busy;
            create.interactable = !_busy && !_modal;
            openJoin.interactable = !_busy && !_modal;
            back.interactable = !_busy && !_modal;
            join.interactable = !_busy;
            closeJoin.interactable = !_busy;
            balanceText.text = $"金币  {_balance}";
            if (_room == null)
                return;

            var member = _room.Find(_player);
            bool isHost = _room.Host == _player;
            bool waiting = _room.Phase == RoomPhase.Waiting;
            roomTitle.text = $"房间  {_room.Number}";
            roomStatus.text = isHost ? "你是房主" : member?.Ready == true ? "已准备" : "未准备";
            primaryLabel.text = !waiting ? (_manualBattle ? "重连对局" : "开局中") : isHost ? "开始游戏" : member?.Ready == true ? "取消准备" : "准备";
            bool canStart = _room.Seats.Take(3).Any(id => id != 0) && _room.Seats.Skip(3).Any(id => id != 0)
                && _room.Members.All(entry => entry.Seat >= 0 && entry.PendingSettlementMatchId == 0 &&
                    (entry.PlayerId == _room.Host || entry.Ready));
            primary.interactable = !_busy && member != null && member.Seat >= 0 &&
                (_manualBattle && _room.MatchId != 0 || waiting && member.PendingSettlementMatchId == 0 && (!isHost || canStart));
            leave.interactable = !_busy;
            for (int index = 0; index < seats.Length; index++)
            {
                long player = _room.Seats[index];
                var occupant = _room.Find(player);
                var label = occupant?.AccountName ?? "";
                if (player == _room.Host)
                    label += "  房主";
                else if (occupant?.Ready == true)
                    label += "  已准备";
                seatLabels[index].text = label;
                seats[index].interactable = !_busy && waiting && (player == 0 || player == _player);
            }
        }

        private void AcceptSettlement(SettlementData settlement, bool fromLogin = false)
        {
            // 结算可能早于等待房间视图，也可能在关页后重送。用房间、对局与已关闭记录判断是否显示。
            if (settlement == null || _closedSettlements.Contains(settlement.MatchId) || _settlement?.MatchId == settlement.MatchId || _room == null || _room.Id != settlement.RoomId ||
                (!fromLogin && _room.MatchId != settlement.MatchId && _battle.MatchId != settlement.MatchId &&
                 _room.Find(_player)?.PendingSettlementMatchId != settlement.MatchId))
                return;

            _battle.Clear();
            _manualBattle = false;
            _operation = Guid.Empty;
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

        private async Task CloseSettlement()
        {
            if (_settlement == null)
                return;
            var operation = _operation;
            var settlement = _settlement;
            if (_closeRequest == 0)
                _closeRequest = RequestId();
            var result = await _connection.CloseSettlement(settlement.RoomId, settlement.MatchId, _closeRequest);
            ApplyCloseSettlementReply(operation, settlement, result);
        }

        private void ApplyCloseSettlementReply(Guid operation, SettlementData settlement, Reply<(long Match, RoomData Room)> result)
        {
            // 关页回包只属于发请求时展示的那份结算，不能关闭后来打开的页面。
            if (_operation != operation || _settlement != settlement)
                return;
            if (result.Error != GameError.None || result.Value.Match != settlement.MatchId)
            {
                ShowError(result.Error);
                return;
            }
            _closedSettlements.Add(settlement.MatchId);
            _settlement = null;
            _closeRequest = 0;
            _startParameters = null;
            Page = ClientPage.Room;
            if (result.Value.Room != null)
                ApplyRoom(result.Value.Room, true);
        }

        private void ShowError(GameError error)
        {
            feedback.text = error switch
            {
                GameError.RoomFull => "房间已满。",
                GameError.RoomNotFound => "房间不存在。",
                GameError.SeatOccupied => "这个座位已被占用。",
                GameError.StaleRoomRevision => "房间状态已更新，请重试。",
                GameError.InvalidAccount => "账号需为 1 到 32 个字符。",
                GameError.ConnectionLost => "无法连接到服务器。",
                GameError.GateNotReady or GameError.DatabaseUnavailable => "服务暂不可用，请重试。",
                _ => $"操作失败  ({(uint)error})"
            };
        }

        private static ulong RequestId()
        {
            ulong value = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            return value == 0 ? 1 : value;
        }

        private void OnDestroy()
        {
            _battle?.Clear();
            _connection.Dispose();
        }
    }
}
