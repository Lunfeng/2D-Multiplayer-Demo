using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle.Handler;

public sealed class G2B_LeaveBattleRequestHandler : AddressRPC<Scene, G2B_LeaveBattleRequest, B2G_LeaveBattleResponse>
{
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
