using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

/// <summary>接收客户端的建房 RPC。</summary>
public sealed class CreateRoomHandler : MessageRPC<C2G_CreateRoomRequest, G2C_CreateRoomResponse>
{
    /// <summary>读取建房请求并填写房间组件返回的回执。</summary>
    protected override async FTask Run(Session session, C2G_CreateRoomRequest request, G2C_CreateRoomResponse response, Action reply)
    {
        var rooms = session.Scene.GetComponent<GateRoomComponent>();
        var result = await rooms.Create(session);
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
        var result = rooms.Join(session, request.RoomNo);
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
        var result = rooms.SelectSeat(session, request.RoomId, request.Seat);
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
        var result = rooms.SetReady(session, request.RoomId, request.Ready);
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
        var error = rooms.Leave(session, request.RoomId, out long matchId);
        response.ErrorCode = (uint)error;
        if (error == GameError.None)
        {
            response.RoomId = request.RoomId;
            response.MatchId = matchId;
        }
        await FTask.CompletedTask;
    }
}
