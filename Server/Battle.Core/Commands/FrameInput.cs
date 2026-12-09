namespace Game.Battle.Core
{
    public readonly struct FrameInput
    {
        public readonly sbyte MoveX, MoveY;
        public readonly short AimX, AimY;
        public readonly FireButtons Fire;
        public readonly bool UsePickupPressed;

        public bool IsValid => MoveX >= -1 && MoveX <= 1 && MoveY >= -1 && MoveY <= 1
            && AimX != short.MinValue && AimY != short.MinValue && (byte)Fire <= 3;

        /// <summary>保存单座位当帧的移动、瞄准、开火和道具按键输入。</summary>
        public FrameInput(sbyte moveX, sbyte moveY, short aimX, short aimY,
            FireButtons fire, bool usePickupPressed)
            => (MoveX, MoveY, AimX, AimY, Fire, UsePickupPressed)
            = (moveX, moveY, aimX, aimY, fire, usePickupPressed);
    }
}
