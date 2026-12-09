using System.Numerics;

namespace Game.Battle.Core
{
    public static class BattleCollision
    {
        /// <summary>沿子弹本帧行进线段查找最先接触的存活敌方座位。</summary>
        public static bool TryFindFirstHit(BattleState state, BattleConfig config,
            in BulletState bullet, in FixVec2 start, in FixVec2 end, out byte targetSeat)
        {
            var dx = (BigInteger)end.XRaw - start.XRaw;
            var dy = (BigInteger)end.YRaw - start.YRaw;
            var a = dx * dx + dy * dy;
            var radius = (BigInteger)config.Rules.FootRadiusRaw + config.Rules.BulletRadiusRaw;
            var radiusSquared = radius * radius;
            Team shooterTeam = state.GetPlayer(bullet.ShooterSeat).Team;
            targetSeat = byte.MaxValue;
            BigInteger firstB = 0;
            BigInteger firstDiscriminant = 0;
            long firstContact = -1;

            for (byte seat = 0; seat < 6; seat++)
            {
                var player = state.GetPlayer(seat);
                if (!BattleSimulation.IsAliveAndPresent(state, seat) || player.Team == shooterTeam)
                    continue;

                var mx = (BigInteger)start.XRaw - player.Position.XRaw;
                var my = (BigInteger)start.YRaw - player.Position.YRaw;
                var b = mx * dx + my * dy;
                var c = mx * mx + my * my - radiusSquared;
                if (c <= 0)
                {
                    if (targetSeat == byte.MaxValue ||
                        (firstContact < 0 ? Contact(a, firstB, firstDiscriminant) : firstContact) > 0)
                        targetSeat = seat;
                    return true;
                }

                if (a.IsZero || b >= 0)
                    continue;

                var discriminant = b * b - a * c;
                if (-b >= a ? a + 2 * b + c > 0 : discriminant < 0)
                    continue;
                if (targetSeat == byte.MaxValue)
                {
                    targetSeat = seat;
                    firstB = b;
                    firstDiscriminant = discriminant;
                    continue;
                }

                if (firstContact < 0)
                    firstContact = Contact(a, firstB, firstDiscriminant);
                long contact = Contact(a, b, discriminant);
                if (contact < firstContact)
                {
                    firstContact = contact;
                    targetSeat = seat;
                }
            }

            return targetSeat != byte.MaxValue;
        }

        /// <summary>求线段上与目标碰撞圆首次接触的定点行程比例。</summary>
        private static long Contact(BigInteger a, BigInteger b, BigInteger discriminant)
        {
            const long scale = FixedMath.One;
            var root = FixedMath.CeilingSqrt(discriminant * scale * scale);
            return (long)((-b * scale - root) / a);
        }

        /// <summary>选出拾取半径内最近的空道具槽玩家，距离相同时优先较小的座位编号。</summary>
        public static bool TryFindPickupWinner(BattleState state,
            in PickupState pickup, long pickupRadiusRaw, out byte targetSeat)
        {
            var nearest = (BigInteger)pickupRadiusRaw * pickupRadiusRaw;
            targetSeat = byte.MaxValue;
            for (byte seat = 0; seat < 6; seat++)
            {
                var player = state.GetPlayer(seat);
                if (!BattleSimulation.IsAliveAndPresent(state, seat) || player.HeldPickup != PickupKind.None)
                    continue;

                var distance = FixedMath.DistanceSquared(pickup.Position, player.Position);
                if (distance > nearest || (distance == nearest && targetSeat != byte.MaxValue))
                    continue;

                nearest = distance;
                targetSeat = seat;
            }

            return targetSeat != byte.MaxValue;
        }
    }
}
