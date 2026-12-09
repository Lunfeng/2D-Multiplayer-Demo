using Fantasy.Entitas;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>管理参赛者的输入地址、收帧地址和退场状态。</summary>
public static class BattlePlayerSystem
{
    /// <summary>为玩家在所属 Battle 场景创建地址实体，并建立双向绑定。</summary>
    public static BattleInputBinding CreateBinding(this BattlePlayer player)
    {
        var binding = Entity.Create<BattleInputBinding>(player.Match.Scene, false, true);
        binding.Player = player;
        player.Binding = binding;
        return binding;
    }

    /// <summary>解除输入和收帧地址，清空待处理操作并释放旧绑定实体。</summary>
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

    /// <summary>向指定会话发送当前权威快照，再将它登记为后续帧的接收者。</summary>
    public static void SendInitialFrame(this BattlePlayer player, long receiverAddress)
    {
        BattleSystem.SendFrame(player.Match, receiverAddress);
        player.ReceiverAddress = receiverAddress;
    }

    /// <summary>为可回场的玩家复用或重建输入绑定，补发权威快照后返回输入地址。</summary>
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

    /// <summary>仅当请求携带的地址仍是当前接收会话时撤销绑定。</summary>
    public static void Revoke(this BattlePlayer player, long receiverAddress)
    {
        if (receiverAddress != 0 && player.ReceiverAddress == receiverAddress)
            player.DropBinding();
    }

    /// <summary>停止接收该玩家的输入，并将退场登记到下一次模拟推进。</summary>
    public static void Retire(this BattlePlayer player)
    {
        var match = player.Match;
        if (match.Status is not (MatchStatus.Created or MatchStatus.Active) || player.IsRetiringOrRetired())
            return;

        player.DropBinding();
        match.PendingRetireMask |= (byte)(1 << player.Seat);
    }

    /// <summary>检查该玩家的退场是否已经排队或已经被模拟提交。</summary>
    private static bool IsRetiringOrRetired(this BattlePlayer player) =>
        ((player.Match.PendingRetireMask | player.Match.State.RetiredMask) & (1 << player.Seat)) != 0;
}
