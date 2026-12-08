using System;
using System.IO;

namespace Game.Battle.Core
{
    public static class BattleStateCodec
    {
        public const ushort StateSchemaVersion = 2;
        public const int MinimumLength = 330;

        // 保留结算使用的模拟状态哈希格式。
        public static byte[] Encode(BattleState state)
        {
            using var stream = new MemoryStream(MinimumLength + state.BulletCount * 65 + state.PickupCount * 25);
            using var writer = new BinaryWriter(stream);
            writer.Write(StateSchemaVersion);
            writer.Write(state.MatchId);
            writer.Write(state.Config.SimulationVersion);
            writer.Write(state.Config.MapId);
            writer.Write(state.Config.MapVersion);
            writer.Write(state.Config.RulesVersion);
            writer.Write(state.CompletedFrame);
            writer.Write((byte)state.Phase);
            writer.Write((byte)state.Outcome);
            writer.Write(state.LastPrepareFrame);
            writer.Write(state.LastBattleFrame);
            writer.Write(state.UpperScore);
            writer.Write(state.LowerScore);
            writer.Write(state.RandomState);
            writer.Write(state.NextPickupFrame);
            writer.Write(state.NextObjectId);
            writer.Write(state.RosterMask);
            writer.Write(state.RetiredMask);
            foreach (var player in state.PlayerSlots)
            {
                writer.Write((byte)player.Team);
                BattleConfigCodec.WriteVector(writer, player.Position);
                BattleConfigCodec.WriteVector(writer, player.Facing);
                writer.Write(player.Health);
                writer.Write(player.NextFireFrame);
                writer.Write(player.RespawnFrame);
                writer.Write((byte)player.HeldPickup);
            }
            writer.Write((uint)state.BulletCount);
            foreach (var bullet in state.LiveBullets)
            {
                writer.Write(bullet.Id);
                writer.Write(bullet.ShooterSeat);
                writer.Write(bullet.SpawnFrame);
                BattleConfigCodec.WriteVector(writer, bullet.Origin);
                BattleConfigCodec.WriteVector(writer, bullet.Position);
                BattleConfigCodec.WriteVector(writer, bullet.Direction);
                writer.Write(bullet.DistanceRaw);
            }
            writer.Write((uint)state.PickupCount);
            foreach (var pickup in state.LivePickups)
            {
                writer.Write(pickup.Id);
                writer.Write(pickup.PointId);
                writer.Write((byte)pickup.Kind);
                BattleConfigCodec.WriteVector(writer, pickup.Position);
            }

            return stream.ToArray();
        }

        public static ulong ComputeHash(BattleState state) => XxHash64.Hash(Encode(state));
    }
}
