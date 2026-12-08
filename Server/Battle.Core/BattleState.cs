using System;
using System.Collections.Generic;

namespace Game.Battle.Core
{
    public readonly struct BattleConfigKey
    {
        public readonly uint SimulationVersion, MapId, MapVersion, RulesVersion;
        public BattleConfigKey(uint sim, uint map, uint mapVersion, uint rules)
            => (SimulationVersion, MapId, MapVersion, RulesVersion) = (sim, map, mapVersion, rules);
    }

    public readonly struct FrameInputs
    {
        public readonly FrameInput Seat0, Seat1, Seat2, Seat3, Seat4, Seat5;

        public FrameInput this[int seat] => seat switch
        {
            0 => Seat0,
            1 => Seat1,
            2 => Seat2,
            3 => Seat3,
            4 => Seat4,
            5 => Seat5,
            _ => throw new ArgumentOutOfRangeException(nameof(seat))
        };

        public FrameInputs(FrameInput seat0, FrameInput seat1, FrameInput seat2,
            FrameInput seat3, FrameInput seat4, FrameInput seat5)
            => (Seat0, Seat1, Seat2, Seat3, Seat4, Seat5) = (seat0, seat1, seat2, seat3, seat4, seat5);
    }

    public readonly struct FrameCommands
    {
        public readonly int Frame;
        public readonly FrameInputs Inputs;
        public readonly byte RetiredThisFrameMask;

        public FrameCommands(int frame, FrameInputs inputs, byte retiredThisFrameMask)
            => (Frame, Inputs, RetiredThisFrameMask) = (frame, inputs, retiredThisFrameMask);
    }

    public struct PlayerState
    {
        public Team Team;
        public FixVec2 Position, Facing;
        public ushort Health;
        public int NextFireFrame, RespawnFrame;
        public PickupKind HeldPickup;
    }

    public struct BulletState
    {
        public uint Id;
        public byte ShooterSeat;
        public int SpawnFrame;
        public FixVec2 Origin, Position, Direction;
        public long DistanceRaw;
    }

    public struct PickupState
    {
        public uint Id, PointId;
        public PickupKind Kind;
        public FixVec2 Position;
    }

    public sealed class BattleState
    {
        public long MatchId { get; internal set; }
        public BattleConfigKey Config { get; internal set; }
        public int CompletedFrame { get; internal set; }
        public BattlePhase Phase { get; internal set; }
        public BattleOutcome Outcome { get; internal set; }
        public int LastPrepareFrame { get; internal set; }
        public int LastBattleFrame { get; internal set; }
        public ushort UpperScore { get; internal set; }
        public ushort LowerScore { get; internal set; }
        public uint RandomState { get; internal set; }
        public int NextPickupFrame { get; internal set; }
        public uint NextObjectId { get; internal set; }
        public byte RosterMask { get; internal set; }
        public byte RetiredMask { get; internal set; }

        internal readonly PlayerState[] PlayerSlots = new PlayerState[6];
        internal readonly List<BulletState> LiveBullets = new();
        internal readonly List<PickupState> LivePickups = new();
        internal BattleState() { }

        public PlayerState GetPlayer(int seat) => PlayerSlots[seat];
        public int BulletCount => LiveBullets.Count;
        public BulletState GetBullet(int index) => LiveBullets[index];
        public int PickupCount => LivePickups.Count;
        public PickupState GetPickup(int index) => LivePickups[index];
    }
}
