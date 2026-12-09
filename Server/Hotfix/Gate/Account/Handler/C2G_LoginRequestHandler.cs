using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate.Account.Handler;

/// <summary>处理客户端登录 RPC，将账号组件的结果映射到协议响应。</summary>
public sealed class C2G_LoginRequestHandler : MessageRPC<C2G_LoginRequest, G2C_LoginResponse>
{
    /// <summary>从 Gate Scene 取得账号组件。登录成功时填写账号、余额和入口视图。</summary>
    protected override async FTask Run(Session session, C2G_LoginRequest request, G2C_LoginResponse response, Action reply)
    {
        var accounts = session.Scene.GetComponent<GateAccountComponent>();
        var result = await accounts.LoginAsync(session, request.AccountName);
        response.ErrorCode = (uint)result.Error;
        if (result.Error != GameError.None)
            return;

        response.PlayerId = result.PlayerId;
        response.Balance = result.Balance;
        response.EntryPage = (uint)result.EntryPage;
        response.Room = result.Room;
        response.Settlement = result.Settlement;
    }
}
