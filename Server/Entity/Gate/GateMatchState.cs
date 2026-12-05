using Fantasy;
using Fantasy.Entitas;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Gate;

public sealed class GateMatchesComponent : Entity
{
    public readonly Dictionary<long, GateMatch> Matches = new();
    public readonly Dictionary<RoomRequestKey, GateMatch> Starts = new();
}

public sealed class GateMatch
{
    public long Id, RoomId, BattleAddress;
    public BattleConfigKey Key;
    public uint Seed;
    public required FrozenSeat[] Roster;
    public required Dictionary<long, uint> JoinOrders;
    public required RoomRequestKey RequestKey;
    public RoomRequest StartRequest;
    public MatchStatus Status = MatchStatus.Creating;
    public readonly HashSet<long> LeftPlayers = new();
    public readonly HashSet<long> PendingLeaves = new();
    public readonly HashSet<(long Player, ulong Version)> PendingRevokes = new();
    public ulong Revision;
    public readonly Dictionary<long, SettlementView> SettlementViews = new();
    public bool CoordinationInFlight;
    public bool Settled, FlushInFlight;
    public MatchResult? SettlementCandidate;
    public TaskCompletionSource<GameError> SettlementInFlight;
}
