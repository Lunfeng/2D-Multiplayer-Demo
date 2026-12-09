using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate.Match.Handler;

/// <summary>接收关闭待结算页的请求。</summary>
public sealed class C2G_CloseSettlementRequestHandler : MessageRPC<C2G_CloseSettlementRequest, G2C_CloseSettlementResponse>
{
    /// <summary>调用房间组件清除本次结算标记，并回传当前房间视图。</summary>
    protected override async FTask Run(Session session, C2G_CloseSettlementRequest request,
        G2C_CloseSettlementResponse response, Action reply)
    {
        var rooms = session.Scene.GetComponent<GateRoomComponent>();
        var result = rooms.CloseSettlement(session, request.RoomId, request.MatchId);
        response.MatchId = request.MatchId;
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
        await FTask.CompletedTask;
    }
}
