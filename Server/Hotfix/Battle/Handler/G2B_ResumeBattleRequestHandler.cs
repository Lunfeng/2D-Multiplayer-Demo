using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle.Handler;

public sealed class G2B_ResumeBattleRequestHandler : AddressRPC<Scene, G2B_ResumeBattleRequest, B2G_ResumeBattleResponse>
{
    protected override async FTask Run(Scene scene, G2B_ResumeBattleRequest request, B2G_ResumeBattleResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        response.RequestId = request.RequestId;
        var player = scene.FindMatch(request.MatchId)?.FindPlayer(request.PlayerId);
        if (request.RequestId != 0 && player != null)
            response.InputAddress = player.Resume(request.GateSessionAddress);
        if (response.InputAddress == 0)
            response.ErrorCode = (uint)GameError.MatchUnavailable;
        await FTask.CompletedTask;
    }
}
