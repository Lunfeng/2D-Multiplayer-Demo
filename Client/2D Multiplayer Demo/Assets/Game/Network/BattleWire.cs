using System;
using Fantasy;
using Game.Battle.Core;

namespace Game.Network
{
    public static class BattleWire
    {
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

        public static BattleFrameInput Pack(in FrameInput input) => new BattleFrameInput
        {
            MoveX = input.MoveX, MoveY = input.MoveY, AimX = input.AimX, AimY = input.AimY,
            Fire = (byte)input.Fire, UsePickupPressed = input.UsePickupPressed
        };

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
