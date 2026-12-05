using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using Game.Battle.Core;
using Game.Network;
using UnityEngine;

namespace Game.Client
{
    /// <summary>客户端对局的业务阶段，由 BattleConnection 在主线程转换。</summary>
    public enum BattleClientPhase
    {
        /// <summary>当前连接没有活动对局。</summary>
        Idle,
        /// <summary>等待开局资格，或等待手动重连快照和回包会合。</summary>
        AwaitingAdmission,
        /// <summary>已恢复权威状态，等待地图完成绑定。</summary>
        LoadingMap,
        /// <summary>地图已绑定，可以核验确认帧并按规则提交输入。</summary>
        Running,
        /// <summary>暂停本地输入，等待覆盖缺口的在线恢复快照。</summary>
        Recovering,
        /// <summary>恢复后仍无法核验，等待服务端结算或玩家离开。</summary>
        SyncFailed,
        /// <summary>核验态已结束，等待服务端持久化并下发结算。</summary>
        WaitingForSettlement
    }

    /// <summary>协调当前对局的进场、恢复、退出与结算交接。</summary>
    public sealed class BattleConnection
    {
        private readonly GameConnection _network;
        private readonly BattleSceneLoader _sceneLoader = new();
        private readonly BattleInputSampler _input = new();
        private readonly SortedDictionary<int, ConfirmedFrame> _pending = new();
        private BattleSnapshot _candidate;
        private RoomData _room;
        private long _player;
        private uint _sequence;
        private int _latestFrame, _lastTarget;
        private double _frameAt;
        private bool _manual, _resumeAck, _firstAfterRestore, _leaving, _leaveInFlight;
        private ulong _resumeRequest, _resyncRequest;
        private int _discardedThrough, _resyncFrom;
        private double _verifiedAt, _retryAt, _now;
        /// <summary>当前对局生命周期阶段。</summary>
        public BattleClientPhase Phase { get; private set; }

        public bool Recovering => Phase == BattleClientPhase.Recovering;
        public bool ResumePending => _resumeRequest != 0;
        /// <summary>提交退房时冻结本地行动。收到明确失败才恢复，避免在退房可能已提交后继续发送。</summary>
        public void BeginLeave(bool leaving)
        {
            _leaving = _leaveInFlight = leaving;
            if (leaving)
                _input.Read(false);
            _view?.SetLeaveEnabled(!leaving);
        }
        /// <summary>超时后重新开放退房按钮。Gate 可能已经应用退房，继续冻结输入直到结果确定。</summary>
        public void AllowLeaveRetry()
        {
            _leaveInFlight = false;
            _view?.SetLeaveEnabled(true);
        }

        /// <summary>房主在当前房间收到开局响应后确认的对局 ID。</summary>
        public long ConfirmedStartMatchId { get; private set; }

        /// <summary>把当前房主的有效回包作为进场资格，与匹配的开局快照会合。</summary>
        public void ConfirmStartMatch(long matchId)
        {
            if (_room == null || _manual || Runner != null)
                return;
            ConfirmedStartMatchId = matchId;
            if (_candidate != null && _candidate.MatchId != matchId)
                ForgetBufferedCandidate();
            TryEnterBattle();
        }

        /// <summary>确定开局失败后丢弃快照和随其缓冲的确认帧。</summary>
        public void ForgetStartCandidate()
        {
            if (Runner != null)
                return;
            ConfirmedStartMatchId = 0;
            ForgetBufferedCandidate();
        }

        /// <summary>清除未获得进场资格的快照、确认帧及其时钟基准。</summary>
        private void ForgetBufferedCandidate()
        {
            _candidate = null;
            _pending.Clear();
            _latestFrame = _discardedThrough = 0;
        }

        private BattleSceneView _view;
        public BattleFrameRunner Runner { get; private set; }
        public byte Seat { get; private set; }
        public UnityEngine.Events.UnityAction LeaveRequested { get; set; }
        public bool Failed => Phase == BattleClientPhase.SyncFailed;
        public string SyncFailureMessage { get; private set; }
        public bool Running => _view != null && (Phase == BattleClientPhase.Running || Phase == BattleClientPhase.WaitingForSettlement);
        public bool Loading => _sceneLoader.IsLoading;
        public int AppliedSnapshots { get; private set; }
        public int MapLoads { get; private set; }
        public long MatchId => Runner?.Verified.MatchId ?? 0;
        public int BufferedFrames => _pending.Count;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public double DelayLoadUntil;
#endif

