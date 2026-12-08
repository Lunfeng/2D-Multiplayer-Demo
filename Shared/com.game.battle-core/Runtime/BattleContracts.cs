using System;

namespace Game.Battle.Core
{
    public enum BattlePhase : byte { Prepare = 1, Playing = 2, Finished = 3 }
    public enum Team : byte { Upper = 1, Lower = 2 }
    public enum BattleOutcome : byte { Pending = 0, Upper = 1, Lower = 2, Draw = 3 }
    public enum PickupKind : byte { None = 0, Score = 1, Health = 2 }
    public enum SnapshotPurpose : byte { Start = 1, Resume = 2, Resync = 3 }

    [Flags]
    public enum FireButtons : byte { None = 0, Pressed = 1, Held = 2 }

    public readonly struct FixVec2
    {
        public const long One = 1L << 32;
        public readonly long XRaw;
        public readonly long YRaw;
        public FixVec2(long xRaw, long yRaw) => (XRaw, YRaw) = (xRaw, yRaw);
    }

    public readonly struct FrameInput
    {
        public readonly sbyte MoveX, MoveY;
        public readonly short AimX, AimY;
        public readonly FireButtons Fire;
        public readonly bool UsePickupPressed;

        public bool IsValid => MoveX >= -1 && MoveX <= 1 && MoveY >= -1 && MoveY <= 1
            && AimX != short.MinValue && AimY != short.MinValue && (byte)Fire <= 3;

        public FrameInput(sbyte moveX, sbyte moveY, short aimX, short aimY,
            FireButtons fire, bool usePickupPressed)
            => (MoveX, MoveY, AimX, AimY, Fire, UsePickupPressed)
            = (moveX, moveY, aimX, aimY, fire, usePickupPressed);
    }

    public sealed class BattleSnapshot
    {
        public long MatchId { get; }
        public int CompletedFrame { get; }
        public ulong StateHash { get; }
        public SnapshotPurpose Purpose { get; }
        public ulong RequestId { get; }
        public byte LocalSeat { get; }
        public byte[] StateBytes { get; }

        public BattleSnapshot(long matchId, int completedFrame, ulong stateHash,
            SnapshotPurpose purpose, ulong requestId, byte localSeat, byte[] stateBytes)
        {
            MatchId = matchId;
            CompletedFrame = completedFrame;
            StateHash = stateHash;
            Purpose = purpose;
            RequestId = requestId;
            LocalSeat = localSeat;
            StateBytes = stateBytes;
        }
    }
}
