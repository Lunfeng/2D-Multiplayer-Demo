using System;
using System.Buffers.Binary;

namespace Game.Battle.Core
{
    internal static class XxHash64
    {
        private const ulong Prime1 = 11400714785074694791UL;
        private const ulong Prime2 = 14029467366897019727UL;
        private const ulong Prime3 = 1609587929392839161UL;
        private const ulong Prime4 = 9650029242287828579UL;
        private const ulong Prime5 = 2870177450012600261UL;

        public static ulong Hash(ReadOnlySpan<byte> data)
        {
            unchecked
            {
                int offset = 0;
                ulong hash = Prime5;
                if (data.Length >= 32)
                {
                    ulong first = Prime1 + Prime2;
                    ulong second = Prime2;
                    ulong third = 0;
                    ulong fourth = 0UL - Prime1;
                    do
                    {
                        first = Round(first, ReadLane(data, offset));
                        second = Round(second, ReadLane(data, offset + 8));
                        third = Round(third, ReadLane(data, offset + 16));
                        fourth = Round(fourth, ReadLane(data, offset + 24));
                        offset += 32;
                    } while (offset <= data.Length - 32);

                    hash = Rotate(first, 1) + Rotate(second, 7) + Rotate(third, 12) + Rotate(fourth, 18);
                    hash = Merge(Merge(Merge(Merge(hash, first), second), third), fourth);
                }

                hash += (ulong)data.Length;
                for (; offset <= data.Length - 8; offset += 8)
                    hash = Rotate(hash ^ Round(0, ReadLane(data, offset)), 27) * Prime1 + Prime4;
                if (offset <= data.Length - 4)
                {
                    hash ^= BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4)) * Prime1;
                    hash = Rotate(hash, 23) * Prime2 + Prime3;
                    offset += 4;
                }
                for (; offset < data.Length; offset++)
                    hash = Rotate(hash ^ (data[offset] * Prime5), 11) * Prime1;

                hash = (hash ^ (hash >> 33)) * Prime2;
                hash = (hash ^ (hash >> 29)) * Prime3;
                return hash ^ (hash >> 32);
            }
        }

        private static ulong ReadLane(ReadOnlySpan<byte> data, int offset)
            => BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(offset, 8));

        private static ulong Round(ulong accumulator, ulong lane)
            => unchecked(Rotate(accumulator + lane * Prime2, 31) * Prime1);

        private static ulong Merge(ulong hash, ulong lane)
            => unchecked((hash ^ Round(0, lane)) * Prime1 + Prime4);

        private static ulong Rotate(ulong value, int bits) => (value << bits) | (value >> (64 - bits));
    }
}
