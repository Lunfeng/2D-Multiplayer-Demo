using System;

namespace Game.Battle.Core
{
    public enum BattleFrameTiming : byte { UseFrameLimits, Continue, StartPlaying, TimeExpired }

    public readonly struct FrameCommands
    {
        public readonly int Frame;
        public readonly byte RetiredThisFrameMask;
        public readonly BattleFrameTiming Timing;

        private readonly FrameInput _seat0, _seat1, _seat2, _seat3, _seat4, _seat5;

        public FrameInput this[int seat] => seat switch
        {
            0 => _seat0,
            1 => _seat1,
            2 => _seat2,
            3 => _seat3,
            4 => _seat4,
            5 => _seat5,
            _ => throw new ArgumentOutOfRangeException(nameof(seat))
        };

        public FrameCommands(int frame, byte retiredThisFrameMask, BattleFrameTiming timing = BattleFrameTiming.UseFrameLimits)
            : this(frame, retiredThisFrameMask, timing, default, default, default, default, default, default) { }

        public FrameCommands(int frame, byte retiredThisFrameMask, BattleFrameTiming timing,
            FrameInput seat0, FrameInput seat1, FrameInput seat2, FrameInput seat3, FrameInput seat4, FrameInput seat5)
        {
            (Frame, RetiredThisFrameMask, Timing) = (frame, retiredThisFrameMask, timing);
            (_seat0, _seat1, _seat2, _seat3, _seat4, _seat5) = (seat0, seat1, seat2, seat3, seat4, seat5);
        }
    }
}
