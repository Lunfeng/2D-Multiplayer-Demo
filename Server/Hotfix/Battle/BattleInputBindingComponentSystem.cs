using Fantasy;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>校验并接收绑定到单个座位及会话版本的战斗输入。</summary>
public static class BattleInputBindingComponentSystem
{
    /// <summary>只接受当前有效版本在未来 12 帧窗口中的第一份合法输入。</summary>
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
        int target = message.TargetFrame;
        if (target <= match.State.CompletedFrame || target > match.State.CompletedFrame + seat.Inputs.Length)
            return InputDisposition.OutOfWindow;
        if (!BattleWire.TryInput(message.Input, out var input))
            return InputDisposition.InvalidInput;
        // 槽位按帧号循环复用。同一目标帧、同一会话只采用第一份合法输入。
        int index = target % seat.Inputs.Length;
        if (seat.Inputs[index].Frame == target && seat.Inputs[index].Version == binding.Version)
            return InputDisposition.AlreadyReceived;
        seat.Inputs[index] = new InputSlot(target, message.InputSequence, binding.Version, input);
        return InputDisposition.Accepted;
    }
}
