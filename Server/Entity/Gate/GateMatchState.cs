using Fantasy;
using Fantasy.Entitas;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Gate;

/// <summary>Gate Root 管理的开局请求索引和对局登记，用于超时对账、重连和结算。</summary>
public sealed class GateMatchesComponent : Entity
{
    public readonly Dictionary<long, GateMatch> Matches = new();
    public readonly Dictionary<RoomRequestKey, GateMatch> Starts = new();
}

/// <summary>Gate 对一局 Battle 的登记，保留冻结身份、跨场景清理和结算视图直至进行历史查询。</summary>
public sealed class GateMatch
{
    public long Id, RoomId, BattleAddress;
    public BattleConfigKey Key;
    public uint Seed;
    public required FrozenSeat[] Roster;
    /// <summary>开局冻结的入房序号，用于限制重连、发放待结算页和回执投影。</summary>
    public required Dictionary<long, uint> JoinOrders;
    public required RoomRequestKey RequestKey;
    public RoomRequest StartRequest;
    public MatchStatus Status = MatchStatus.Creating;
    public readonly HashSet<long> LeftPlayers = new();
    public readonly HashSet<long> PendingLeaves = new();
    /// <summary>未获 Battle 确认的精确版本撤销，重试时继续使用原版本。</summary>
    public readonly HashSet<(long Player, ulong Version)> PendingRevokes = new();
    public ulong Revision;
    public readonly Dictionary<long, SettlementView> SettlementViews = new();
    public bool CoordinationInFlight;
    public bool Settled, FlushInFlight;
    public MatchResult? SettlementCandidate;
    public TaskCompletionSource<GameError> SettlementInFlight;
}
