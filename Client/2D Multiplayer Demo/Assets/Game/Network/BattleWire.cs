using System;
using Fantasy;
using Game.Battle.Core;

namespace Game.Network
{
    public readonly struct BattleFrameUpdate
    {
        public readonly long MatchId;
        public readonly int Frame;
        public readonly ulong StateHash;
        public readonly byte[] StateBytes;
        public readonly BattleEvent[] Events;

        public BattleFrameUpdate(long matchId, int frame, ulong stateHash, byte[] stateBytes, BattleEvent[] events)
            => (MatchId, Frame, StateHash, StateBytes, Events) = (matchId, frame, stateHash, stateBytes, events);
    }

    /// <summary>战斗同步数据与 Fantasy 协议之间的转换入口。</summary>
    public static class BattleWire
    {
        /// <summary>校验协议输入范围并转换成共享模拟输入。</summary>
        public static bool TryInput(BattleFrameInput input, out FrameInput value)
        {
            value = default;
            if (input == null || input.MoveX < -1 || input.MoveX > 1 || input.MoveY < -1 ||
                input.MoveY > 1 || input.AimX < -32767 || input.AimX > 32767 ||
                input.AimY < -32767 || input.AimY > 32767 || input.Fire > 3)
                return false;

            value = new FrameInput((sbyte)input.MoveX, (sbyte)input.MoveY, (short)input.AimX, (short)input.AimY,
                (FireButtons)input.Fire, input.UsePickupPressed);
            return true;
        }

        /// <summary>把共享帧输入转成 KCP 战斗输入字段。</summary>
        public static BattleFrameInput Pack(in FrameInput input) => new BattleFrameInput
        {
            MoveX = input.MoveX, MoveY = input.MoveY, AimX = input.AimX, AimY = input.AimY,
            Fire = (byte)input.Fire, UsePickupPressed = input.UsePickupPressed
        };

        /// <summary>取出权威状态并复制消息池中的事件。</summary>
        public static bool TryFrame(B2C_BattleFrame source, out BattleFrameUpdate frame)
        {
            frame = default;
            if (source.MatchId <= 0 || source.Frame <= 0 || source.StateBytes == null)
                return false;

            var events = source.Events.Count == 0 ? Array.Empty<BattleEvent>() : new BattleEvent[source.Events.Count];
            for (int i = 0; i < events.Length; i++)
            {
                var item = source.Events[i];
                events[i] = new BattleEvent((BattleEventKind)item.Kind, source.Frame, (byte)item.Seat,
                    (byte)item.TargetSeat, item.ObjectId, item.PointId, (PickupKind)item.Pickup, item.Amount,
                    item.Health, (ushort)item.UpperScore, (ushort)item.LowerScore, (BattleOutcome)item.Outcome);
            }
            frame = new BattleFrameUpdate(source.MatchId, source.Frame, source.StateHash, source.StateBytes, events);
            return true;
        }

        /// <summary>复制快照状态字节和路由标识，避免引用待归还的协议对象。</summary>
        public static BattleSnapshot Snapshot(B2C_BattleSnapshot source)
        {
            if (source.MatchId <= 0 || source.LocalSeat >= 6 || source.CompletedFrame < 0 ||
                source.Purpose < 1 || source.Purpose > 3 || source.StateBytes == null)
                return null;
            return new BattleSnapshot(source.MatchId, source.CompletedFrame, source.StateHash,
                (SnapshotPurpose)source.Purpose, source.RequestId, (byte)source.LocalSeat, source.StateBytes);
        }
    }
}