        /// <summary>创建随当前应用会话运行的战斗协调器。</summary>
        public BattleConnection(GameConnection network)
        {
            _network = network;
            _now = Time.realtimeSinceStartupAsDouble;
        }

        /// <summary>更新当前房间与本地成员，房间或旧对局变更时清理原进场上下文。</summary>
        public void SetRoom(RoomData room, long player, bool manual)
        {
            if (_room != null && (_room.Id != room.Id ||
                (_room.MatchId != 0 && _room.MatchId != room.MatchId)))
                Clear();
            if (room.MatchId != 0 && ((_candidate != null && _candidate.MatchId != room.MatchId) ||
                (ConfirmedStartMatchId != 0 && ConfirmedStartMatchId != room.MatchId)))
                ForgetStartCandidate();
            _room = room;
            _player = player;
            _manual = manual;
            if (Runner == null && !Failed)
                Phase = BattleClientPhase.AwaitingAdmission;
            TryEnterBattle();
        }

        /// <summary>请求恢复原对局。原会话、对局 ID 与请求 ID 同时匹配才允许回包与快照会合。</summary>
        public Task<GameError> Resume(ulong request) => Resume(request, _network.Resume);

        /// <summary>请求恢复原对局。原会话、对局 ID 与请求 ID 同时匹配才允许回包与快照会合。</summary>
        public async Task<GameError> Resume(ulong request, Func<long, ulong, Task<Reply<(long Match, ulong Request)>>> send)
        {
            if (_room == null || !_manual || _room.MatchId == 0 || Runner != null)
                return GameError.MatchUnavailable;
            // 重试沿用原请求 ID，使已经收到的快照仍能与成功回包配对。
            if (_resumeRequest == 0)
                _resumeRequest = request;
            ulong active = _resumeRequest;
            long match = _room.MatchId;
            ulong generation = _network.Generation;
            var reply = await send(match, active);
            if (_resumeRequest != active || !_network.IsCurrentSession(generation) || _room?.MatchId != match)
                return GameError.ConnectionLost;
            if (reply.Error != GameError.None)
            {
                if (reply.Error != GameError.ConnectionLost && reply.Error != GameError.RoomUnavailable &&
                    reply.Error != GameError.RequestTimedOut)
                {
                    _resumeRequest = 0;
                    ForgetBufferedCandidate();
                }
                return reply.Error;
            }

            if (reply.Value.Match != match || reply.Value.Request != active)
                return GameError.ConnectionLost;
            _resumeAck = true;
            TryEnterBattle();
            return GameError.None;
        }

        /// <summary>只消费当前连接代数的战斗快照与确认帧。</summary>
        public void OnBattleEvent(ClientNetEvent item)
        {
            if (item.Generation != _network.Generation)
                return;
            if (item.Kind == NetEventKind.Snapshot)
                OnSnapshot((BattleSnapshot)item.Payload);
            else if (item.Kind == NetEventKind.Frame)
                OnFrame((ConfirmedFrame)item.Payload);
        }

