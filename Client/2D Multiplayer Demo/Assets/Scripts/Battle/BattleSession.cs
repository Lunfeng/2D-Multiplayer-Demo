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
        private readonly ClientSession clientSession;
        private BattleState _candidate;
        private long _roomId, _roomMatch, _resumeMatch;
        private int _localSeat;
        private const double InputInterval = 1.0 / 30;
        private double _nextInputAt;
        private bool _resumeAck, _leaving;
        private double _verifiedAt;
        private bool _mapBound;
        private readonly BattleInputSampler _input = new();
        internal bool InputEnabled { get; private set; }
        //internal bool InputDue { get; private set; }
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
        private long ConfirmedStartMatchId { get; set; }

        internal long SettlementMatchId => CurrentFrame?.MatchId ?? ConfirmedStartMatchId;

        internal void ConfirmStartMatch(long matchId)
        {
            if (_roomId == 0 || RequiresResume || CurrentFrame != null)
                return;

            ConfirmedStartMatchId = matchId;
            if (_candidate?.MatchId != matchId)
                _candidate = null;
            TryEnterBattle();
        }

        internal void ForgetStartCandidate()
        {
            if (CurrentFrame != null)
                return;

            ConfirmedStartMatchId = 0;
            _candidate = null;
        }

        public BattleState CurrentFrame { get; private set; }
        public byte Seat { get; private set; }
        public bool Failed => Phase == BattleClientPhase.SyncFailed;
        internal event Action<BattleState> AdmissionReady;
        internal event Action<BattleState, byte, BattleEvent[]> FrameReady;
        internal event Action SyncStalled;
        internal event Action<bool> LeaveAvailabilityChanged;
        internal event Action MapUnbound;
        public long MatchId => CurrentFrame?.MatchId ?? 0;

        /// <summary>创建随当前应用会话运行的战斗协调器。</summary>
        public BattleSession(ClientSession clientSession)
        {
            this.clientSession = clientSession;
        }

        internal bool SetRoom(long roomId, long matchId, int localSeat)
        {
            bool changed = _roomId != 0 && (_roomId != roomId || (_roomMatch != 0 && _roomMatch != matchId));
            bool leftBattle = changed && CurrentFrame != null;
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
            if (CurrentFrame == null && !Failed)
                Phase = BattleClientPhase.AwaitingAdmission;
            TryEnterBattle();
            return leftBattle;
        }

        /// <summary>请求恢复原对局，成功后与收到的权威帧会合。</summary>
        public async Task<GameError> Resume()
        {
            if (!RequiresResume || CurrentFrame != null)
                return GameError.MatchUnavailable;

            ulong request = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            var reply = await clientSession.Resume(_roomMatch, request == 0 ? 1 : request);
            if (reply.Error == GameError.None)
            {
                _resumeAck = true;
                TryEnterBattle();
            }
            return reply.Error;
        }

        internal void OnFrame(ServerFrameUpdate frame, double now)
        {
            if (_roomId == 0 || Failed || Phase == BattleClientPhase.WaitingForSettlement)
                return;

            if (CurrentFrame != null)
            {
                int previous = CurrentFrame.CompletedFrame;
                if (!CurrentFrame.CanAdvanceTo(frame.State))
                    return;

                CurrentFrame = frame.State;
                _verifiedAt = now;
                if (_mapBound)
                {
                    var events = !Recovering && frame.Frame == previous + 1 ? frame.Events : Array.Empty<BattleEvent>();
                    Phase = BattleClientPhase.Running;
                    FrameReady?.Invoke(CurrentFrame, Seat, events);
                }
                return;
            }

            long expected = _roomMatch != 0 ? _roomMatch : ConfirmedStartMatchId;
            if ((expected == 0 ? frame.Frame != 0 && frame.MatchId != _candidate?.MatchId : expected != frame.MatchId) ||
                (_candidate?.MatchId == frame.MatchId && frame.Frame <= _candidate.CompletedFrame))
                return;

            _candidate = frame.State;
            _verifiedAt = now;
            TryEnterBattle();
        }

        /// <summary>进场资格与有效帧均已到达后，建立执行器并加载一次地图。</summary>
        private void TryEnterBattle()
        {
            if (_candidate == null || _roomId == 0 || CurrentFrame != null || Failed ||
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

            CurrentFrame = _candidate;
            Seat = seat;
            _resumeMatch = 0;
            _resumeAck = false;
            _candidate = null;
            Phase = BattleClientPhase.LoadingMap;
            AdmissionReady?.Invoke(CurrentFrame);
        }

        internal void BindLoadedMap(double now)
        {
            _mapBound = true;
            _verifiedAt = now;
            Phase = BattleClientPhase.Running;
            LeaveAvailabilityChanged?.Invoke(!_leaving);
            FrameReady?.Invoke(CurrentFrame, Seat, Array.Empty<BattleEvent>());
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
            //var input = _input.Sample(CurrentFrame.Players[Seat].Position);
            //if (clientSession.SendInput(MatchId, input))
            //    _input.Clear();

            //InputDue = false;
            //if (!_mapBound || Failed || Phase == BattleClientPhase.WaitingForSettlement)
            //    return;

            //if (CurrentFrame.Phase == BattlePhase.Finished)
            //{
            //    Phase = BattleClientPhase.WaitingForSettlement;
            //    PauseInput();
            //    return;
            //}

            //if (now - _verifiedAt >= 1)
            //{
            //    if (!Recovering)
            //    {
            //        Phase = BattleClientPhase.Recovering;
            //        PauseInput();
            //        SyncStalled?.Invoke();
            //    }
            //    return;
            //}

            //var state = CurrentFrame;
            //InputEnabled = !_leaving && state.Phase == BattlePhase.Playing && serverNow < state.EndAtMs &&
            //    state.Players[Seat].Health != 0 && (state.RetiredMask & (1 << Seat)) == 0;
            //if (!InputEnabled)
            //{
            //    PauseInput();
            //    return;
            //}

            //if (_nextInputAt == 0)
            //    _nextInputAt = now;
            //if (now < _nextInputAt)
            //    return;

            //_nextInputAt += (1 + Math.Floor((now - _nextInputAt) / InputInterval)) * InputInterval;
            //InputDue = true;
            if (!_mapBound || Failed || Phase == BattleClientPhase.WaitingForSettlement)
                return;

            var state = CurrentFrame;
            if (state.Phase == BattlePhase.Finished)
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
            var player = state.Players[Seat];
            if (_leaving || state.Phase != BattlePhase.Playing ||
                serverNow >= state.EndAtMs || player.Health == 0 ||
                (state.RetiredMask & (1 << Seat)) != 0)
            {
                PauseInput();
                return;
            }

            _input.Read(true);

            if (_nextInputAt == 0)
                _nextInputAt = now;
            if (now < _nextInputAt)
                return;

            _nextInputAt += (1 + Math.Floor((now - _nextInputAt) / InputInterval)) * InputInterval;

            if (SceneManager.Instance.CurrentScene == SceneEnum.Battle)
            {
                var input = _input.Sample(player.Position);
                if (clientSession.SendInput(state.MatchId, input))
                    _input.Clear();
            }
            
        }

        //internal bool TrySendInput(in FrameInput input)
        //{
        //    if (!InputDue)
        //        return false;
        //    InputDue = false;
        //    return clientSession.SendInput(MatchId, input);
        //}

        private void PauseInput()
        {
            InputEnabled = false;
            //InputDue = false;
            _input.Read(false);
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
            CurrentFrame = null;
            _nextInputAt = 0;
            _resumeAck = _leaving = false;
        }
        internal void Dispose() => Clear();
    }
    public struct MatchState
    {
        public BattlePhase Phase;
        public long StartAtMs;
        public long EndAtMs;
        public long ServerNowMs;
    }
}
