using Fantasy;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>校验并接收绑定到单个座位及会话版本的战斗输入。</summary>
public static class BattleInputBindingComponentSystem
{
    /// <summary>保留当前会话的最新持续输入和已经收到的点按。</summary>
    public static InputDisposition AcceptInput(this BattleInputBindingComponent binding, C2B_BattleInput message)
    {
        var match = binding.Match;
        if (match == null || !binding.Enabled)
            return InputDisposition.BindingInactive;
        var seat = match.Seats[binding.Seat];
        if (match.Status != MatchStatus.Active || !ReferenceEquals(seat.Binding, binding) ||
            (match.LeftMask & (1 << binding.Seat)) != 0)
            return InputDisposition.BindingInactive;
        if (message.MatchId != match.MatchId)
            return InputDisposition.MatchMismatch;
        if (message.InputSequence <= seat.LastInputSequence)
            return InputDisposition.AlreadyReceived;
        if (!BattleWire.TryInput(message.Input, out var input))
            return InputDisposition.InvalidInput;
        var pending = seat.PendingInput;
        seat.PendingInput = new FrameInput(input.MoveX, input.MoveY, input.AimX, input.AimY,
            input.Fire | (pending.Fire & FireButtons.Pressed), input.UsePickupPressed || pending.UsePickupPressed);
        seat.LastInputSequence = message.InputSequence;
        return InputDisposition.Accepted;
    }
}
