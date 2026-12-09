using System;
using System.Numerics;

namespace Game.Battle.Core
{
    public readonly struct FixVec2
    {
        public const long One = 1L << 32;
        public readonly long XRaw;
        public readonly long YRaw;
        /// <summary>由原始定点整数构造二维向量。</summary>
        public FixVec2(long xRaw, long yRaw) => (XRaw, YRaw) = (xRaw, yRaw);
    }

    public static class FixedMath
    {
        public const long One = FixVec2.One;

        /// <summary>以定点比例相乘，使用大整数承接中间乘积。</summary>
        public static long MulRaw(long leftRaw, long rightRaw)
            => (long)((BigInteger)leftRaw * rightRaw / One);

        /// <summary>先按定点比例放大分子，再执行整数除法。</summary>
        public static long DivRaw(long numeratorRaw, long denominatorRaw)
            => (long)((BigInteger)numeratorRaw * One / denominatorRaw);

        /// <summary>对非负定点数开平方，结果向下取整到原始定点精度。</summary>
        public static long SqrtRaw(long nonNegativeRaw)
            => (long)FloorSqrt((BigInteger)nonNegativeRaw * One);

        /// <summary>将十进制数转换为定点原始值，超出整数范围时抛出异常。</summary>
        public static long FromDecimal(decimal value) => checked((long)(value * One));

        /// <summary>把非零向量归一化到定点单位长度，零向量返回默认值。</summary>
        public static FixVec2 Normalize(FixVec2 direction)
        {
            var x = new BigInteger(direction.XRaw);
            var y = new BigInteger(direction.YRaw);
            var square = x * x + y * y;
            if (square.IsZero)
                return default;

            return new FixVec2(NormalizeComponent(x, square), NormalizeComponent(y, square));
        }

        /// <summary>返回两点原始坐标差的平方和，供碰撞比较使用。</summary>
        internal static BigInteger DistanceSquared(FixVec2 first, FixVec2 second)
        {
            var x = (BigInteger)first.XRaw - second.XRaw;
            var y = (BigInteger)first.YRaw - second.YRaw;
            return x * x + y * y;
        }

        /// <summary>沿给定方向前进指定定点距离，返回终点坐标。</summary>
        internal static FixVec2 Travel(FixVec2 origin, FixVec2 direction, long distance)
            => new FixVec2(checked(origin.XRaw + MulRaw(direction.XRaw, distance)),
                checked(origin.YRaw + MulRaw(direction.YRaw, distance)));

        /// <summary>通过整数迭代求平方根的下界。</summary>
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

        /// <summary>求大整数平方根的上界，完全平方数保持其精确根。</summary>
        internal static BigInteger CeilingSqrt(BigInteger value)
        {
            var floor = FloorSqrt(value);
            return floor * floor == value ? floor : floor + 1;
        }

        /// <summary>根据整个向量的长度平方归一化单个分量，并保留原符号。</summary>
        private static long NormalizeComponent(BigInteger component, BigInteger square)
        {
            var scaled = component * One;
            return component.Sign * (long)FloorSqrt(scaled * scaled / square);
        }
    }
}
