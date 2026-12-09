using Game.Client;
using System;

namespace Game.Network
{
    [Flags]
    public enum FireButtons : byte { None = 0, Pressed = 1, Held = 2 }

    public readonly struct FrameInput
    {
        public readonly sbyte MoveX, MoveY;
        public readonly short AimX, AimY;
        public readonly FireButtons Fire;
        public readonly bool UsePickupPressed;

        public bool IsValid => MoveX >= -1 && MoveX <= 1 && MoveY >= -1 && MoveY <= 1
            && AimX != short.MinValue && AimY != short.MinValue && (byte)Fire <= 3;

        /// <summary>构造本地帧输入，包含移动、瞄准、开火和道具操作。</summary>
        public FrameInput(sbyte moveX, sbyte moveY, short aimX, short aimY,
            FireButtons fire, bool usePickupPressed)
            => (MoveX, MoveY, AimX, AimY, Fire, UsePickupPressed)
            = (moveX, moveY, aimX, aimY, fire, usePickupPressed);
    }

    public readonly struct ServerFrameUpdate
    {
        public BattleState State { get; }
        public BattleEvent[] Events { get; }
        public long MatchId => State.MatchId;
        public int Frame => State.CompletedFrame;

        /// <summary>将权威快照与该帧的表现事件打包为一次服务器更新。</summary>
        public ServerFrameUpdate(BattleState state, BattleEvent[] events)
        {
            State = state;
            Events = events;
        }
    }
}
