using System;
using System.Collections.Generic;
using Game.Battle.Core;

namespace Game.Client
{
    /// <summary>核验服务端确认帧的结果，协调器按结果决定继续核验或恢复。</summary>
    public enum ConfirmResult { Applied, Duplicate, Gap, WrongMatch, HashMismatch }

    /// <summary>HUD 的只读核验态投影，由帧执行器在绘制前生成。</summary>
    public readonly struct BattleHudState
    {
        /// <summary>对局阶段由共享模拟确认。</summary>
        public readonly BattlePhase Phase;
        /// <summary>已核验的当前帧、阶段剩余帧和距离复活的帧数。</summary>
        public readonly int Frame, RemainingFrames, RespawnFrames;
        /// <summary>上队积分、下队积分和本地生命。</summary>
        public readonly int UpperScore, LowerScore, Health, MaxHealth;
        /// <summary>本地持有的权威道具。</summary>
        public readonly PickupKind HeldPickup;

        /// <summary>从核验状态生成 HUD，预测状态的临时变化不应影响界面上的权威数值。</summary>
        internal BattleHudState(BattleState verified, byte seat, int maxHealth)
        {
            var player = verified.GetPlayer(seat);
            Phase = verified.Phase;
            Frame = verified.CompletedFrame;
            RemainingFrames = (Phase == BattlePhase.Prepare ? verified.LastPrepareFrame : verified.LastBattleFrame) - Frame;
            RespawnFrames = player.RespawnFrame > 0 ? player.RespawnFrame - Frame : 0;
            UpperScore = verified.UpperScore;
            LowerScore = verified.LowerScore;
            Health = player.Health;
            MaxHealth = maxHealth;
            HeldPickup = player.HeldPickup;
        }
    }

    /// <summary>使用共享模拟分别推进核验态和预测态。</summary>
    public sealed class BattleFrameRunner
    {
        private readonly BattleConfig _config;
        private readonly byte _seat;
        private readonly List<BattleEvent> _events = new();
        private readonly List<BattleEvent> _futureEvents = new();
        private readonly List<BulletState> _futureBullets = new();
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
        internal IReadOnlyList<BulletState> FutureBullets => _futureBullets;
        internal BattleRules Rules => _config.Rules;
        public ulong LastCalculatedHash { get; private set; }
        public int Corrections { get; private set; }

        /// <summary>读取最新的比分、生命和道具槽，供 HUD 绘制。</summary>
        public BattleHudState GetHudState() => new BattleHudState(Verified, _seat, _config.Rules.MaxHealth);

        /// <summary>从已校验配置和本地座位创建本局帧执行器。</summary>
        public BattleFrameRunner(BattleConfig config, byte seat)
            => (_config, _seat) = (config, seat);

        /// <summary>校验并应用与本地座位匹配的快照，成功后清理已被它覆盖的输入和预测数据。</summary>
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
            _futureBullets.Clear();
            // 快照覆盖已完成帧，保留仍可能在未来帧被服务端采用的本地输入。
            for (int frame = 0; frame <= restored.CompletedFrame; frame++)
                _local.Remove(frame);
            return true;
        }

        /// <summary>记录网络层已接手的本地输入，供后续预测重演。</summary>
        public void Record(int frame, FrameInput input) => _local[frame] = input;

        /// <summary>只推进本局下一连续帧，哈希通过后才提交核验态和预测纠正计数。</summary>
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

        /// <summary>从当前核验态重算至目标帧，最多向前预测三十帧。</summary>
        public void Predict(int target)
        {
            // 每次从最新核验状态重演尚未确认的输入，确认结果有变化时即可重建预测结果。
            Predicted = BattleSimulation.Clone(Verified);
            _futureEvents.Clear();
            _futureBullets.Clear();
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
                {
                    if (item.Kind == BattleEventKind.BulletFired && item.Seat == _seat)
                    {
                        _futureEvents.Add(item);
                        // 飞行阶段可能在发射帧就移除弹体。角色的脚底位置和朝向仍是开火时的值。
                        var shooter = Predicted.GetPlayer(_seat);
                        _futureBullets.Add(new BulletState
                        {
                            Id = item.ObjectId, ShooterSeat = _seat, SpawnFrame = item.Frame,
                            Origin = shooter.Position, Position = shooter.Position, Direction = shooter.Facing
                        });
                    }
                }
            }
        }

        /// <summary>本座取已发送输入，远端只短期外推上一条已确认的移动和瞄准。</summary>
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
