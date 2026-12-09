using Fantasy.Entitas;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>管理参赛者的输入地址、收帧地址和退场状态。</summary>
public static class BattlePlayerSystem
{
    public static BattleInputBinding CreateBinding(this BattlePlayer player)
    {
        var binding = Entity.Create<BattleInputBinding>(player.Match.Scene, false, true);
        binding.Player = player;
        player.Binding = binding;
        return binding;
    }

    public static void DropBinding(this BattlePlayer player)
    {
        var binding = player.Binding;
        player.Binding = null;
        player.ReceiverAddress = 0;
        player.PendingInput = default;
        if (binding != null)
        {
            binding.Player = null;
            binding.Dispose();
        }
    }

    public static void SendInitialFrame(this BattlePlayer player, long receiverAddress)
    {
        BattleSystem.SendFrame(player.Match, receiverAddress);
        player.ReceiverAddress = receiverAddress;
    }

    public static long Resume(this BattlePlayer player, long receiverAddress)
    {
        if (player.Match.Status != MatchStatus.Active || player.IsRetiringOrRetired() || receiverAddress == 0)
            return 0;

        if (player.Binding == null || player.ReceiverAddress != receiverAddress)
        {
            player.DropBinding();
            player.CreateBinding();
        }
        player.SendInitialFrame(receiverAddress);
        return player.Binding.Address;
    }

    public static void Revoke(this BattlePlayer player, long receiverAddress)
    {
        if (receiverAddress != 0 && player.ReceiverAddress == receiverAddress)
            player.DropBinding();
    }

    public static void Retire(this BattlePlayer player)
    {
        var match = player.Match;
        if (match.Status is not (MatchStatus.Created or MatchStatus.Active) || player.IsRetiringOrRetired())
            return;

        player.DropBinding();
        match.PendingRetireMask |= (byte)(1 << player.Seat);
    }

    private static bool IsRetiringOrRetired(this BattlePlayer player) =>
        ((player.Match.PendingRetireMask | player.Match.State.RetiredMask) & (1 << player.Seat)) != 0;
}