        /// <summary>按快照用途分别验证开局、手动重连和在线恢复的授权及覆盖范围。</summary>
        private void OnSnapshot(BattleSnapshot snapshot)
        {
            if (_room == null || Failed || snapshot.MatchId == 0)
                return;
            if (snapshot.Purpose == SnapshotPurpose.Resume)
            {
                if (_manual && Runner == null && _resumeRequest != 0 && snapshot.MatchId == _room.MatchId &&
                    snapshot.RequestId == _resumeRequest && (_candidate == null || snapshot.CompletedFrame >= _candidate.CompletedFrame))
                {
                    _candidate = snapshot;
                    TryEnterBattle();
                }
                return;
            }
            if (snapshot.Purpose == SnapshotPurpose.Resync)
            {
                // 恢复快照必须覆盖最近确认帧和因缓冲溢出而丢弃的最高帧。
                if (Recovering && Runner != null && snapshot.MatchId == MatchId && snapshot.RequestId == _resyncRequest &&
                    snapshot.CompletedFrame >= Math.Max(_discardedThrough, Runner.Verified.CompletedFrame))
                {
                    if (!Runner.Restore(snapshot, out var error))
                    {
                        FailSnapshot(snapshot, error);
                        return;
                    }
                    DropThrough(snapshot.CompletedFrame);
                    AppliedSnapshots++;
                    Phase = _view == null ? BattleClientPhase.LoadingMap : BattleClientPhase.Running;
                    _resyncRequest = 0;
                    _discardedThrough = 0;
                    _firstAfterRestore = true;
                    _verifiedAt = _now;
                    if (_latestFrame <= snapshot.CompletedFrame)
                    {
                        _latestFrame = snapshot.CompletedFrame;
                        _frameAt = _verifiedAt;
                    }

                    Debug.Log($"Resync accepted match={MatchId} seat={Seat} completed={snapshot.CompletedFrame}");
                    _view?.Render(Runner, Seat, Array.Empty<BattleEvent>());
                }
                return;
            }
            if (_room == null || _manual || Runner != null || snapshot.Purpose != SnapshotPurpose.Start ||
                snapshot.CompletedFrame != 0 || snapshot.RequestId != 0 ||
                (_room.MatchId != 0 && _room.MatchId != snapshot.MatchId) ||
                (ConfirmedStartMatchId != 0 && ConfirmedStartMatchId != snapshot.MatchId))
                return;
            if (_candidate != null && _candidate.MatchId != snapshot.MatchId)
                ForgetBufferedCandidate();
            _candidate = snapshot;
            TryEnterBattle();
        }

        /// <summary>缓冲与当前对局匹配的确认帧，溢出时记录恢复快照必须覆盖的最高帧。</summary>
        private void OnFrame(ConfirmedFrame frame)
        {
            long expected = Runner?.Verified.MatchId ?? _candidate?.MatchId ?? _room?.MatchId ?? 0;
            if ((_manual && _resumeRequest == 0) || Failed || expected == 0 || expected != frame.MatchId ||
                frame.Commands.Frame <= (Runner?.Verified.CompletedFrame ?? 0))
                return;
            // 溢出时记录丢弃上限。恢复后从快照的下一帧继续，跳过已经被快照覆盖的缺口。
            if (_pending.Count >= 120 && !_pending.ContainsKey(frame.Commands.Frame))
            {
                _discardedThrough = Math.Max(_discardedThrough, Math.Max(frame.Commands.Frame, _pending.Keys.Last()));
                _pending.Clear();
                if (Runner != null)
                    BeginResync();
                return;
            }
            _pending.TryAdd(frame.Commands.Frame, frame);
            if (frame.Commands.Frame > _latestFrame)
            {
                _latestFrame = frame.Commands.Frame;
                _frameAt = _now;
            }
        }

        /// <summary>匹配进场资格和权威快照后建立一次帧执行器，并请求加载地图。</summary>
        private void TryEnterBattle()
        {
            if (_candidate == null || _room == null || Runner != null ||
                (_room.MatchId != _candidate.MatchId && ConfirmedStartMatchId != _candidate.MatchId) ||
                (_manual && (!_resumeAck || _candidate.Purpose != SnapshotPurpose.Resume)))
                return;
            var member = _room.Find(_player);
            if (member == null || member.Seat != _candidate.LocalSeat)
                return;
            try
            {
                var config = BattleRelease.Load(out var manifest);
                var runner = new BattleFrameRunner(config, _candidate.LocalSeat);
                if (!runner.Restore(_candidate, out var error))
                {
                    FailSnapshot(_candidate, error);
                    return;
                }

                Runner = runner;
                AppliedSnapshots++;
                Seat = _candidate.LocalSeat;
                DropThrough(_candidate.CompletedFrame);
                _latestFrame = Math.Max(_latestFrame, _candidate.CompletedFrame);
                _verifiedAt = _frameAt = _now;
                _manual = _resumeAck = false;
                _resumeRequest = 0;
                _candidate = null;
                Phase = BattleClientPhase.LoadingMap;
                double activateAt = 0;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (DelayLoadUntil > 0)
                {
                    activateAt = _now + DelayLoadUntil;
                    DelayLoadUntil = 0;
                }
#endif
                MapLoads++;
                _sceneLoader.Load(manifest.SceneKey, activateAt, BindLoadedMap, OnMapLoadFailed);
                if (_discardedThrough > Runner.Verified.CompletedFrame)
                    BeginResync();
            }
            catch (Exception error)
            {
                Fail($"admission error={error.Message}");
            }
        }

