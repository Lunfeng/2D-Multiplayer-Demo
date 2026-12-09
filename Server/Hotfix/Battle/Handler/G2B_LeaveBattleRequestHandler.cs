using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle.Handler;

public sealed class G2B_LeaveBattleRequestHandler : AddressRPC<Scene, G2B_LeaveBattleRequest, B2G_LeaveBattleResponse>
{
    /// <summary>处理 Gate 的退场请求，将目标玩家登记为退场，并回传对局和玩家 ID。</summary>
    protected override async FTask Run(Scene scene, G2B_LeaveBattleRequest request, B2G_LeaveBattleResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        response.PlayerId = request.PlayerId;
        var player = scene.FindMatch(request.MatchId)?.FindPlayer(request.PlayerId);
        if (player == null)
            response.ErrorCode = (uint)GameError.MatchUnavailable;
        else
            player.Retire();
        await FTask.CompletedTask;
    }
}
