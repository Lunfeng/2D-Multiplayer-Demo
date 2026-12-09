using Fantasy;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>将当前输入地址收到的操作写入参赛者的待处理输入。</summary>
public static class BattleInputBindingSystem
{
    /// <summary>校验输入确实来自当前有效绑定后写入待处理状态，并保留本帧已收到的按下动作。</summary>
    public static void AcceptInput(this BattleInputBinding binding, C2B_BattleInput message)
    {
        var player = binding.Player;
        if (player == null || player.Binding != binding || player.ReceiverAddress == 0 ||
            player.Match.Status != MatchStatus.Active || message.MatchId != player.Match.MatchId ||
            !TryInput(message.Input, out var input))
            return;

        var pending = player.PendingInput;
        player.PendingInput = new FrameInput(input.MoveX, input.MoveY, input.AimX, input.AimY,
            input.Fire | (pending.Fire & FireButtons.Pressed), input.UsePickupPressed || pending.UsePickupPressed);
    }

    /// <summary>校验协议输入范围并转换成共享模拟输入。</summary>
    public static bool TryInput(BattleFrameInput input, out FrameInput value)
    {
        value = default;
        if (input == null || input.MoveX < -1 || input.MoveX > 1 || input.MoveY < -1 ||
            input.MoveY > 1 || input.AimX < -32767 || input.AimX > 32767 ||
            input.AimY < -32767 || input.AimY > 32767 || input.Fire > 3)
            return false;

        value = new FrameInput((sbyte)input.MoveX, (sbyte)input.MoveY, (short)input.AimX, (short)input.AimY,
            (FireButtons)input.Fire, input.UsePickupPressed);
        return true;
    }
}
