using Fantasy;
using Fantasy.Async;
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

    /// <summary>与普通输入走同一校验入口，联调时可在撤销前暂扣一份指定序号的旧输入。</summary>
    public static async FTask AcceptInputAsync(this BattleInputBindingComponent binding, C2B_BattleInput message)
    {
        if (!DemoQaOptions.RevokeRace || message.InputSequence != 4001)
        {
            var result = binding.AcceptInput(message);
            if (DemoQaOptions.RevokeRace && message.InputSequence == 3 && result == InputDisposition.Accepted)
                Log.Info($"QA buffered input match={binding.Match.MatchId} seat={binding.Seat} version={binding.Version} target={message.TargetFrame}");
            return;
        }

        var match = binding.Match;
        var version = binding.Version;
        var seat = binding.Seat;
        var target = message.TargetFrame;
        Log.Info($"QA holding received input match={match.MatchId} seat={seat} version={version} target={target} at={match.State.CompletedFrame}");
        while (!binding.IsDisposed && binding.Enabled && match.State.CompletedFrame <= target + 30 &&
               match.Status == MatchStatus.Active)
            await match.Scene.TimerComponent.Net.WaitAsync(10);
        var disposition = binding.AcceptInput(message);
        Log.Info($"QA released received input match={match.MatchId} seat={seat} version={version} target={target} at={match.State.CompletedFrame} disposition={disposition}");
    }
}
