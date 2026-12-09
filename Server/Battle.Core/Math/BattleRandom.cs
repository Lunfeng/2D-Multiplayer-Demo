using System;

namespace Game.Battle.Core
{
    public static class BattleRandom
    {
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
