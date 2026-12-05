using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

/// <summary>处理客户端登录 RPC，将账号组件的结果映射到协议响应。</summary>
public sealed class LoginHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    /// <summary>从 Gate Scene 取得账号组件。登录成功时填写账号、余额版本和入口视图。</summary>
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        var accounts = session.Scene.GetComponent<GateAccountComponent>();
        var result = await accounts.LoginAsync(session, request.AccountName);
        response.ErrorCode = (uint)result.Error;
        if (result.Error != GameError.None)
            return;

        response.PlayerId = result.PlayerId;
        response.Balance = result.Balance.Coins;
        response.BalanceVersion = result.Balance.Version;
        response.EntryPage = (uint)result.EntryPage;
        response.Room = result.Room;
        response.Settlement = result.Settlement;
    }
}

/// <summary>接收客户端的建房 RPC。</summary>
public sealed class CreateRoomHandler : MessageRPC<C2G_CreateRoomRequest, G2C_CreateRoomResponse>
{
    /// <summary>读取建房请求并填写房间组件返回的回执。</summary>
    protected override async FTask Run(Session session, C2G_CreateRoomRequest request, G2C_CreateRoomResponse response, Action reply)
    {
        var rooms = session.Scene.GetComponent<GateRoomComponent>();
        var result = await rooms.Create(session, request.RequestId);
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
    }
}

/// <summary>接收客户端的入房 RPC。</summary>
public sealed class JoinRoomHandler : MessageRPC<C2G_JoinRoomRequest, G2C_JoinRoomResponse>
{
    /// <summary>读取入房请求并填写房间组件返回的回执。</summary>
    protected override async FTask Run(Session session, C2G_JoinRoomRequest request, G2C_JoinRoomResponse response, Action reply)
    {
        var rooms = session.Scene.GetComponent<GateRoomComponent>();
        var result = rooms.Join(session, request.RoomNo, request.RequestId);
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
        await FTask.CompletedTask;
    }
}

/// <summary>接收客户端的选座 RPC。</summary>
public sealed class SelectSeatHandler : MessageRPC<C2G_SelectSeatRequest, G2C_SelectSeatResponse>
{
    /// <summary>读取选座请求并填写房间组件返回的回执。</summary>
    protected override async FTask Run(Session session, C2G_SelectSeatRequest request, G2C_SelectSeatResponse response, Action reply)
    {
        var rooms = session.Scene.GetComponent<GateRoomComponent>();
        var result = rooms.SelectSeat(session, request.RoomId, request.RequestId, request.JoinOrder,
            request.ExpectedRevision, request.Seat);
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
        await FTask.CompletedTask;
    }
}

/// <summary>接收客户端的准备 RPC。</summary>
public sealed class SetReadyHandler : MessageRPC<C2G_SetReadyRequest, G2C_SetReadyResponse>
{
    /// <summary>读取准备请求并填写房间组件返回的回执。</summary>
    protected override async FTask Run(Session session, C2G_SetReadyRequest request, G2C_SetReadyResponse response, Action reply)
    {
        var rooms = session.Scene.GetComponent<GateRoomComponent>();
        var result = rooms.SetReady(session, request.RoomId, request.RequestId, request.JoinOrder,
            request.ExpectedRevision, request.Ready);
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
        await FTask.CompletedTask;
    }
}

/// <summary>接收客户端的退房 RPC。</summary>
public sealed class LeaveRoomHandler : MessageRPC<C2G_LeaveRoomRequest, G2C_LeaveRoomResponse>
{
    /// <summary>读取退房请求并填写房间组件返回的回执。</summary>
    protected override async FTask Run(Session session, C2G_LeaveRoomRequest request, G2C_LeaveRoomResponse response, Action reply)
    {
        var rooms = session.Scene.GetComponent<GateRoomComponent>();
        var result = rooms.Leave(session, request.RequestId,
            new RoomRequest(request.RoomId, request.JoinOrder, Value: request.MatchId));
        response.ErrorCode = (uint)result.Error;
        response.RoomId = result.RoomId;
        response.MatchId = result.MatchId;
        await FTask.CompletedTask;
    }
}

/// <summary>接收关闭待结算页的请求。</summary>
public sealed class CloseSettlementHandler : MessageRPC<C2G_CloseSettlementRequest, G2C_CloseSettlementResponse>
{
    /// <summary>调用房间组件清除本次结算标记，并回传当前房间视图。</summary>
    protected override async FTask Run(Session session, C2G_CloseSettlementRequest request,
        G2C_CloseSettlementResponse response, Action reply)
    {
        var rooms = session.Scene.GetComponent<GateRoomComponent>();
        var result = rooms.CloseSettlement(session, request.RoomId, request.RequestId, request.MatchId);
        response.MatchId = request.MatchId;
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
        await FTask.CompletedTask;
    }
}
