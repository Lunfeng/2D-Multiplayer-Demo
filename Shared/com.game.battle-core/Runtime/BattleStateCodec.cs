using System;
using System.Collections.Generic;
using System.IO;

namespace Game.Battle.Core
{
    public enum SnapshotError { None, MalformedPayload, VersionMismatch, HashMismatch, FrameMismatch }

    public static class BattleStateCodec
    {
        public const ushort StateSchemaVersion = 2;
        public const int MinimumLength = 330;

        // 快照与状态哈希共用这份字节布局。字段顺序、宽度或列表顺序的变化会影响双端一致性。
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

        public static ulong ComputeHash(BattleState state) => ComputeHash(Encode(state));
        public static ulong ComputeHash(ReadOnlySpan<byte> bytes) => XxHash64.Hash(bytes);

        public static bool TryReadConfigKey(ReadOnlySpan<byte> stateBytes, out BattleConfigKey key)
        {
            key = default;
            if (stateBytes.Length < MinimumLength ||
                System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(stateBytes) != StateSchemaVersion)
                return false;
            using var reader = new BinaryReader(new MemoryStream(stateBytes.Slice(10, 16).ToArray()));
            key = ReadKey(reader);
            return true;
        }

        public static bool TryRestore(BattleSnapshot snapshot, BattleConfig config, out BattleState state,
            out SnapshotError error)
        {
            state = null;
            error = SnapshotError.MalformedPayload;
            if (snapshot == null || snapshot.StateBytes.Length < MinimumLength)
                return false;

            using var reader = new BinaryReader(new MemoryStream(snapshot.StateBytes.ToArray()));
            if (reader.ReadUInt16() != StateSchemaVersion)
            {
                error = SnapshotError.VersionMismatch;
                return false;
            }
            long matchId = reader.ReadInt64();
            var key = ReadKey(reader);
            if (!key.Equals(config.Key))
            {
                error = SnapshotError.VersionMismatch;
                return false;
            }

            // 先读到候选状态。核对封套的对局与帧号、字段约束和哈希之后，才交给调用方。
            var candidate = new BattleState
            {
                MatchId = matchId,
                Config = key,
                CompletedFrame = reader.ReadInt32(),
                Phase = (BattlePhase)reader.ReadByte(),
                Outcome = (BattleOutcome)reader.ReadByte(),
                LastPrepareFrame = reader.ReadInt32(),
                LastBattleFrame = reader.ReadInt32(),
                UpperScore = reader.ReadUInt16(),
                LowerScore = reader.ReadUInt16(),
                RandomState = reader.ReadUInt32(),
                NextPickupFrame = reader.ReadInt32(),
                NextObjectId = reader.ReadUInt32(),
                RosterMask = reader.ReadByte(),
                RetiredMask = reader.ReadByte()
            };
            if (matchId != snapshot.MatchId || candidate.CompletedFrame != snapshot.CompletedFrame)
            {
                error = SnapshotError.FrameMismatch;
                return false;
            }
            if (!ValidHeader(candidate, config.Rules) || !ReadPlayers(reader, candidate, config) ||
                !ReadObjects(reader, candidate, config))
                return false;
            if (ComputeHash(snapshot.StateBytes.Span) != snapshot.StateHash)
            {
                error = SnapshotError.HashMismatch;
                return false;
            }

            state = candidate;
            error = SnapshotError.None;
            return true;
        }

        private static BattleConfigKey ReadKey(BinaryReader reader)
            => new BattleConfigKey(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32());

        private static bool ValidHeader(BattleState state, BattleRules rules)
        {
            int frame = state.CompletedFrame;
            if (state.MatchId <= 0 || frame < 0 || frame > state.LastBattleFrame ||
                state.LastPrepareFrame != rules.PrepareFrames ||
                state.LastBattleFrame != rules.PrepareFrames + rules.BattleFrames ||
                state.UpperScore > rules.MaxScore || state.LowerScore > rules.MaxScore ||
                state.RandomState == 0 || state.NextObjectId == 0 ||
                state.NextObjectId > 1 + 7L * frame || state.NextPickupFrame <= frame ||
                state.NextPickupFrame < rules.FirstPickupFrame ||
                state.NextPickupFrame > Math.Max(rules.FirstPickupFrame, frame + rules.PickupIntervalFrames) ||
                (state.NextPickupFrame - rules.FirstPickupFrame) % rules.PickupIntervalFrames != 0 ||
                !BattleSimulation.IsRoster(state.RosterMask) || (state.RetiredMask & ~state.RosterMask) != 0)
                return false;
            if (frame <= state.LastPrepareFrame)
                return state.Phase == BattlePhase.Prepare && state.Outcome == BattleOutcome.Pending &&
                    state.UpperScore == rules.InitialScore && state.LowerScore == rules.InitialScore;
            if (frame < state.LastBattleFrame && state.UpperScore > 0 && state.LowerScore > 0)
                return state.Phase == BattlePhase.Playing && state.Outcome == BattleOutcome.Pending;

            var result = state.UpperScore == state.LowerScore ? BattleOutcome.Draw :
                state.UpperScore > state.LowerScore ? BattleOutcome.Upper : BattleOutcome.Lower;
            return state.Phase == BattlePhase.Finished && state.Outcome == result;
        }

