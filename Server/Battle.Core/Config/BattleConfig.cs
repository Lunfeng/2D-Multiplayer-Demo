using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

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
        public string SceneKey { get; }
        public FixVec2 BoundsMin { get; }
        public FixVec2 BoundsMax { get; }
        public IReadOnlyList<FixVec2> SpawnBySeat { get; }
        public IReadOnlyList<PickupPoint> PickupPoints { get; }
        public BattleRules Rules { get; }

        public BattleConfig(string sceneKey, FixVec2 min, FixVec2 max,
            FixVec2[] spawns, PickupPoint[] points, BattleRules rules)
        {
            if (string.IsNullOrWhiteSpace(sceneKey))
                throw new ArgumentException("A scene key is required.", nameof(sceneKey));
            if (spawns == null || spawns.Length != 6)
                throw new ArgumentException("Exactly six spawn points are required.", nameof(spawns));
            if (points == null || points.Length == 0)
                throw new ArgumentException("At least one pickup point is required.", nameof(points));

            SceneKey = sceneKey;
            BoundsMin = min;
            BoundsMax = max;
            SpawnBySeat = Array.AsReadOnly(spawns.ToArray());
            PickupPoints = Array.AsReadOnly(points.OrderBy(point => point.Id).ToArray());
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));

            if (!IsValid())
                throw new ArgumentException("Battle configuration has invalid bounds, positions or rules.");
        }

        private bool IsValid()
        {
            if (BoundsMin.XRaw >= BoundsMax.XRaw || BoundsMin.YRaw >= BoundsMax.YRaw ||
                !SpawnBySeat.All(Contains) || !PickupPoints.All(point => Contains(point.Position)) ||
                Rules.InitialScore > Rules.MaxScore || !BattleRules.IsDirection(Rules.UpperFacing) ||
                !BattleRules.IsDirection(Rules.LowerFacing))
                return false;

            uint previousId = 0;
            foreach (var point in PickupPoints)
            {
                if (point.Id <= previousId)
                    return false;
                previousId = point.Id;
            }

            var travel = Math.Max(Rules.MoveSpeedRaw / Rules.TickRate, Rules.BulletRangeRaw);
            return (BigInteger)BoundsMin.XRaw - travel >= long.MinValue &&
                (BigInteger)BoundsMin.YRaw - travel >= long.MinValue &&
                (BigInteger)BoundsMax.XRaw + travel <= long.MaxValue &&
                (BigInteger)BoundsMax.YRaw + travel <= long.MaxValue &&
                (BigInteger)Rules.FootRadiusRaw + Rules.BulletRadiusRaw <= long.MaxValue &&
                (BigInteger)Rules.BulletRangeRaw * Rules.TickRate <= (BigInteger)Rules.BulletSpeedRaw * int.MaxValue;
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
}
