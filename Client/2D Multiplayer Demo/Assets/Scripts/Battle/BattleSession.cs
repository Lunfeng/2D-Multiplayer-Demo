using System;
using System.Threading.Tasks;
using Game.Network;

namespace Game.Client
{
    /// <summary>客户端对局的业务阶段，由 BattleSession 在主线程转换。</summary>
    public enum BattleClientPhase
    {
        /// <summary>当前连接没有活动对局。</summary>
        Idle,
        /// <summary>等待进场资格和有效帧。</summary>
        AwaitingAdmission,
        /// <summary>已恢复权威状态，等待地图完成绑定。</summary>
        LoadingMap,
        /// <summary>地图已绑定，可以核验确认帧并按规则提交输入。</summary>
        Running,
        /// <summary>暂时收不到有效帧，暂停本地输入并继续接收广播。</summary>
        Recovering,
        /// <summary>进场或地图绑定失败。</summary>
        SyncFailed,
        /// <summary>核验态已结束，等待服务端持久化并下发结算。</summary>
        WaitingForSettlement
    }

    /// <summary>协调当前对局的进场、恢复、退出与结算交接。</summary>
    public sealed class BattleSession
    {
        private readonly GameConnection _network;
        private BattleSyncState _candidate;
        private long _roomId, _roomMatch, _resumeMatch;
        private int _localSeat;
        private const double InputInterval = 1.0 / 30;
        private double _nextInputAt;
        private bool _resumeAck, _leaving;
        private ulong _resumeRequest;
        private double _verifiedAt;
        private bool _mapBound;
        internal bool InputEnabled { get; private set; }
        internal bool InputDue { get; private set; }
        /// <summary>当前对局生命周期阶段。</summary>
        public BattleClientPhase Phase { get; private set; }

        public bool RequiresResume => _resumeMatch != 0 && _resumeMatch == _roomMatch;
        internal void RequireResume(long matchId) => _resumeMatch = matchId;

        public bool Recovering => Phase == BattleClientPhase.Recovering;
        /// <summary>提交退房时冻结本地行动。收到明确失败才恢复，避免在退房可能已提交后继续发送。</summary>
        public void BeginLeave(bool leaving)
        {
            _leaving = leaving;
            if (leaving)
                PauseInput();
            LeaveAvailabilityChanged?.Invoke(!leaving);
        }
        /// <summary>房主在当前房间收到开局响应后确认的对局 ID。</summary>
        public long ConfirmedStartMatchId { get; private set; }

        /// <summary>把当前房主的有效回包作为进场资格，与匹配的开局帧会合。</summary>
        public void ConfirmStartMatch(long matchId)
        {
            if (_roomId == 0 || RequiresResume || Runner != null)
                return;
            ConfirmedStartMatchId = matchId;
            if (_candidate != null && _candidate.MatchId != matchId)
                _candidate = null;
            TryEnterBattle();
        }

        /// <summary>确定开局失败后丢弃尚未用于进场的帧。</summary>
        public void ForgetStartCandidate()
        {
            if (Runner != null)
                return;
            ConfirmedStartMatchId = 0;
            _candidate = null;
        }

        public BattleState Runner { get; private set; }
        public byte Seat { get; private set; }
        public bool Failed => Phase == BattleClientPhase.SyncFailed;
        internal event Action<BattleSyncState> AdmissionReady;
        internal event Action<BattleSyncState, byte, BattleEvent[]> FrameReady;
        internal event Action SyncStalled;
        internal event Action<bool> LeaveAvailabilityChanged;
        internal event Action MapUnbound;
        public long MatchId => Runner?.Verified.MatchId ?? 0;

        /// <summary>创建随当前应用会话运行的战斗协调器。</summary>
        public BattleSession(GameConnection network)
        {
            _network = network;
        }