        /// <summary>地图加载器验证场景归属后交付视图，绑定离场并首绘核验态。</summary>
        private void BindLoadedMap(BattleSceneView view)
        {
            _view = view;
            if (!Recovering)
                Phase = BattleClientPhase.Running;
            _view.BindLeave(RaiseLeaveRequested);
            _view.SetLeaveEnabled(!_leaveInFlight);
            _view.Render(Runner, Seat, Array.Empty<BattleEvent>());
            if (Recovering)
                _view.SetSyncStatus("正在同步对局…");
            Debug.Log($"Battle map loaded match={MatchId} seat={Seat} buffered={_pending.Count}");
        }

        /// <summary>通知当前启用的页面流程提交退出请求。页面退出后已解绑的监听不再接到点击。</summary>
        private void RaiseLeaveRequested() => LeaveRequested?.Invoke();

        /// <summary>当前地图缺失或无法绑定时进入同步失败，保持输入关闭。</summary>
        private void OnMapLoadFailed(string reason) => Fail(reason);

        /// <summary>从 Unity 更新入口采样单调时间，供直接运行流程的调用者使用。</summary>
        public void Tick() => Tick(Time.realtimeSinceStartupAsDouble);

        /// <summary>先推进场景交接，再按当前阶段恢复、核验或采样战斗输入。</summary>
        public void Tick(double now)
        {
            _now = now;
            _sceneLoader.Tick(now);
            if (Runner == null || Failed || Phase == BattleClientPhase.WaitingForSettlement)
                return;
            if (Recovering)
            {
                if (now >= _retryAt)
                    RequestResync();
                return;
            }
            if (_view == null)
                return;

            var events = new List<BattleEvent>();
            if (!VerifyBufferedFrames(events))
                return;
            if (Runner.Verified.Phase != BattlePhase.Finished && now - _verifiedAt >= 1)
            {
                BeginResync();
                return;
            }

            SendInputAndPredict();
            _view.Render(Runner, Seat, events);
            if (Runner.Verified.Phase == BattlePhase.Finished)
            {
                Phase = BattleClientPhase.WaitingForSettlement;
                _input.Read(false);
            }
        }

        /// <summary>按预算核验连续帧。遇到缺口保留后续帧，遇到哈希失配暂停输入并请求恢复。</summary>
        /// <returns>尚可继续预测时返回 true。</returns>
        private bool VerifyBufferedFrames(List<BattleEvent> events)
        {
            for (int budget = 0; budget < 8; budget++)
            {
                // 只核验连续确认帧。先收到的后续帧继续留在缓冲里。
                int next = Runner.Verified.CompletedFrame + 1;
                if (!_pending.Remove(next, out var frame))
                    break;
                if (Runner.Confirm(frame) != ConfirmResult.Applied)
                {
                    var detail = $"hash mismatch frame={next} config={Runner.Verified.Config.SimulationVersion}/{Runner.Verified.Config.MapVersion}/{Runner.Verified.Config.RulesVersion} expected={frame.StateHash:x16} actual={Runner.LastCalculatedHash:x16}";
                    // 恢复后的第一个连续帧再失配就停止同步，避免在同一问题上循环请求快照。
                    if (_firstAfterRestore) Fail(detail);
                    else { Debug.LogWarning(detail); BeginResync(); }
                    return false;
                }
                _verifiedAt = _now;
                if (_firstAfterRestore)
                    Debug.Log($"Resync confirmed match={MatchId} frame={next} hash={frame.StateHash:x16}");
                _firstAfterRestore = false;
                events.AddRange(Runner.Events);
                if (next == 1 || next == 90 || next % 300 == 0)
                    Debug.Log($"Battle confirmed match={MatchId} seat={Seat} frame={next} hash={frame.StateHash:x16}");
            }

            return true;
        }

