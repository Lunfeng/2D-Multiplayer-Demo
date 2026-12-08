using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;

namespace Game.Battle.Core
{
    public readonly struct PickupPoint
    {
        public readonly uint Id;
        public readonly FixVec2 Position;

        public PickupPoint(uint id, FixVec2 position) => (Id, Position) = (id, position);
    }

    public sealed class BattleConfig
    {
        public BattleConfigKey Key { get; }
        public FixVec2 BoundsMin { get; }
        public FixVec2 BoundsMax { get; }
        public IReadOnlyList<FixVec2> SpawnBySeat { get; }
        public IReadOnlyList<PickupPoint> PickupPoints { get; }
        public BattleRules Rules { get; }

        internal BattleConfig(BattleConfigKey key, FixVec2 min, FixVec2 max,
            FixVec2[] spawns, PickupPoint[] points, BattleRules rules)
        {
            Key = key;
            BoundsMin = min;
            BoundsMax = max;
            SpawnBySeat = Array.AsReadOnly(spawns);
            PickupPoints = Array.AsReadOnly(points);
            Rules = rules;
        }

        internal bool Contains(FixVec2 position) => position.XRaw >= BoundsMin.XRaw &&
            position.YRaw >= BoundsMin.YRaw && position.XRaw <= BoundsMax.XRaw && position.YRaw <= BoundsMax.YRaw;

        internal bool TryGetPoint(uint id, out PickupPoint point)
        {
            int left = 0;
            int right = PickupPoints.Count - 1;
            while (left <= right)
            {
                int middle = left + (right - left) / 2;
                point = PickupPoints[middle];
                if (point.Id == id)
                    return true;
                if (point.Id < id)
                    left = middle + 1;
                else
                    right = middle - 1;
            }

            point = default;
            return false;
        }
    }

    public sealed class BattleRules
    {
        public readonly int TickRate, PrepareFrames, BattleFrames, FireCooldownFrames, RespawnDelayFrames,
            FirstPickupFrame, PickupIntervalFrames, MaxHealth, AttackDamage, InitialScore, MaxScore,
            HitScoreLoss, LethalScoreLoss, ScorePickupAmount, HealthPickupAmount;
        public readonly long MoveSpeedRaw, BulletSpeedRaw, BulletRangeRaw, FootRadiusRaw,
            BulletRadiusRaw, PickupRadiusRaw;
        public readonly FixVec2 UpperFacing, LowerFacing;

        internal BattleRules(int[] timingAndStats, long[] motion, FixVec2 upperFacing, FixVec2 lowerFacing)
        {
            (TickRate, PrepareFrames, BattleFrames, FireCooldownFrames, RespawnDelayFrames, FirstPickupFrame,
                PickupIntervalFrames) = (timingAndStats[0], timingAndStats[1], timingAndStats[2], timingAndStats[3],
                timingAndStats[4], timingAndStats[5], timingAndStats[6]);
            (MaxHealth, AttackDamage, InitialScore, MaxScore, HitScoreLoss, LethalScoreLoss, ScorePickupAmount,
                HealthPickupAmount) = (timingAndStats[7], timingAndStats[8], timingAndStats[9], timingAndStats[10],
                timingAndStats[11], timingAndStats[12], timingAndStats[13], timingAndStats[14]);
            (MoveSpeedRaw, BulletSpeedRaw, BulletRangeRaw, FootRadiusRaw, BulletRadiusRaw, PickupRadiusRaw) =
                (motion[0], motion[1], motion[2], motion[3], motion[4], motion[5]);
            (UpperFacing, LowerFacing) = (upperFacing, lowerFacing);
        }

        internal FixVec2 Facing(Team team) => team == Team.Upper ? UpperFacing : LowerFacing;

        internal long DistanceAfter(int frames)
            => (long)BigInteger.Min(BulletRangeRaw, (BigInteger)BulletSpeedRaw * frames / TickRate);

