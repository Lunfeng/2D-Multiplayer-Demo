using Fantasy;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Gate;

/// <summary>Gate 对一局 Battle 的登记，保留冻结身份、主动退场记录和结算视图。</summary>
public sealed class GateMatch
{
    public long Id, RoomId, BattleAddress;
    public uint Seed;
    public required FrozenSeat[] Roster;
    public MatchStatus Status = MatchStatus.Creating;
    public readonly HashSet<long> LeftPlayers = new();
    public ulong Revision;
    public readonly Dictionary<long, SettlementView> SettlementViews = new();
    public bool SettlementStarted, Settled;
}
