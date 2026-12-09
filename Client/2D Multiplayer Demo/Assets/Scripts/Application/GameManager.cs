using System;
using System.Threading.Tasks;
using Game.Network;
using Fantasy.Helper;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace Game.Client
{
    /// <summary>组装客户端流程，协调页面导航和主线程网络消息。</summary>
    public sealed class GameManager : SingletonMono<GameManager>
    {
        internal ClientPageManager pageManager { get; } = new();
        internal event Action RoomChanged;
        private ClientSession _session;
        private readonly RoomModel _room = new();
        private BattleSession _battle;
        private readonly SceneManager _scenes = SceneManager.Instance;

        public ClientPage Page => pageManager.Page;
        public long PlayerId => pageManager.PlayerId;
        public RoomData CurrentRoom => _room.Current;

        /// <summary>将应用入口保留在场景切换之间，并创建网络会话与战斗会话。</summary>
        protected override void Init()
        {
            DontDestroyOnLoad(gameObject);
            _session = new ClientSession();
            _battle = new BattleSession(_session);
            _battle.AdmissionReady += EnterBattle;
        }

        internal SettlementData Settlement => _room.CurrentSettlement;
        internal bool RequiresResume => _battle.RequiresResume;
        /// <summary>将提示或错误文本交给页面状态发布。</summary>
        internal void SetFeedback(string message) => pageManager.SetFeedback(message);

        /// <summary>应用登录回包，根据已有房间和待处理结算选择页面。</summary>
        private void AcceptLogin(LoginData login)
        {
            pageManager.SetPlayer(login.PlayerId, login.Balance);
            if (login.Room == null)
            {
                pageManager.SetPage(ClientPage.Lobby);
                return;
            }

            _battle.RequireResume(login.Room.MatchId);
            ApplyRoom(login.Room, attach: true);
            if (!AcceptSettlement(login.Settlement, fromLogin: true))
                pageManager.SetPage(CurrentRoom == null ? ClientPage.Lobby : ClientPage.Room);
        }

        //private void OnLeaveBattleRequested() => _ = LeaveRoomAsync();

        /// <summary>处理服务端推送，再推进当前帧的战斗状态。</summary>
        private void Update()
        {
            var connection = _session.Connection;
            while (connection.TryDequeue(out var item))
            {
                switch (item.Kind)
                {
                    case NetEventKind.Room:
                        ApplyRoom((RoomData)item.Payload, attach: false);
                        break;
                    case NetEventKind.Frame:
                        var frame = (ServerFrameUpdate)item.Payload;
                        if (_room.BlocksFrame(frame.MatchId))
                            break;
                        _battle.OnFrame(frame, Time.realtimeSinceStartupAsDouble);
                        break;
                    case NetEventKind.Balance:
                        var balance = ((long Player, long Coins))item.Payload;
                        if (balance.Player == PlayerId)
                            pageManager.SetBalance(balance.Coins);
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

        /// <summary>切换到加载页，并在战斗场景加载完成后绑定对局。</summary>
        private void EnterBattle(BattleState state)
        {
            pageManager.SetPage(ClientPage.LoadingBattle);
            //_scenes.Load(state.SceneKey, BindBattle, BattleLoadFailed);
            _scenes.LoadScene(SceneEnum.Battle, (scene) =>
            {
                _battle.BindLoadedMap(Time.realtimeSinceStartupAsDouble);
                pageManager.SetPage(ClientPage.Battle);
            },
            BattleLoadFailed);
        }

        /// <summary>为当前战斗会话添加调用方传入的事件监听。</summary>
        public void BindBattle(Action<BattleState, byte, BattleEvent[]> OnFrameReady, Action OnSyncStalled = default, Action<bool> OnLeaveAvailabilityChanged = default, Action OnMapUnbound = default)
        {
            if(OnFrameReady != default)
                _battle.FrameReady += OnFrameReady;
            if (OnSyncStalled != default)
                _battle.SyncStalled += OnSyncStalled;
            if (OnLeaveAvailabilityChanged != default)
                _battle.LeaveAvailabilityChanged += OnLeaveAvailabilityChanged;
            if (OnMapUnbound != default)
                _battle.MapUnbound += OnMapUnbound;
        }

        /// <summary>从当前战斗会话移除调用方传入的事件监听。</summary>
        public void UnbindBattle(Action<BattleState, byte, BattleEvent[]> OnFrameReady, Action OnSyncStalled = default, Action<bool> OnLeaveAvailabilityChanged = default, Action OnMapUnbound = default)
        {
            if (OnFrameReady != default)
                _battle.FrameReady -= OnFrameReady;
            if (OnSyncStalled != default)
                _battle.SyncStalled -= OnSyncStalled;
            if (OnLeaveAvailabilityChanged != default)
                _battle.LeaveAvailabilityChanged -= OnLeaveAvailabilityChanged;
            if (OnMapUnbound != default)
                _battle.MapUnbound -= OnMapUnbound;
        }

        /// <summary>标记进场失败，显示错误并返回房间页。</summary>
        private void BattleLoadFailed(SceneEnum scene)
        {
            _battle.FailAdmission();
            Debug.LogWarning($"Battle sync failed match={_battle.MatchId}");
            SetFeedback("对局同步失败。");
            ReturnToBoot(ClientPage.Room);
        }

        /// <summary>设置返回后的页面并加载 Boot 场景。</summary>
        private void ReturnToBoot(ClientPage destination)
        {
            pageManager.SetPage(destination);
            _scenes.LoadScene(SceneEnum.Boot);
        }

        /// <summary>从登录页发起连接和登录，并应用服务端返回的账号状态。</summary>
        internal Task LoginAsync(string account) => RunAsync(async () =>
        {
            if (Page != ClientPage.Login)
                return;

            var reply = await _session.LoginAsync(account);
            if (reply.Error == GameError.None)
                AcceptLogin(reply.Value);
            else
                ShowError(reply.Error);
        });

        /// <summary>从大厅发起建房，成功后附着到返回的房间。</summary>
        internal Task CreateRoomAsync()
            => Page == ClientPage.Lobby ? RequestRoomAsync(_session.Create, attach: true) : Task.CompletedTask;

        /// <summary>按房间号从大厅发起入房。</summary>
        internal Task JoinRoomAsync(int number)
            => Page == ClientPage.Lobby ? RequestRoomAsync(() => _session.Join(number), attach: true) : Task.CompletedTask;

        /// <summary>在房间允许选座时，向服务端提交座位变更。</summary>
        internal Task SelectSeatAsync(int seat)
        {
            var room = CurrentRoom;
            return Page == ClientPage.Room && _room.CanSelectSeat(seat, PlayerId)
                ? RequestRoomAsync(() => _session.Seat(room.Id, seat), attach: false)
                : Task.CompletedTask;
        }

        /// <summary>在等待阶段为当前房间成员提交准备状态。</summary>
        internal Task SetReadyAsync(bool ready)
        {
            var room = CurrentRoom;
            if (Page != ClientPage.Room || room?.Phase != RoomPhase.Waiting || room.Find(PlayerId) == null)
                return Task.CompletedTask;

            return RequestRoomAsync(() => _session.Ready(room.Id, ready), attach: false);
        }

        /// <summary>执行房间请求，显示请求错误并按需应用返回的房间投影。</summary>
        private Task RequestRoomAsync(Func<Task<Reply<RoomData>>> request, bool attach) => RunAsync(async () =>
        {
            var reply = await request();
            if (reply.Error != GameError.None)
                ShowRoomError(reply.Error);

            if (ApplyRoom(reply.Value, attach && reply.Error == GameError.None) && attach && Page == ClientPage.Lobby)
                pageManager.SetPage(ClientPage.Room);
        });

        /// <summary>由房主发送开局请求，并把返回的对局编号交给战斗会话。</summary>
        internal Task StartMatchAsync() => RunAsync(async () =>
        {
            var room = CurrentRoom;
            if (Page != ClientPage.Room || room?.Host != PlayerId)
                return;

            var reply = await _session.StartMatch(room);
            if (reply.Error == GameError.None)
                _battle.ConfirmStartMatch(reply.Value);
            else
            {
                _battle.ForgetStartCandidate();
                ShowRoomError(reply.Error);
            }
        });

        /// <summary>从房间请求恢复已有对局，并显示失败原因。</summary>
        internal Task ResumeMatchAsync() => RunAsync(async () =>
        {
            if (Page != ClientPage.Room)
                return;

            var error = await _battle.Resume();
            if (error != GameError.None)
                ShowError(error);
        });

        /// <summary>确认关闭本局结算，应用返回的房间状态并切回房间页。</summary>
        internal Task CloseSettlementAsync() => RunAsync(async () =>
        {
            var settlement = Settlement;
            if (Page != ClientPage.Settlement || settlement == null)
                return;

            var reply = await _session.CloseSettlement(settlement.RoomId, settlement.MatchId);
            if (reply.Error != GameError.None)
            {
                ShowRoomError(reply.Error);
                return;
            }

            _room.CompleteSettlement(settlement.MatchId, reply.Value, PlayerId);
            SyncRoom();
            pageManager.SetPage(ClientPage.Room);
        });

        /// <summary>暂停本地战斗输入后请求离房，根据结果恢复输入或返回大厅。</summary>
        internal Task LeaveRoomAsync() => RunAsync(async () =>
        {
            var room = CurrentRoom;
            if (room?.Find(PlayerId) == null)
                return;

            _battle.BeginLeave(true);
            var reply = await _session.Leave(room.Id);
            if (reply.Error != GameError.None)
            {
                _battle.BeginLeave(false);
                ShowRoomError(reply.Error);
                return;
            }

            _battle.Clear();
            _room.Detach();
            RoomChanged?.Invoke();
            ReturnToBoot(ClientPage.Lobby);
        });

        /// <summary>执行一项客户端操作，并在完成或异常后释放忙碌状态。</summary>
        private async Task RunAsync(Func<Task> action)
        {
            if (pageManager.Busy)
                return;

            pageManager.SetBusy(true);
            SetFeedback("");
            try
            {
                await action();
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                SetFeedback("连接暂不可用。 ");
            }
            finally
            {
                pageManager.SetBusy(false);
            }
        }

        /// <summary>根据操作类型尝试附着或更新房间投影，成功时同步关联状态。</summary>
        private bool ApplyRoom(RoomData snapshot, bool attach)
        {
            bool applied = attach
                ? _room.TryAttach(snapshot, PlayerId)
                : _room.TryUpdate(snapshot, PlayerId);
            if (applied)
                SyncRoom();
            return applied;
        }

        /// <summary>将最新房间和本地座位同步给战斗会话，并通知房间页面刷新。</summary>
        private void SyncRoom()
        {
            var room = CurrentRoom;
            if (room != null)
            {
                bool leftBattle = _battle.SetRoom(room.Id, room.MatchId, room.Find(PlayerId)?.Seat ?? -1);
                if (leftBattle && Page is ClientPage.Battle or ClientPage.LoadingBattle)
                    ReturnToBoot(ClientPage.Room);
            }
            RoomChanged?.Invoke();
        }

        /// <summary>断开连接，清理应用状态并返回登录。</summary>
        internal void Reset(string message)
        {
            _session.Disconnect();
            _battle.Clear();
            pageManager.SetPlayer(0, 0);
            _room.Detach();
            RoomChanged?.Invoke();
            SetFeedback(message);
            ReturnToBoot(ClientPage.Login);
        }

        /// <summary>接收有效结算，结束战斗并展示服务端结果。</summary>
        private bool AcceptSettlement(SettlementData settlement, bool fromLogin = false)
        {
            if (!_room.TryAcceptSettlement(settlement, PlayerId, _battle.SettlementMatchId, fromLogin))
                return false;

            _battle.Clear();
            ReturnToBoot(ClientPage.Settlement);
            return true;
        }

        /// <summary>处理房间操作错误，连接丢失或结果超时时要求重新登录。</summary>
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

        /// <summary>在应用入口销毁时清理战斗监听和会话资源。</summary>
        protected override void OnDestroy()
        {
            if (SingletonMono<GameManager>.Instance != this)
                return;

            _battle.AdmissionReady -= EnterBattle;
            _battle.Dispose();
            _session.Dispose();
            base.OnDestroy();
        }
    }
}
