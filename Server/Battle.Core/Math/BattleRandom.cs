using System;

namespace Game.Battle.Core
{
    public static class BattleRandom
    {
        /// <summary>推进非零的确定性随机状态，并返回新的状态值。</summary>
        public static uint Next(ref uint state)
        {
            if (state == 0)
                throw new ArgumentOutOfRangeException(nameof(state));
            uint value = state;
            value ^= value << 13;
            value ^= value >> 17;
            value ^= value << 5;
            state = value;
            return value;
        }

        /// <summary>用拒绝采样生成小于指定上界的均匀随机整数，同时更新随机状态。</summary>
        public static uint NextBelow(ref uint state, uint exclusiveUpperBound)
        {
            if (exclusiveUpperBound == 0)
                throw new ArgumentOutOfRangeException(nameof(exclusiveUpperBound));
            ulong limit = ((ulong)uint.MaxValue / exclusiveUpperBound) * exclusiveUpperBound;
            uint value;
            do
            {
                value = Next(ref state) - 1;
            } while (value >= limit);

            return value % exclusiveUpperBound;
        }
    }
}
