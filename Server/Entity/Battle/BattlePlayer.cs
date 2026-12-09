using Game.Battle.Core;

namespace Game.Server.Battle;

/// <summary>整局保留的参赛者和当前连接的输入状态。</summary>
public sealed class BattlePlayer
{
    public required BattleMatch Match { get; init; }
    public required long PlayerId { get; init; }
    public required byte Seat { get; init; }
    public Team Team => Seat < 3 ? Team.Blue : Team.Red;

    public BattleInputBinding Binding;
    public long ReceiverAddress;
    public FrameInput PendingInput;
}
