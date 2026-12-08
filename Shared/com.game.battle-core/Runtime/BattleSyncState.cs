using System;
using System.IO;

namespace Game.Battle.Core
{
    public sealed class BattleSyncState
    {
        public long MatchId, StartAtMs, EndAtMs;
        public int CompletedFrame;
        public uint MapId, MapVersion;
        public BattlePhase Phase;
        public BattleOutcome Outcome;
        public byte RosterMask, RetiredMask;
        public ushort UpperScore, LowerScore, MaxHealth;
        public readonly BattleSyncPlayer[] Players = new BattleSyncPlayer[6];
        public BattleSyncBullet[] Bullets = Array.Empty<BattleSyncBullet>();
        public BattleSyncPickup[] Pickups = Array.Empty<BattleSyncPickup>();
    }

    public struct BattleSyncPlayer
    {
        public FixVec2 Position, Facing;
        public ushort Health;
        public int RespawnFrame;
        public PickupKind HeldPickup;
    }

    public struct BattleSyncBullet
    {
        public uint Id;
        public FixVec2 Position;
    }

    public struct BattleSyncPickup
    {
        public uint Id;
        public PickupKind Kind;
        public FixVec2 Position;
    }

    public static class BattleSyncCodec
    {
        private const ushort Version = 1;
        private const int MinimumLength = 290;
        private const int BulletSize = 20;
        private const int PickupSize = 21;

        public static byte[] Encode(BattleSyncState state)
        {
            using var stream = new MemoryStream(MinimumLength + state.Bullets.Length * BulletSize +
                state.Pickups.Length * PickupSize);
            using var writer = new BinaryWriter(stream);
            writer.Write(Version);
            writer.Write(state.MatchId);
            writer.Write(state.CompletedFrame);
            writer.Write(state.MapId);
            writer.Write(state.MapVersion);
            writer.Write(state.StartAtMs);
            writer.Write(state.EndAtMs);
            writer.Write((byte)state.Phase);
            writer.Write((byte)state.Outcome);
            writer.Write(state.RosterMask);
            writer.Write(state.RetiredMask);
            writer.Write(state.UpperScore);
            writer.Write(state.LowerScore);
            writer.Write(state.MaxHealth);
            foreach (var player in state.Players)
            {
                WriteVector(writer, player.Position);
                WriteVector(writer, player.Facing);
                writer.Write(player.Health);
                writer.Write(player.RespawnFrame);
                writer.Write((byte)player.HeldPickup);
            }
            writer.Write(state.Bullets.Length);
            foreach (var bullet in state.Bullets)
            {
                writer.Write(bullet.Id);
                WriteVector(writer, bullet.Position);
            }
            writer.Write(state.Pickups.Length);
            foreach (var pickup in state.Pickups)
            {
                writer.Write(pickup.Id);
                writer.Write((byte)pickup.Kind);
                WriteVector(writer, pickup.Position);
            }
            return stream.ToArray();
        }

        public static bool TryDecode(byte[] bytes, out BattleSyncState state)
        {
            state = null;
            if (bytes == null || bytes.Length < MinimumLength)
                return false;
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt16() != Version)
                return false;
            var candidate = new BattleSyncState
            {
                MatchId = reader.ReadInt64(),
                CompletedFrame = reader.ReadInt32(),
                MapId = reader.ReadUInt32(),
                MapVersion = reader.ReadUInt32(),
                StartAtMs = reader.ReadInt64(),
                EndAtMs = reader.ReadInt64(),
                Phase = (BattlePhase)reader.ReadByte(),
                Outcome = (BattleOutcome)reader.ReadByte(),
                RosterMask = reader.ReadByte(),
                RetiredMask = reader.ReadByte(),
                UpperScore = reader.ReadUInt16(),
                LowerScore = reader.ReadUInt16(),
                MaxHealth = reader.ReadUInt16()
            };
            for (int i = 0; i < candidate.Players.Length; i++)
                candidate.Players[i] = new BattleSyncPlayer
                {
                    Position = ReadVector(reader),
                    Facing = ReadVector(reader),
                    Health = reader.ReadUInt16(),
                    RespawnFrame = reader.ReadInt32(),
                    HeldPickup = (PickupKind)reader.ReadByte()
                };

            int bullets = reader.ReadInt32();
            if (bullets < 0 || bullets > (stream.Length - stream.Position - sizeof(int)) / BulletSize)
                return false;
            candidate.Bullets = new BattleSyncBullet[bullets];
            for (int i = 0; i < bullets; i++)
                candidate.Bullets[i] = new BattleSyncBullet { Id = reader.ReadUInt32(), Position = ReadVector(reader) };

            int pickups = reader.ReadInt32();
            if (pickups < 0 || pickups * (long)PickupSize != stream.Length - stream.Position)
                return false;
            candidate.Pickups = new BattleSyncPickup[pickups];
            for (int i = 0; i < pickups; i++)
                candidate.Pickups[i] = new BattleSyncPickup
                {
                    Id = reader.ReadUInt32(),
                    Kind = (PickupKind)reader.ReadByte(),
                    Position = ReadVector(reader)
                };

            state = candidate;
            return true;
        }

        public static ulong ComputeHash(ReadOnlySpan<byte> bytes) => XxHash64.Hash(bytes);

        private static void WriteVector(BinaryWriter writer, FixVec2 vector)
        {
            writer.Write(vector.XRaw);
            writer.Write(vector.YRaw);
        }

        private static FixVec2 ReadVector(BinaryReader reader) => new FixVec2(reader.ReadInt64(), reader.ReadInt64());
    }
}
