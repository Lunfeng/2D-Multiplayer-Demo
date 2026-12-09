using System;
using System.Linq;
using System.Numerics;

namespace Game.Battle.Core
{
    public sealed class BattleRules
    {
        public readonly int TickRate, PrepareFrames, BattleFrames, FireCooldownFrames, RespawnDelayFrames,
            FirstPickupFrame, PickupIntervalFrames, MaxHealth, AttackDamage, InitialScore, MaxScore,
            HitScoreLoss, LethalScoreLoss, ScorePickupAmount, HealthPickupAmount;
        public readonly long MoveSpeedRaw, BulletSpeedRaw, BulletRangeRaw, FootRadiusRaw,
            BulletRadiusRaw, PickupRadiusRaw;
        public readonly FixVec2 UpperFacing, LowerFacing;

        /// <summary>校验并保存 30 帧战斗的时序、数值和距离规则，首个道具生成帧必须晚于准备阶段。</summary>
        public BattleRules(int tickRate, int prepareFrames, int battleFrames, int fireCooldownFrames,
            int respawnDelayFrames, int firstPickupFrame, int pickupIntervalFrames, int maxHealth, int attackDamage,
            int initialScore, int maxScore, int hitScoreLoss, int lethalScoreLoss, int scorePickupAmount,
            int healthPickupAmount, long moveSpeedRaw, long bulletSpeedRaw, long bulletRangeRaw, long footRadiusRaw,
            long bulletRadiusRaw, long pickupRadiusRaw, FixVec2 upperFacing, FixVec2 lowerFacing)
        {
            // The client displays respawn time at 30 ticks per second.
            if (tickRate != 30)
                throw new ArgumentOutOfRangeException(nameof(tickRate), "The battle tick rate must be 30.");
            if (new[] { prepareFrames, battleFrames, fireCooldownFrames, respawnDelayFrames, firstPickupFrame,
                    pickupIntervalFrames, maxHealth, attackDamage, initialScore, maxScore, hitScoreLoss,
                    lethalScoreLoss, scorePickupAmount, healthPickupAmount }.Any(value => value <= 0 || value > ushort.MaxValue))
                throw new ArgumentException("Battle timing and stat values must be in the range 1–65535.");
            if (firstPickupFrame <= prepareFrames)
                throw new ArgumentOutOfRangeException(nameof(firstPickupFrame), "The first pickup must spawn after preparation.");
            if (moveSpeedRaw <= 0 || bulletSpeedRaw <= 0 || bulletRangeRaw <= 0 || footRadiusRaw <= 0 ||
                bulletRadiusRaw <= 0 || pickupRadiusRaw <= 0)
                throw new ArgumentException("Battle movement, range and radius values must be positive.");

            (TickRate, PrepareFrames, BattleFrames, FireCooldownFrames, RespawnDelayFrames, FirstPickupFrame,
                PickupIntervalFrames) = (tickRate, prepareFrames, battleFrames, fireCooldownFrames, respawnDelayFrames,
                firstPickupFrame, pickupIntervalFrames);
            (MaxHealth, AttackDamage, InitialScore, MaxScore, HitScoreLoss, LethalScoreLoss, ScorePickupAmount,
                HealthPickupAmount) = (maxHealth, attackDamage, initialScore, maxScore, hitScoreLoss, lethalScoreLoss,
                scorePickupAmount, healthPickupAmount);
            (MoveSpeedRaw, BulletSpeedRaw, BulletRangeRaw, FootRadiusRaw, BulletRadiusRaw, PickupRadiusRaw) =
                (moveSpeedRaw, bulletSpeedRaw, bulletRangeRaw, footRadiusRaw, bulletRadiusRaw, pickupRadiusRaw);
            (UpperFacing, LowerFacing) = (upperFacing, lowerFacing);
        }

        /// <summary>取得指定队伍使用的初始朝向。</summary>
        internal FixVec2 Facing(Team team) => team == Team.Blue ? UpperFacing : LowerFacing;

        /// <summary>按经过的帧数计算子弹累计飞行距离，并限制在最大射程内。</summary>
        internal long DistanceAfter(int frames)
            => (long)BigInteger.Min(BulletRangeRaw, (BigInteger)BulletSpeedRaw * frames / TickRate);

        internal int FlightFrames
            => (int)(((BigInteger)BulletRangeRaw * TickRate + BulletSpeedRaw - 1) / BulletSpeedRaw);

        /// <summary>检查向量长度是否在定点归一化允许的舍入范围内。</summary>
        internal static bool IsDirection(FixVec2 vector)
        {
            var square = FixedMath.DistanceSquared(vector, default);
            var one = new BigInteger(FixedMath.One);
            return square <= one * one && square >= (one - 2) * (one - 2);
        }
    }
}
