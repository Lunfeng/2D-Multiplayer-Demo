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

        /// <summary>按座位编号读取本帧输入，编号超出 0 至 5 时抛出异常。</summary>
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

        /// <summary>创建没有座位输入的帧指令，适用于超时结算等只推进时序的帧。</summary>
        public FrameCommands(int frame, byte retiredThisFrameMask, BattleFrameTiming timing = BattleFrameTiming.UseFrameLimits)
            : this(frame, retiredThisFrameMask, timing, default, default, default, default, default, default) { }

        /// <summary>按座位 0 至 5 保存本帧输入，同时记录退场掩码和时序指令。</summary>
        public FrameCommands(int frame, byte retiredThisFrameMask, BattleFrameTiming timing,
            FrameInput seat0, FrameInput seat1, FrameInput seat2, FrameInput seat3, FrameInput seat4, FrameInput seat5)
        {
            (Frame, RetiredThisFrameMask, Timing) = (frame, retiredThisFrameMask, timing);
            (_seat0, _seat1, _seat2, _seat3, _seat4, _seat5) = (seat0, seat1, seat2, seat3, seat4, seat5);
        }
    }
}
