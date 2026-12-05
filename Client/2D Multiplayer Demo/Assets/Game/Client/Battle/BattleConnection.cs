using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;
using Game.Battle.Core;
using Game.Network;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Client
{
    // 负责对局进场、确认帧缓冲和快照恢复。Runner 执行模拟，场景视图负责显示。
    public sealed class BattleConnection
    {
        private readonly GameConnection _network;
        private readonly BattleInputSampler _input = new();
        private readonly SortedDictionary<int, ConfirmedFrame> _pending = new();
        private BattleSnapshot _candidate;
        private RoomData _room;
        private long _player;
        private uint _loadToken, _sequence;
        private int _latestFrame, _lastTarget;
        private double _frameAt;
        private bool _manual, _resumeAck, _resync, _firstAfterRestore, _leaving;
        private ulong _resumeRequest, _resyncRequest;
        private int _discardedThrough, _resyncFrom;
        private double _verifiedAt, _retryAt;
        public bool Recovering => _resync;
        public bool ResumePending => _resumeRequest != 0;
        public void BeginLeave(bool leaving)
        {
            _leaving = leaving;
            if (leaving)
                _input.Read(false);
            _view?.SetLeaveEnabled(!leaving);
        }
        private string _sceneKey;
        private BattleSceneView _view;
        private AsyncOperation _loading;
        public BattleFrameRunner Runner { get; private set; }
        public byte Seat { get; private set; }
        public UnityEngine.Events.UnityAction LeaveRequested { get; set; }
        public bool Failed { get; private set; }
        public string SyncFailureMessage { get; private set; }
        public bool Running => _view != null && !_resync;
        public bool Loading => _loading != null;
        public int AppliedSnapshots { get; private set; }
        public int MapLoads { get; private set; }
        public long MatchId => Runner?.Verified.MatchId ?? 0;
        public int BufferedFrames => _pending.Count;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        public double DelayLoadUntil;
        private double _activateAt;
#endif

        public BattleConnection(GameConnection network) => _network = network;

        public void SetRoom(RoomData room, long player, bool manual)
        {
            if (_room != null && (_room.Id != room.Id ||
                (_room.MatchId != 0 && _room.MatchId != room.MatchId)))
                Clear();
            _room = room;
            _player = player;
            _manual = manual;
            Admit();
        }

        public Task<GameError> Resume(ulong request) => Resume(request, _network.Resume);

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
            if (_resumeRequest != active || _network.Generation != generation || _room?.MatchId != match)
                return GameError.ConnectionLost;
            if (reply.Error != GameError.None)
            {
                if (reply.Error != GameError.ConnectionLost && reply.Error != GameError.RoomUnavailable)
                {
                    _resumeRequest = 0;
                    _candidate = null;
                    _pending.Clear();
                }
                return reply.Error;
            }

            if (reply.Value.Match != match || reply.Value.Request != active)
                return GameError.ConnectionLost;
            _resumeAck = true;
            Admit();
            return GameError.None;
        }

        public void OnBattleEvent(ClientNetEvent item)
        {
            if (item.Generation != _network.Generation)
                return;
            if (item.Kind == NetEventKind.Snapshot)
                OnSnapshot((BattleSnapshot)item.Payload);
            else if (item.Kind == NetEventKind.Frame)
                OnFrame((ConfirmedFrame)item.Payload);
        }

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
                    Admit();
                }
                return;
            }
            if (snapshot.Purpose == SnapshotPurpose.Resync)
            {
                // 恢复快照必须覆盖最近确认帧和因缓冲溢出而丢弃的最高帧。
                if (_resync && Runner != null && snapshot.MatchId == MatchId && snapshot.RequestId == _resyncRequest &&
                    snapshot.CompletedFrame >= Math.Max(_discardedThrough, Runner.Verified.CompletedFrame))
                {
                    if (!Runner.Restore(snapshot, out var error))
                    {
                        FailSnapshot(snapshot, error);
                        return;
                    }
                    DropThrough(snapshot.CompletedFrame);
                    AppliedSnapshots++;
                    _resync = false;
                    _resyncRequest = 0;
                    _discardedThrough = 0;
                    _firstAfterRestore = true;
                    _verifiedAt = Time.realtimeSinceStartupAsDouble;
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
                (_room.MatchId != 0 && _room.MatchId != snapshot.MatchId))
                return;
            _candidate = snapshot;
            Admit();
        }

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
                _frameAt = Time.realtimeSinceStartupAsDouble;
            }
        }

        // 开局需要活动房间和匹配的快照。手动重连还需要同一请求的成功回包，两者可先后到达。
        private void Admit()
        {
            if (_candidate == null || _room == null || Runner != null || _room.MatchId != _candidate.MatchId ||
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
                _verifiedAt = _frameAt = Time.realtimeSinceStartupAsDouble;
                _manual = _resumeAck = false;
                _resumeRequest = 0;
                _candidate = null;
                _sceneKey = manifest.SceneKey;
                if (_latestFrame == 0)
                    _frameAt = Time.realtimeSinceStartupAsDouble;
                uint token = ++_loadToken;
                string loadedKey = _sceneKey;
                MapLoads++;
                _loading = SceneManager.LoadSceneAsync(loadedKey, LoadSceneMode.Additive);
                if (_loading == null)
                    throw new InvalidOperationException($"Missing scene {loadedKey}.");
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (DelayLoadUntil > 0)
                {
                    _activateAt = Time.realtimeSinceStartupAsDouble + DelayLoadUntil;
                    DelayLoadUntil = 0;
                    _loading.allowSceneActivation = false;
                }
#endif
                _loading.completed += _ => OnLoaded(loadedKey, token);
                if (_discardedThrough > Runner.Verified.CompletedFrame)
                    BeginResync();
            }
            catch (Exception error)
            {
                Fail($"admission error={error.Message}");
            }
        }

        private void OnLoaded(string key, uint token)
        {
            var scene = SceneManager.GetSceneByName(key);
            // 离房或结算会使加载令牌失效。晚到的完成回调只负责卸载地图。
            if (token != _loadToken)
            {
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
                return;
            }

            _loading = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                _view = root.GetComponentInChildren<BattleSceneView>();
                if (_view != null)
                    break;
            }
            if (_view == null)
            {
                SceneManager.UnloadSceneAsync(scene);
                Fail("Loaded battle scene has no BattleSceneView.");
                return;
            }
            if (LeaveRequested != null)
                _view.BindLeave(LeaveRequested);
            _view.Render(Runner, Seat, Array.Empty<BattleEvent>());
            if (_resync)
                _view.SetSyncStatus("正在同步对局…");
            Debug.Log($"Battle map loaded match={MatchId} seat={Seat} buffered={_pending.Count}");
        }

        public void Tick()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (_loading != null && !_loading.allowSceneActivation && Time.realtimeSinceStartupAsDouble >= _activateAt)
                _loading.allowSceneActivation = true;
