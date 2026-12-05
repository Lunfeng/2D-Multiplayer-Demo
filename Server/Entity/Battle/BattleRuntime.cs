using Fantasy;
using Fantasy.Entitas;
using Game.Battle.Core;

namespace Game.Server.Battle;

public enum MatchStatus : uint { Unknown, Creating, Created, Active, Finished, Failed, Aborted }
public enum InputDisposition : byte { Accepted, AlreadyReceived, BindingInactive, MatchMismatch, OutOfWindow, InvalidInput }

public readonly record struct FrozenSeat(long PlayerId, byte Seat, Team Team, ulong SessionVersion);
public readonly record struct InputSlot(int Frame, uint Sequence, ulong Version, FrameInput Input);
public readonly record struct BattleReceiver(long Address, ulong Version, int SendFromFrame);
public readonly record struct MatchResult(long MatchId, long RoomId, BattleConfigKey Config, int FinalFrame,
    ushort UpperScore, ushort LowerScore, BattleOutcome Outcome, ulong Hash, FrozenSeat[] Roster);

public sealed class BattleSeat
{
    public ulong HighestVersion;
    public readonly HashSet<ulong> RevokedVersions = new();
    public BattleInputBindingComponent Binding;
    public BattleReceiver Receiver;
    public readonly InputSlot[] Inputs = new InputSlot[12];
}

public sealed class BattleInputBindingComponent : Entity
{
    public BattleMatch Match;
    public byte Seat;
    public ulong Version;
    public bool Enabled;
}

public sealed class BattleRegistryComponent : Entity
{
    public long TimerId;
    public readonly Dictionary<long, BattleMatch> Matches = new();
    public readonly HashSet<long> Active = new();
    public readonly Queue<Action<long>> Controls = new();
}

public sealed class BattleMatch
{
    public long MatchId, RoomId, GateAddress, ActivatedAt;
    public uint Seed;
    public MatchStatus Status;
    public SubScene Scene;
    public BattleRegistryComponent Registry;
    public BattleConfig Config;
    public BattleState State;
    public ulong Hash;
    public FrozenSeat[] Roster = Array.Empty<FrozenSeat>();
    public readonly BattleSeat[] Seats = { new(), new(), new(), new(), new(), new() };
    public readonly List<BattleEvent> Events = new();
    public readonly TaskCompletionSource<bool> Creation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public byte LeftMask, PendingRetireMask;
    public readonly int[] RetireFrames = new int[6];
    public MatchResult? Final;
    public long NextSettlement;
    public int SettlementAttempts;
    public bool SettlementInFlight, SettleConflict;
}

public sealed class BattleMatchLinkComponent : Entity
{
    public BattleMatch Match;
}