        /// <summary>只在允许发送时锁存设备输入，网络接手后记录预测输入并消费按下事件。</summary>
        private void SendInputAndPredict()
        {
            var state = Runner.Verified;
            bool enabled = !_leaving && state.Phase == BattlePhase.Playing && state.GetPlayer(Seat).Health != 0;
            _input.Read(enabled);
            double elapsed = _now - _frameAt;
            int estimated = _latestFrame + Mathf.Clamp((int)(elapsed * 30), 0, 8);
            // 目标是估计的服务端帧号再加三帧。网络层接手输入后才记录预测输入并清除按下锁存。
            int target = estimated + 3;
            if (enabled && target > _lastTarget)
            {
                var input = _input.Sample(_view.Camera, Runner.Predicted.GetPlayer(Seat).Position);
                if (_network.SendInput(MatchId, target, ++_sequence, input))
                {
                    Runner.Record(target, input);
                    _lastTarget = target;
                    _input.Clear();
                }
            }
            Runner.Predict(Math.Max(target, state.CompletedFrame));
        }

        /// <summary>删除快照已覆盖的确认帧，恢复从快照后第一帧开始。</summary>
        private void DropThrough(int frame)
        {
            while (_pending.Count != 0 && _pending.Keys.First() <= frame)
                _pending.Remove(_pending.Keys.First());
        }

        /// <summary>暂停输入并创建在线恢复请求。重试须沿用同一请求 ID 和基准帧。</summary>
        private void BeginResync()
        {
            if (Recovering || Failed || Runner == null || Runner.Verified.Phase == BattlePhase.Finished)
                return;
            Phase = BattleClientPhase.Recovering;
            _input.Read(false);
            _resyncRequest = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0) | 1;
            _resyncFrom = Runner.Verified.CompletedFrame;
            _view?.SetSyncStatus("正在同步对局…");
            RequestResync();
        }

        /// <summary>使用原始参数请求在线恢复快照。收到快照后由战斗流程验证并接续确认。</summary>
        private async void RequestResync()
        {
            ulong request = _resyncRequest;
            ulong generation = _network.Generation;
            _retryAt = _now + 2;
            try { await _network.Resync(MatchId, request, _resyncFrom); }
            catch (Exception error)
            {
                if (_resyncRequest == request && _network.Generation == generation)
                    Debug.LogWarning($"Snapshot request {request}: {error.Message}");
            }
        }

        /// <summary>将快照校验失败转换成同步失败，版本冲突向玩家给出专门提示。</summary>
        private void FailSnapshot(BattleSnapshot snapshot, SnapshotError error)
            => Fail($"snapshot match={snapshot.MatchId} frame={snapshot.CompletedFrame} error={error}",
                error == SnapshotError.VersionMismatch ? "对局版本不兼容，请更新客户端。" : null);

        /// <summary>停止同步与设备输入。地图仍在加载时撤销绑定资格。</summary>
        private void Fail(string detail, string message = null)
        {
            Phase = BattleClientPhase.SyncFailed;
            if (_view == null)
                _sceneLoader.Cancel();
            SyncFailureMessage = message ?? "对局同步失败。";
            _input.Read(false);
            _view?.SetSyncStatus(SyncFailureMessage);
            Debug.LogWarning($"Battle sync failed match={MatchId} {detail}");
        }

        /// <summary>结束当前对局。先取消地图绑定，再清理输入、帧、请求和战斗身份。</summary>
        public void Clear()
        {
            // 结算和退房先撤销地图绑定资格。旧 Unity 回调由加载器按 Scene 句柄收尾。
            Phase = BattleClientPhase.Idle;
            _sceneLoader.Cancel();
            _view = null;
            _room = null;
            ConfirmedStartMatchId = 0;
            _candidate = null;
            _pending.Clear();
            Runner = null;
            _input.Dispose();
            _latestFrame = _lastTarget = 0;
            _sequence = 0;
            _discardedThrough = _resyncFrom = 0;
            AppliedSnapshots = MapLoads = 0;
            _resumeRequest = _resyncRequest = 0;
            _manual = _resumeAck = _firstAfterRestore = _leaving = _leaveInFlight = false;
            SyncFailureMessage = null;
        }
    }
}
