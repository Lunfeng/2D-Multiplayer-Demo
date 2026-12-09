using Game.Battle.Core;

namespace Game.Server.Battle;

/// <summary>开局冻结的玩家、座位和队伍。</summary>
public readonly record struct FrozenSeat(long PlayerId, byte Seat, Team Team);
