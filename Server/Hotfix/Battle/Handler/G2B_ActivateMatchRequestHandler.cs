using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle.Handler;

/// <summary>接收 Gate 的ActivateMatch RPC。</summary>
public sealed class G2B_ActivateMatchRequestHandler : AddressRPC<Scene, G2B_ActivateMatchRequest, B2G_ActivateMatchResponse>
{
    /// <summary>提交激活及可接收第 0 帧的会话列表。</summary>
    protected override async FTask Run(Scene scene, G2B_ActivateMatchRequest request, B2G_ActivateMatchResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var match = scene.FindMatch(request.MatchId);
        if (match == null)
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }
        response.Status = (uint)match.Activate(request.Receivers.Take(6));
        await FTask.CompletedTask;
    }
}