        /// <summary>更新当前房间与本地成员，房间或旧对局变更时清理原进场上下文。</summary>
        public bool SetRoom(long roomId, long matchId, int localSeat)
        {
            bool changed = _roomId != 0 && (_roomId != roomId || (_roomMatch != 0 && _roomMatch != matchId));
            bool leftBattle = changed && Runner != null;
            if (changed)
                Clear();
            if (matchId != 0 && ((_candidate != null && _candidate.MatchId != matchId) ||
                (ConfirmedStartMatchId != 0 && ConfirmedStartMatchId != matchId)))
                ForgetStartCandidate();

            _roomId = roomId;
            _roomMatch = matchId;
            _localSeat = localSeat;
            if (matchId == 0)
                _resumeMatch = 0;
            if (Runner == null && !Failed)
                Phase = BattleClientPhase.AwaitingAdmission;
            TryEnterBattle();
            return leftBattle;
        }

        /// <summary>请求恢复原对局。核对当前会话、对局 ID 和请求 ID 后才确认进场资格。</summary>
        public Task<GameError> Resume(ulong request) => Resume(request, _network.Api.Resume);

        /// <summary>请求恢复原对局。核对当前会话、对局 ID 和请求 ID 后才确认进场资格。</summary>
        public async Task<GameError> Resume(ulong request, Func<long, ulong, Task<Reply<(long Match, ulong Request)>>> send)
        {
            if (_roomId == 0 || !RequiresResume || _roomMatch == 0 || Runner != null)
                return GameError.MatchUnavailable;
            // 重试沿用原请求 ID，让迟到的回包继续匹配当前恢复请求。
            if (_resumeRequest == 0)
                _resumeRequest = request;
            ulong active = _resumeRequest;
            long match = _roomMatch;
            ulong generation = _network.Generation;
            var reply = await send(match, active);
            if (_resumeRequest != active || !_network.IsCurrentSession(generation) || _roomMatch != match)
                return GameError.ConnectionLost;
            if (reply.Error != GameError.None)
            {
                if (reply.Error != GameError.ConnectionLost && reply.Error != GameError.RoomUnavailable &&
                    reply.Error != GameError.RequestTimedOut)
                {
                    _resumeRequest = 0;
                    _resumeAck = false;
                    _candidate = null;
                }
                return reply.Error;
            }

            if (reply.Value.Match != match || reply.Value.Request != active)
                return GameError.ConnectionLost;
            _resumeAck = true;
            TryEnterBattle();
            return GameError.None;
        }

        /// <summary>只消费当前连接代数的权威帧。</summary>
        public void OnBattleEvent(ClientNetEvent item, double now)
        {
            if (item.Generation == _network.Generation && item.Kind == NetEventKind.Frame)
                OnFrame((BattleFrameUpdate)item.Payload, now);
        }

        private void OnFrame(BattleFrameUpdate frame, double now)
        {
            if (_roomId == 0 || Failed || Phase == BattleClientPhase.WaitingForSettlement)
                return;

            if (Runner != null)
            {
                int previous = Runner.Verified.CompletedFrame;
                if (!Runner.Apply(frame))
                    return;

                _verifiedAt = now;
                if (_mapBound)
                {
                    var events = !Recovering && frame.Frame == previous + 1 ? frame.Events : Array.Empty<BattleEvent>();
                    Phase = BattleClientPhase.Running;
                    FrameReady?.Invoke(Runner.Verified, Seat, events);
                }
                return;
            }

            long expected = _roomMatch != 0 ? _roomMatch : ConfirmedStartMatchId;
            if ((RequiresResume && _resumeRequest == 0) ||
                (expected == 0 ? frame.Frame != 0 && frame.MatchId != _candidate?.MatchId : expected != frame.MatchId) ||
                (_candidate?.MatchId == frame.MatchId && frame.Frame <= _candidate.CompletedFrame))
                return;

            _candidate = frame.State;
            _verifiedAt = now;
            TryEnterBattle();
        }

