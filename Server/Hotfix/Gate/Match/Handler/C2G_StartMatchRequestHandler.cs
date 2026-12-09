using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Hotfix.Gate;

namespace Game.Server.Hotfix.Gate.Match.Handler;

/// <summary>接收房主的开局 RPC 并填充协调结果。</summary>
public sealed class C2G_StartMatchRequestHandler : MessageRPC<C2G_StartMatchRequest, G2C_StartMatchResponse>
{
    /// <summary>映射请求的房间版本和请求号，并填写开局回执。</summary>
    protected override async FTask Run(Session session, C2G_StartMatchRequest request, G2C_StartMatchResponse response, Action reply)
    {
        var matches = session.Scene?.GetComponent<MatchComponent>();
        var result = matches == null
            ? new StartMatchResult(GameError.NotAuthenticated)
            : await matches.StartAsync(session, request.RoomId, request.ExpectedRevision);
        response.ErrorCode = (uint)result.Error;
        response.MatchId = result.MatchId;
        response.RoomRevision = result.Revision;
        response.StartStatus = result.Status;
    }
}
