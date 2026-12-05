using System;
using System.Collections.Generic;
using Game.Battle.Core;

namespace Game.Client
{
    public enum ConfirmResult { Applied, Duplicate, Gap, WrongMatch, HashMismatch }

    // 分开维护已核验状态和本地预测状态，两条路径都使用共享 BattleSimulation。
    public sealed class BattleFrameRunner
    {
        private readonly BattleConfig _config;
        private readonly byte _seat;
        private readonly List<BattleEvent> _events = new();
        private readonly List<BattleEvent> _futureEvents = new();
        private readonly List<BattleEvent> _scratch = new();
        private readonly Dictionary<int, FrameInput> _local = new();
        private readonly Dictionary<int, ulong> _predictedHashes = new();
        private readonly Dictionary<int, FrameCommands> _predictedCommands = new();
        private readonly Queue<ConfirmedFrame> _confirmed = new();
        private FrameInputs _remote;
        public BattleState Verified { get; private set; }
        public BattleState Predicted { get; private set; }
        public BattleState Previous { get; private set; }
        public IReadOnlyList<BattleEvent> Events => _events;
        public IReadOnlyList<BattleEvent> FutureEvents => _futureEvents;
        public ulong LastCalculatedHash { get; private set; }
        public int Corrections { get; private set; }

        public BattleFrameRunner(BattleConfig config, byte seat)
            => (_config, _seat) = (config, seat);

        public bool Restore(BattleSnapshot snapshot, out SnapshotError error)
        {
            if (!BattleStateCodec.TryRestore(snapshot, _config, out var restored, out error))
                return false;
            if (snapshot.LocalSeat != _seat || (restored.RosterMask & (1 << _seat)) == 0 ||
                (restored.RetiredMask & (1 << _seat)) != 0)
            {
                error = SnapshotError.MalformedPayload;
                return false;
            }
            Verified = restored;
            Previous = restored;
            Predicted = BattleSimulation.Clone(restored);
            _remote = default;
            _predictedHashes.Clear();
            _predictedCommands.Clear();
            _confirmed.Clear();
            _events.Clear();
            _futureEvents.Clear();
            // 快照覆盖已完成帧，保留仍可能在未来帧被服务端采用的本地输入。
            for (int frame = 0; frame <= restored.CompletedFrame; frame++)
                _local.Remove(frame);
            return true;
        }

        public void Record(int frame, FrameInput input) => _local[frame] = input;

        public ConfirmResult Confirm(in ConfirmedFrame frame)
        {
            if (frame.MatchId != Verified.MatchId) return ConfirmResult.WrongMatch;
            int index = frame.Commands.Frame;
            if (index <= Verified.CompletedFrame) return ConfirmResult.Duplicate;
            if (index != Verified.CompletedFrame + 1) return ConfirmResult.Gap;
            // 先在副本上推进并校验哈希，成功再替换核验状态。
            var state = BattleSimulation.Clone(Verified);
            BattleSimulation.Step(state, _config, frame.Commands, _events);
            LastCalculatedHash = BattleStateCodec.ComputeHash(state);
            if (LastCalculatedHash != frame.StateHash)
                return ConfirmResult.HashMismatch;

            if (_predictedHashes.TryGetValue(index, out ulong predicted) && (predicted != frame.StateHash ||
                !_predictedCommands[index].Equals(frame.Commands)))
                Corrections++;
            Previous = Verified;
            Verified = state;
            _remote = frame.Commands.Inputs;
            _predictedHashes.Remove(index);
            _predictedCommands.Remove(index);
            _local.Remove(index);
            _confirmed.Enqueue(frame);
            if (_confirmed.Count > 120)
                _confirmed.Dequeue();
            return ConfirmResult.Applied;
        }

        public void Predict(int target)
        {
            // 每次从最新核验状态重演尚未确认的输入，确认结果有变化时即可重建预测结果。
            Predicted = BattleSimulation.Clone(Verified);
            _futureEvents.Clear();
            _predictedHashes.Clear();
            _predictedCommands.Clear();
            target = Math.Min(target, Verified.CompletedFrame + 30);
            for (int frame = Verified.CompletedFrame + 1; frame <= target && Predicted.Phase != BattlePhase.Finished; frame++)
            {
                var inputs = new FrameInputs(Input(0, frame), Input(1, frame), Input(2, frame),
                    Input(3, frame), Input(4, frame), Input(5, frame));
                var command = new FrameCommands(frame, inputs, 0);
                BattleSimulation.Step(Predicted, _config, command, _scratch);
                _predictedCommands[frame] = command;
                _predictedHashes[frame] = BattleStateCodec.ComputeHash(Predicted);
                foreach (var item in _scratch)
                    if (item.Kind == BattleEventKind.BulletFired && item.Seat == _seat)
                        _futureEvents.Add(item);
            }
        }

        private FrameInput Input(int seat, int frame)
        {
            if (seat == _seat)
                return _local.TryGetValue(frame, out var input) ? input : default;
            // 远端只短暂延用最近确认的移动和瞄准，开火和道具使用等待确认。
            if (frame > Verified.CompletedFrame + 3)
                return default;
            var last = _remote[seat];
            return new FrameInput(last.MoveX, last.MoveY, last.AimX, last.AimY, FireButtons.None, false);
        }
    }
}
