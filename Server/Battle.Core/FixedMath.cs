using System;
using System.Numerics;

namespace Game.Battle.Core
{
    public static class FixedMath
    {
        public const long One = FixVec2.One;

        public static long MulRaw(long leftRaw, long rightRaw)
            => (long)((BigInteger)leftRaw * rightRaw / One);

        public static long DivRaw(long numeratorRaw, long denominatorRaw)
            => (long)((BigInteger)numeratorRaw * One / denominatorRaw);

        public static long SqrtRaw(long nonNegativeRaw)
            => (long)FloorSqrt((BigInteger)nonNegativeRaw * One);

        public static long FromDecimal(decimal value) => checked((long)(value * One));

        public static FixVec2 Normalize(FixVec2 direction)
        {
            var x = new BigInteger(direction.XRaw);
            var y = new BigInteger(direction.YRaw);
            var square = x * x + y * y;
            if (square.IsZero)
                return default;

            return new FixVec2(NormalizeComponent(x, square), NormalizeComponent(y, square));
        }

        internal static BigInteger DistanceSquared(FixVec2 first, FixVec2 second)
        {
            var x = (BigInteger)first.XRaw - second.XRaw;
            var y = (BigInteger)first.YRaw - second.YRaw;
            return x * x + y * y;
        }

        internal static FixVec2 Travel(FixVec2 origin, FixVec2 direction, long distance)
            => new FixVec2(checked(origin.XRaw + MulRaw(direction.XRaw, distance)),
                checked(origin.YRaw + MulRaw(direction.YRaw, distance)));

        internal static BigInteger FloorSqrt(BigInteger value)
        {
            if (value.Sign < 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            if (value <= BigInteger.One)
                return value;

            var bytes = value.ToByteArray();
            var top = bytes[bytes.Length - 1];
            int bitLength = (bytes.Length - 1) * 8;
            while (top != 0)
            {
                bitLength++;
                top >>= 1;
            }

            var estimate = BigInteger.One << ((bitLength + 1) / 2);
            while (true)
            {
                var next = (estimate + value / estimate) >> 1;
                if (next >= estimate)
                    return estimate;
                estimate = next;
            }
        }

        internal static BigInteger CeilingSqrt(BigInteger value)
        {
            var floor = FloorSqrt(value);
            return floor * floor == value ? floor : floor + 1;
        }

        private static long NormalizeComponent(BigInteger component, BigInteger square)
        {
            var scaled = component * One;
            return component.Sign * (long)FloorSqrt(scaled * scaled / square);
        }
    }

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
