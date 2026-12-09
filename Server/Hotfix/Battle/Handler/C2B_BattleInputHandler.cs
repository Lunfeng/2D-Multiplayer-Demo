using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle.Handler;

/// <summary>将客户端战斗输入交给消息路由命中的座位绑定。</summary>
public sealed class C2B_BattleInputHandler : Address<BattleInputBinding, C2B_BattleInput>
{
    /// <summary>提交战斗输入，采用结果由 Battle 确认帧提供。</summary>
    protected override async FTask Run(BattleInputBinding binding, C2B_BattleInput message)
    {
        binding.AcceptInput(message);
        await FTask.CompletedTask;
    }
}
