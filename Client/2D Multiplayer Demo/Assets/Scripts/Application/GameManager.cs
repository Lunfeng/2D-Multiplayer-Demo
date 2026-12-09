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

        protected override void Init()
        {
            DontDestroyOnLoad(gameObject);
            _session = new ClientSession();
            _battle = new BattleSession(_session);
            _battle.AdmissionReady += EnterBattle;
        }

        internal SettlementData Settlement => _room.CurrentSettlement;
        internal bool RequiresResume => _battle.RequiresResume;
        internal void SetFeedback(string message) => pageManager.SetFeedback(message);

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

        //private void BindBattle(Scene scene)
        //{
        //    var control = FindBattleControl(scene);
        //    if (control == null)
        //    {
        //        BattleLoadFailed($"Scene {scene.path} is missing {nameof(BattleSceneControl)}.");
        //        return;
        //    }

        //    control.BindBattle(_battle, OnLeaveBattleRequested);
        //    pageManager.SetPage(ClientPage.Battle);
        //}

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

        private void BattleLoadFailed(SceneEnum scene)
        {
            _battle.FailAdmission();
            Debug.LogWarning($"Battle sync failed match={_battle.MatchId}");
            SetFeedback("对局同步失败。");
            ReturnToBoot(ClientPage.Room);
        }

        private void ReturnToBoot(ClientPage destination)
        {
            pageManager.SetPage(destination);
            _scenes.LoadScene(SceneEnum.Boot);
        }

        //private void ShowReturnFailure(string error)
        //{
        //    Debug.LogError(error);
        //    SetFeedback("无法返回大厅。");
        //    //FindBattleControl(SceneManager.GetActiveScene())?.SetSyncStatus("无法返回大厅。");
        //}

        //private static BattleSceneControl BattleSceneControl(Scene scene)
        //{
        //    foreach (var root in scene.GetRootGameObjects())
        //    {
        //        var control = root.GetComponentInChildren<BattleSceneControl>();
        //        if (control != null)
        //            return control;
        //    }
        //    return null;
        //}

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

        internal Task CreateRoomAsync()
            => Page == ClientPage.Lobby ? RequestRoomAsync(_session.Create, attach: true) : Task.CompletedTask;

        internal Task JoinRoomAsync(int number)
            => Page == ClientPage.Lobby ? RequestRoomAsync(() => _session.Join(number), attach: true) : Task.CompletedTask;

        internal Task SelectSeatAsync(int seat)
        {
            var room = CurrentRoom;
            return Page == ClientPage.Room && _room.CanSelectSeat(seat, PlayerId)
                ? RequestRoomAsync(() => _session.Seat(room.Id, seat), attach: false)
                : Task.CompletedTask;
        }

        internal Task SetReadyAsync(bool ready)
        {
            var room = CurrentRoom;
            if (Page != ClientPage.Room || room?.Phase != RoomPhase.Waiting || room.Find(PlayerId) == null)
                return Task.CompletedTask;

            return RequestRoomAsync(() => _session.Ready(room.Id, ready), attach: false);
        }

        private Task RequestRoomAsync(Func<Task<Reply<RoomData>>> request, bool attach) => RunAsync(async () =>
        {
            var reply = await request();
            if (reply.Error != GameError.None)
                ShowRoomError(reply.Error);

            if (ApplyRoom(reply.Value, attach && reply.Error == GameError.None) && attach && Page == ClientPage.Lobby)
                pageManager.SetPage(ClientPage.Room);
        });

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

        internal Task ResumeMatchAsync() => RunAsync(async () =>
        {
            if (Page != ClientPage.Room)
                return;

            var error = await _battle.Resume();
            if (error != GameError.None)
                ShowError(error);
        });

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

        private bool ApplyRoom(RoomData snapshot, bool attach)
        {
            bool applied = attach
                ? _room.TryAttach(snapshot, PlayerId)
                : _room.TryUpdate(snapshot, PlayerId);
            if (applied)
                SyncRoom();
            return applied;
        }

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
