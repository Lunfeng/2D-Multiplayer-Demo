using Game.Battle.Core;

namespace Game.Server.Battle;

/// <summary>最后一帧广播后冻结的结算数据。</summary>
public readonly record struct MatchResult(long MatchId, long RoomId, ushort Blue, ushort Red,
    BattleOutcome Outcome, BattleFinishReason FinishReason, FrozenSeat[] Roster);
