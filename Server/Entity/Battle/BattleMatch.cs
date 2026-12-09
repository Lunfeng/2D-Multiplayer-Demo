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

    /// <summary>按玩家 ID 查找该局的参赛者，查不到时返回空。</summary>
    public BattlePlayer FindPlayer(long playerId) =>
        Array.Find(Players, player => player != null && player.PlayerId == playerId);

    /// <summary>逐个枚举已占用座位的玩家、座位和队伍，用于冻结参赛名单。</summary>
    public IEnumerable<FrozenSeat> GetRoster()
    {
        foreach (var player in Players)
            if (player != null)
                yield return new FrozenSeat(player.PlayerId, player.Seat, player.Team);
    }
}
