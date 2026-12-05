using System;
using Fantasy;
using Game.Battle.Core;

namespace Game.Network
{
    /// <summary>战斗共享模拟结构与 Fantasy 协议之间的转换入口。</summary>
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

        /// <summary>复制合法的确认帧及六个座位的输入，格式错误时返回 false。</summary>
        public static bool TryFrame(B2C_BattleFrame source, out ConfirmedFrame frame)
        {
            frame = default;
            if (source.MatchId <= 0 || source.Frame <= 0 || source.RetiredThisFrameMask > 63 ||
                source.Inputs == null || source.Inputs.Count != 6)
                return false;

            Span<FrameInput> inputs = stackalloc FrameInput[6];
            for (int seat = 0; seat < 6; seat++)
                if (!TryInput(source.Inputs[seat], out inputs[seat]))
                    return false;

            frame = new ConfirmedFrame(source.MatchId, new FrameCommands(source.Frame,
                new FrameInputs(inputs[0], inputs[1], inputs[2], inputs[3], inputs[4], inputs[5]),
                (byte)source.RetiredThisFrameMask), source.StateHash);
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
