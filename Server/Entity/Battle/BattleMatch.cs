using Fantasy;
using Game.Battle.Core;

namespace Game.Server.Battle;

/// <summary>Battle 的单局模拟和参赛者状态。</summary>
public sealed class BattleMatch
{
    public long MatchId, RoomId, GateAddress, PhaseDeadline;
    public MatchStatus Status;
    public byte PendingRetireMask;
    public SubScene Scene;
    public BattleConfig Config;
    public BattleState State;
    public BattleFrameState SyncState;
    public long StartAtMs, EndAtMs;
    public readonly BattlePlayer[] Players = new BattlePlayer[6];
    public readonly List<BattleEvent> Events = new();

    public BattlePlayer FindPlayer(long playerId) =>
        Array.Find(Players, player => player != null && player.PlayerId == playerId);

    public IEnumerable<FrozenSeat> GetRoster()
    {
        foreach (var player in Players)
            if (player != null)
                yield return new FrozenSeat(player.PlayerId, player.Seat, player.Team);
    }
}