        private static bool ReadPlayers(BinaryReader reader, BattleState state, BattleConfig config)
        {
            for (int seat = 0; seat < 6; seat++)
            {
                var player = new PlayerState
                {
                    Team = (Team)reader.ReadByte(),
                    Position = BattleConfigCodec.ReadVector(reader),
                    Facing = BattleConfigCodec.ReadVector(reader),
                    Health = reader.ReadUInt16(),
                    NextFireFrame = reader.ReadInt32(),
                    RespawnFrame = reader.ReadInt32(),
                    HeldPickup = (PickupKind)reader.ReadByte()
                };
                if (!BattleSimulation.HasSeat(state.RosterMask, seat))
                {
                    if (!player.Equals(default(PlayerState)))
                        return false;
                    continue;
                }

                bool retired = BattleSimulation.HasSeat(state.RetiredMask, seat);
                if (player.Team != BattleSimulation.TeamOf(seat) || !config.Contains(player.Position) ||
                    !BattleRules.IsDirection(player.Facing) || player.Health > config.Rules.MaxHealth ||
                    player.NextFireFrame <= state.LastPrepareFrame ||
                    player.NextFireFrame > Math.Max(state.LastPrepareFrame + 1, state.CompletedFrame + config.Rules.FireCooldownFrames)
                    || (byte)player.HeldPickup > (byte)PickupKind.Health)
                    return false;
                if (retired || player.Health != 0)
                {
                    if (player.RespawnFrame != 0 || (retired && player.HeldPickup != PickupKind.None))
                        return false;
                }
                else if (player.RespawnFrame <= state.CompletedFrame ||
                         player.RespawnFrame > state.CompletedFrame + config.Rules.RespawnDelayFrames)
                {
                    return false;
                }

                state.PlayerSlots[seat] = player;
            }
            return true;
        }

        private static bool ReadObjects(BinaryReader reader, BattleState state, BattleConfig config)
        {
            var ids = new HashSet<uint>();
            uint bulletCount = reader.ReadUInt32();
            int activeSeats = 0;
            for (int seat = 0; seat < 6; seat++)
                if (BattleSimulation.HasSeat(state.RosterMask, seat))
                    activeSeats++;

            long flightFrames = config.Rules.FlightFrames;
            long maxBullets = activeSeats * ((flightFrames + config.Rules.FireCooldownFrames - 1) /
                config.Rules.FireCooldownFrames);
            if (bulletCount > maxBullets || !HasBytes(reader, bulletCount * 65L + 4) ||
                (state.Phase == BattlePhase.Prepare && bulletCount != 0))
                return false;
            uint lastId = 0;
            for (int index = 0; index < bulletCount; index++)
            {
                var bullet = new BulletState
                {
                    Id = reader.ReadUInt32(),
                    ShooterSeat = reader.ReadByte(),
                    SpawnFrame = reader.ReadInt32(),
                    Origin = BattleConfigCodec.ReadVector(reader),
                    Position = BattleConfigCodec.ReadVector(reader),
                    Direction = BattleConfigCodec.ReadVector(reader),
                    DistanceRaw = reader.ReadInt64()
                };
                if (bullet.Id <= lastId || bullet.Id >= state.NextObjectId ||
                    bullet.ShooterSeat >= 6 || !BattleSimulation.HasSeat(state.RosterMask, bullet.ShooterSeat) ||
                    bullet.SpawnFrame <= state.LastPrepareFrame || bullet.SpawnFrame > state.CompletedFrame ||
                    !config.Contains(bullet.Origin) || !BattleRules.IsDirection(bullet.Direction) ||
                    bullet.DistanceRaw < 0 || bullet.DistanceRaw >= config.Rules.BulletRangeRaw ||
                    bullet.DistanceRaw != config.Rules.DistanceAfter(state.CompletedFrame - bullet.SpawnFrame + 1) ||
                    !bullet.Position.Equals(FixedMath.Travel(bullet.Origin, bullet.Direction, bullet.DistanceRaw)))
                    return false;
                lastId = bullet.Id;
                ids.Add(bullet.Id);
                state.LiveBullets.Add(bullet);
            }

            uint pickupCount = reader.ReadUInt32();
            if (pickupCount > config.PickupPoints.Count || reader.BaseStream.Length - reader.BaseStream.Position != pickupCount * 25L ||
                (state.CompletedFrame < config.Rules.FirstPickupFrame && pickupCount != 0))
                return false;
            lastId = 0;
            var points = new HashSet<uint>();
            for (int index = 0; index < pickupCount; index++)
            {
                var pickup = new PickupState
                {
                    Id = reader.ReadUInt32(), PointId = reader.ReadUInt32(), Kind = (PickupKind)reader.ReadByte(),
                    Position = BattleConfigCodec.ReadVector(reader)
                };
                if (pickup.Id <= lastId || pickup.Id >= state.NextObjectId || !ids.Add(pickup.Id) ||
                    !points.Add(pickup.PointId) || !config.TryGetPoint(pickup.PointId, out var point) ||
                    !point.Position.Equals(pickup.Position) || (pickup.Kind != PickupKind.Score && pickup.Kind != PickupKind.Health))
                    return false;
                lastId = pickup.Id;
                state.LivePickups.Add(pickup);
            }
            return true;
        }

        private static bool HasBytes(BinaryReader reader, long count)
            => reader.BaseStream.Length - reader.BaseStream.Position >= count;
    }
}