#endif
            if (Runner == null || Failed)
                return;
            if (_resync)
            {
                if (Time.realtimeSinceStartupAsDouble >= _retryAt)
                    RequestResync();
                return;
            }
            if (_view == null)
                return;

            var events = new List<BattleEvent>();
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
                    return;
                }
                _verifiedAt = Time.realtimeSinceStartupAsDouble;
                if (_firstAfterRestore)
                    Debug.Log($"Resync confirmed match={MatchId} frame={next} hash={frame.StateHash:x16}");
                _firstAfterRestore = false;
                events.AddRange(Runner.Events);
                if (next == 1 || next == 90 || next % 300 == 0)
                    Debug.Log($"Battle confirmed match={MatchId} seat={Seat} frame={next} hash={frame.StateHash:x16}");
            }

            var state = Runner.Verified;
            if (state.Phase != BattlePhase.Finished && Time.realtimeSinceStartupAsDouble - _verifiedAt >= 1)
            {
                BeginResync();
                return;
            }
            bool enabled = !_leaving && state.Phase == BattlePhase.Playing && state.GetPlayer(Seat).Health != 0;
            _input.Read(enabled);
            double elapsed = Time.realtimeSinceStartupAsDouble - _frameAt;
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
            _view.Render(Runner, Seat, events);
        }

        private void DropThrough(int frame)
        {
            while (_pending.Count != 0 && _pending.Keys.First() <= frame)
                _pending.Remove(_pending.Keys.First());
        }

        private void BeginResync()
        {
            if (_resync || Failed || Runner.Verified.Phase == BattlePhase.Finished)
                return;
            _resync = true;
            _input.Read(false);
            _resyncRequest = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0) | 1;
            _resyncFrom = Runner.Verified.CompletedFrame;
            _view?.SetSyncStatus("正在同步对局…");
            RequestResync();
        }

        private async void RequestResync()
        {
            ulong request = _resyncRequest;
            ulong generation = _network.Generation;
            _retryAt = Time.realtimeSinceStartupAsDouble + 2;
            try { await _network.Resync(MatchId, request, _resyncFrom); }
            catch (Exception error)
            {
                if (_resyncRequest == request && _network.Generation == generation)
                    Debug.LogWarning($"Snapshot request {request}: {error.Message}");
            }
        }

        private void FailSnapshot(BattleSnapshot snapshot, SnapshotError error)
            => Fail($"snapshot match={snapshot.MatchId} frame={snapshot.CompletedFrame} error={error}",
                error == SnapshotError.VersionMismatch ? "对局版本不兼容，请更新客户端。" : null);

        private void Fail(string detail, string message = null)
        {
            Failed = true;
            _resync = false;
            SyncFailureMessage = message ?? "对局同步失败。";
            _input.Read(false);
            _view?.SetSyncStatus(SyncFailureMessage);
            Debug.LogWarning($"Battle sync failed match={MatchId} {detail}");
        }

        public void Clear()
        {
            // 先使已排队的地图完成回调失效。解除激活暂停后，由回调收尾卸载尚未完成的地图。
            _loadToken++;
            if (_loading != null)
                _loading.allowSceneActivation = true;
            if (_view != null && _view.gameObject.scene.isLoaded)
                SceneManager.UnloadSceneAsync(_view.gameObject.scene);
            _view = null;
            _loading = null;
            _room = null;
            _candidate = null;
            _pending.Clear();
            Runner = null;
            _input.Dispose();
            _latestFrame = _lastTarget = 0;
            _sequence = 0;
            _discardedThrough = _resyncFrom = 0;
            AppliedSnapshots = MapLoads = 0;
            _resumeRequest = _resyncRequest = 0;
            _manual = _resumeAck = _resync = _firstAfterRestore = _leaving = false;
            Failed = false;
            SyncFailureMessage = null;
        }
    }
}