        internal int FlightFrames
            => (int)(((BigInteger)BulletRangeRaw * TickRate + BulletSpeedRaw - 1) / BulletSpeedRaw);

        internal static bool IsDirection(FixVec2 vector)
        {
            var square = FixedMath.DistanceSquared(vector, default);
            var one = new BigInteger(FixedMath.One);
            return square <= one * one && square >= (one - 2) * (one - 2);
        }
    }

    public enum ConfigError { None, VersionMismatch, DigestMismatch, MalformedPayload }

    public readonly struct BattleConfigDigests
    {
        private readonly byte[] _map, _rules;

        public BattleConfigDigests(ReadOnlySpan<byte> map, ReadOnlySpan<byte> rules)
        {
            if (map.Length != 32 || rules.Length != 32)
                throw new ArgumentException("Both SHA-256 digests must contain 32 bytes.");
            _map = map.ToArray();
            _rules = rules.ToArray();
        }

        internal bool Matches(byte[] map, byte[] rules) => map.AsSpan().SequenceEqual(_map) &&
            rules.AsSpan().SequenceEqual(_rules);
    }

    public static class BattleConfigCodec
    {
        public const uint SimulationVersion = 1;
        private const uint MapMagic = 0x50414d42;
        private const uint RulesMagic = 0x4c555242;
        private const ushort FormatVersion = 1;
        private static readonly int[] TimingV1 = { 30, 90, 9000, 30, 300, 240, 150 };
        private static readonly int[] StatsV1 = { 10, 1, 300, 300, 1, 20, 10, 3 };

        public static byte[] Sha256(byte[] bytes)
        {
            using var sha256 = SHA256.Create();
            return sha256.ComputeHash(bytes);
        }

        public static bool TryLoad(in BattleConfigKey key, ReadOnlySpan<byte> mapBytes, ReadOnlySpan<byte> rulesBytes,
            in BattleConfigDigests expected, out BattleConfig config, out ConfigError error)
        {
            config = null;
            if (key.SimulationVersion != SimulationVersion || key.MapId == 0 ||
                key.MapVersion == 0 || key.RulesVersion == 0)
            {
                error = ConfigError.VersionMismatch;
                return false;
            }

            byte[] mapData = mapBytes.ToArray();
            byte[] rulesData = rulesBytes.ToArray();
            if (!expected.Matches(Sha256(mapData), Sha256(rulesData)))
            {
                error = ConfigError.DigestMismatch;
                return false;
            }

            error = ConfigError.MalformedPayload;
            if (mapData.Length < 146 || rulesData.Length != 102 + 48)
                return false;

            using var map = new BinaryReader(new MemoryStream(mapData));
            using var rules = new BinaryReader(new MemoryStream(rulesData));
            if (map.ReadUInt32() != MapMagic || rules.ReadUInt32() != RulesMagic)
                return false;
            if (map.ReadUInt16() != FormatVersion || rules.ReadUInt16() != FormatVersion ||
                map.ReadUInt32() != key.MapId || map.ReadUInt32() != key.MapVersion ||
                rules.ReadUInt32() != key.RulesVersion)
            {
                error = ConfigError.VersionMismatch;
                return false;
            }

            var lower = ReadVector(map);
            var upper = ReadVector(map);
            var spawns = new FixVec2[6];
            for (int seat = 0; seat < spawns.Length; seat++)
                spawns[seat] = ReadVector(map);

            uint pointCount = map.ReadUInt32();
            if (pointCount == 0 || (mapData.Length - map.BaseStream.Position) != pointCount * 20L)
                return false;
            var points = new PickupPoint[(int)pointCount];
            for (int index = 0; index < points.Length; index++)
            {
                uint id = map.ReadUInt32();
                if (id == 0 || (index != 0 && id <= points[index - 1].Id))
                    return false;
                points[index] = new PickupPoint(id, ReadVector(map));
            }

            var integers = new int[TimingV1.Length + StatsV1.Length];
            for (int index = 0; index < integers.Length; index++)
            {
                uint value = rules.ReadUInt32();
                if (value == 0 || value > ushort.MaxValue ||
                    (index < TimingV1.Length && value != TimingV1[index]))
                    return false;
                integers[index] = (int)value;
            }

            var motion = new long[6];
            for (int index = 0; index < motion.Length; index++)
            {
                motion[index] = rules.ReadInt64();
                if (motion[index] <= 0)
                    return false;
            }

            var ruleSet = new BattleRules(integers, motion, ReadVector(rules), ReadVector(rules));
            var candidate = new BattleConfig(key, lower, upper, spawns, points, ruleSet);
            if (!IsValid(candidate))
                return false;
            config = candidate;
            error = ConfigError.None;
            return true;
        }