        /// <summary>进场资格与有效帧均已到达后，建立执行器并加载一次地图。</summary>
        private void TryEnterBattle()
        {
            if (_candidate == null || _roomId == 0 || Runner != null || Failed ||
                (_roomMatch != _candidate.MatchId && ConfirmedStartMatchId != _candidate.MatchId) ||
                (RequiresResume && !_resumeAck))
                return;

            if (_localSeat is < 0 or >= 6)
                return;
            byte seat = (byte)_localSeat;
            int seatMask = 1 << seat;
            if ((_candidate.RosterMask & seatMask) == 0 || (_candidate.RetiredMask & seatMask) != 0)
            {
                _candidate = null;
                return;
            }

            Runner = new BattleState(_candidate);
            Seat = seat;
            _resumeMatch = 0;
            _resumeAck = false;
            _resumeRequest = 0;
            _candidate = null;
            Phase = BattleClientPhase.LoadingMap;
            AdmissionReady?.Invoke(Runner.Verified);
        }

        internal void BindLoadedMap(double now)
        {
            _mapBound = true;
            _verifiedAt = now;
            Phase = BattleClientPhase.Running;
            LeaveAvailabilityChanged?.Invoke(!_leaving);
            FrameReady?.Invoke(Runner.Verified, Seat, Array.Empty<BattleEvent>());
        }

        internal void UnbindLoadedMap()
        {
            if (!_mapBound)
                return;

            _mapBound = false;
            PauseInput();
            MapUnbound?.Invoke();
        }

        /// <summary>根据权威状态和同步时间更新本帧输入许可，维持原有发送节奏。</summary>
        public void Tick(double now, long serverNow)
        {
            InputDue = false;
            if (!_mapBound || Failed || Phase == BattleClientPhase.WaitingForSettlement)
                return;

            if (Runner.Verified.Phase == BattlePhase.Finished)
            {
                Phase = BattleClientPhase.WaitingForSettlement;
                PauseInput();
                return;
            }

            if (now - _verifiedAt >= 1)
            {
                if (!Recovering)
                {
                    Phase = BattleClientPhase.Recovering;
                    PauseInput();
                    SyncStalled?.Invoke();
                }
                return;
            }

            var state = Runner.Verified;
            InputEnabled = !_leaving && state.Phase == BattlePhase.Playing && serverNow < state.EndAtMs &&
                state.Players[Seat].Health != 0 && (state.RetiredMask & (1 << Seat)) == 0;
            if (!InputEnabled)
            {
                PauseInput();
                return;
            }

            if (_nextInputAt == 0)
                _nextInputAt = now;
            if (now < _nextInputAt)
                return;

            _nextInputAt += (1 + Math.Floor((now - _nextInputAt) / InputInterval)) * InputInterval;
            InputDue = true;
        }

        internal bool TrySendInput(in FrameInput input)
        {
            if (!InputDue)
                return false;
            InputDue = false;
            return _network.Api.SendInput(MatchId, input);
        }

        private void PauseInput()
        {
            InputEnabled = false;
            InputDue = false;
            _nextInputAt = 0;
        }

        internal void FailAdmission()
        {
            Phase = BattleClientPhase.SyncFailed;
            PauseInput();
        }

        /// <summary>结束当前对局。先取消地图绑定，再清理输入、帧、请求和战斗身份。</summary>
        public void Clear()
        {
            // 结算和退房先撤销地图绑定资格。旧 Unity 回调由加载器按 Scene 句柄收尾。
            Phase = BattleClientPhase.Idle;
            UnbindLoadedMap();
            _roomId = _roomMatch = _resumeMatch = 0;
            ConfirmedStartMatchId = 0;
            _candidate = null;
            Runner = null;
            _nextInputAt = 0;
            _resumeRequest = 0;
            _resumeAck = _leaving = false;
        }
        internal void Dispose() => Clear();
    }
}
