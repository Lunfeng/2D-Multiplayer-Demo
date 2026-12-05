using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

public sealed class LoginHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        response.ErrorCode = (uint)await GateAccountSystem.Login(session, request.AccountName, response);
    }
}

public sealed class CreateRoomHandler : MessageRPC<C2G_CreateRoomRequest, G2C_CreateRoomResponse>
{
    protected override async FTask Run(Session session, C2G_CreateRoomRequest request, G2C_CreateRoomResponse response, Action reply)
    {
        var result = await RoomSystem.Create(session, request.RequestId);
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
    }
}

public sealed class JoinRoomHandler : MessageRPC<C2G_JoinRoomRequest, G2C_JoinRoomResponse>
{
    protected override async FTask Run(Session session, C2G_JoinRoomRequest request, G2C_JoinRoomResponse response, Action reply)
    {
        var result = RoomSystem.Join(session, request.RoomNo, request.RequestId);
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
        await FTask.CompletedTask;
    }
}

public sealed class SelectSeatHandler : MessageRPC<C2G_SelectSeatRequest, G2C_SelectSeatResponse>
{
    protected override async FTask Run(Session session, C2G_SelectSeatRequest request, G2C_SelectSeatResponse response, Action reply)
    {
        var result = RoomSystem.Update(session, RoomOperation.SelectSeat, request.RequestId,
            new RoomRequest(request.RoomId, request.JoinOrder, request.ExpectedRevision, request.Seat));
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
        await FTask.CompletedTask;
    }
}

public sealed class SetReadyHandler : MessageRPC<C2G_SetReadyRequest, G2C_SetReadyResponse>
{
    protected override async FTask Run(Session session, C2G_SetReadyRequest request, G2C_SetReadyResponse response, Action reply)
    {
        var result = RoomSystem.Update(session, RoomOperation.SetReady, request.RequestId,
            new RoomRequest(request.RoomId, request.JoinOrder, request.ExpectedRevision, request.Ready ? 1 : 0));
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
        await FTask.CompletedTask;
    }
}

public sealed class LeaveRoomHandler : MessageRPC<C2G_LeaveRoomRequest, G2C_LeaveRoomResponse>
{
    protected override async FTask Run(Session session, C2G_LeaveRoomRequest request, G2C_LeaveRoomResponse response, Action reply)
    {
        var result = RoomSystem.Leave(session, request.RequestId,
            new RoomRequest(request.RoomId, request.JoinOrder, Value: request.MatchId));
        response.ErrorCode = (uint)result.Error;
        response.RoomId = result.RoomId;
        response.MatchId = result.MatchId;
        await FTask.CompletedTask;
    }
}
