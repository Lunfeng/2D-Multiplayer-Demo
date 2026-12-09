using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle.Handler;

public sealed class G2B_RevokeBattleBindingRequestHandler : AddressRPC<Scene, G2B_RevokeBattleBindingRequest, B2G_RevokeBattleBindingResponse>
{
    /// <summary>处理 Gate 的会话撤销请求，只撤销仍对应请求地址的战斗绑定。</summary>
    protected override async FTask Run(Scene scene, G2B_RevokeBattleBindingRequest request, B2G_RevokeBattleBindingResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        response.PlayerId = request.PlayerId;
        var player = scene.FindMatch(request.MatchId)?.FindPlayer(request.PlayerId);
        if (player == null)
            response.ErrorCode = (uint)GameError.MatchUnavailable;
        else
            player.Revoke(request.GateSessionAddress);
        await FTask.CompletedTask;
    }
}