        private static bool IsValid(BattleConfig config)
        {
            var min = config.BoundsMin;
            var max = config.BoundsMax;
            var rules = config.Rules;
            if (min.XRaw >= max.XRaw || min.YRaw >= max.YRaw ||
                !config.SpawnBySeat.All(config.Contains) || !config.PickupPoints.All(point => config.Contains(point.Position)) ||
                rules.InitialScore > rules.MaxScore || !BattleRules.IsDirection(rules.UpperFacing) ||
                !BattleRules.IsDirection(rules.LowerFacing))
                return false;

            var travel = Math.Max(rules.MoveSpeedRaw / rules.TickRate, rules.BulletRangeRaw);
            return (BigInteger)min.XRaw - travel >= long.MinValue && (BigInteger)min.YRaw - travel >= long.MinValue
                && (BigInteger)max.XRaw + travel <= long.MaxValue && (BigInteger)max.YRaw + travel <= long.MaxValue
                && (BigInteger)rules.FootRadiusRaw + rules.BulletRadiusRaw <= long.MaxValue
                && (BigInteger)rules.BulletRangeRaw * rules.TickRate <= (BigInteger)rules.BulletSpeedRaw * int.MaxValue;
        }

        public static byte[] EncodeMap(BattleConfigKey key, FixVec2 min, FixVec2 max,
            IReadOnlyList<FixVec2> spawns, IEnumerable<PickupPoint> pickupPoints)
        {
            if (spawns.Count != 6)
                throw new ArgumentException("Exactly six spawn points are required.", nameof(spawns));
            var points = pickupPoints.OrderBy(point => point.Id).ToArray();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(MapMagic);
            writer.Write(FormatVersion);
            writer.Write(key.MapId);
            writer.Write(key.MapVersion);
            WriteVector(writer, min);
            WriteVector(writer, max);
            foreach (var spawn in spawns)
                WriteVector(writer, spawn);
            writer.Write((uint)points.Length);
            foreach (var point in points)
            {
                writer.Write(point.Id);
                WriteVector(writer, point.Position);
            }

            return stream.ToArray();
        }

        public static byte[] EncodeRules(uint version, decimal moveSpeed, decimal bulletSpeed, decimal bulletRange,
            decimal footRadius, decimal bulletRadius, decimal pickupRadius)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(RulesMagic);
            writer.Write(FormatVersion);
            writer.Write(version);
            foreach (int value in TimingV1)
                writer.Write((uint)value);
            foreach (int value in StatsV1)
                writer.Write((uint)value);
            foreach (decimal value in new[] { moveSpeed, bulletSpeed, bulletRange, footRadius, bulletRadius, pickupRadius })
                writer.Write(FixedMath.FromDecimal(value));
            WriteVector(writer, new FixVec2(0, -FixedMath.One));
            WriteVector(writer, new FixVec2(0, FixedMath.One));
            return stream.ToArray();
        }

        internal static FixVec2 ReadVector(BinaryReader reader) => new FixVec2(reader.ReadInt64(), reader.ReadInt64());

        internal static void WriteVector(BinaryWriter writer, FixVec2 vector)
        {
            writer.Write(vector.XRaw);
            writer.Write(vector.YRaw);
        }
    }
}
