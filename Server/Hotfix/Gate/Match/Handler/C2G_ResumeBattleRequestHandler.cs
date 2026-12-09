using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Hotfix.Gate;

namespace Game.Server.Hotfix.Gate.Match.Handler;

/// <summary>接收已经回到房间的客户端发起的手动重连 RPC。</summary>
public sealed class C2G_ResumeBattleRequestHandler : MessageRPC<C2G_ResumeBattleRequest, G2C_ResumeBattleResponse>
{
    /// <summary>回传请求关联标识及手动重连结果。</summary>
    protected override async FTask Run(Session session, C2G_ResumeBattleRequest request, G2C_ResumeBattleResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        response.RequestId = request.RequestId;
        var matches = session.Scene?.GetComponent<MatchComponent>();
        response.ErrorCode = (uint)(matches == null
            ? GameError.NotAuthenticated
            : await matches.ResumeBattleAsync(session, request.MatchId, request.RequestId));
    }
}
