using Fantasy;
using Fantasy.Async;
using Fantasy.Entitas.Interface;
using Fantasy.Network;
using Game.Network;
using Game.Server.Gate;
using Game.Server.Hotfix.Gate.Database;

namespace Game.Server.Hotfix.Gate;

/// <summary>登录成功时携带 Gate 投影。失败时只返回协议错误码。</summary>
public readonly record struct LoginResult(GameError Error, long PlayerId = 0, long Balance = 0,
    EntryPage EntryPage = EntryPage.Lobby, RoomView Room = null, SettlementView Settlement = null);

/// <summary>管理 Gate 的登录尝试、会话归属和账号余额投影。</summary>
public static class GateAccountComponentSystem
{
    /// <summary>认证请求来自仍存活的当前会话。完整标识和实例都要匹配，以拒绝被替换连接上的迟到请求。</summary>
    public static bool TryGetCurrent(this GateAccountComponent accounts, Session session, out GatePlayer player)
    {
        player = null;
        if (accounts is null || session.IsDisposed)
            return false;

        var sessionPlayer = session.GetComponent<GateSessionPlayerComponent>();
        if (sessionPlayer?.Player is not { } current || current.SessionVersion != sessionPlayer.SessionVersion ||
            current.SessionAddress != session.Address || !ReferenceEquals(current.Session, session))
            return false;

        player = current;
        return true;
    }

    /// <summary>按玩家读取已登记的绑定。发包或安装路由前由调用方检查连接是否仍存活。</summary>
    public static bool TryGetOnlinePlayer(this GateAccountComponent accounts, long playerId, out GatePlayer player)
    {
        player = null;
        if (accounts is null || !accounts.TryGetPlayer(playerId, out var current) || current.Session == null)
            return false;

        player = current;
        return true;
    }

    /// <summary>清除精确匹配销毁标识的绑定并撤销战斗路由。原房成员由房间系统保留，迟到销毁不能影响新会话。</summary>
    public static void OnSessionDisposed(this GateAccountComponent accounts, GatePlayer player, ulong version)
    {
        if (accounts is null || player?.Session is not { } session || player.SessionVersion != version)
            return;

        long sessionAddress = player.SessionAddress;
        long routedMatchId = player.RoutedMatchId;
        player.ResetSession();
        accounts.Scene.GetComponent<MatchComponent>()?.RevokeSession(session, player.PlayerId, sessionAddress, routedMatchId);
    }

    /// <summary>查建账号并登记当前会话。数据库等待前登记尝试，返回后按尝试顺序和会话身份复核，再读取入口视图。</summary>
    public static async FTask<LoginResult> LoginAsync(this GateAccountComponent accounts, Session session, string accountName)
    {
        if (accounts is null || !accounts.Ready)
            return new LoginResult(GameError.GateNotReady);

        var scene = session.Scene;
        var persistence = scene.GetComponent<GatePersistenceComponent>();
        var name = accountName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 32 || name.Any(char.IsControl))
            return new LoginResult(GameError.InvalidAccount);
        accounts.TryGetCurrent(session, out var previous);
        if (previous != null && !StringComparer.Ordinal.Equals(name, previous.AccountName))
            return new LoginResult(GameError.RequestConflict);

        var sessionPlayer = session.GetOrAddComponent<GateSessionPlayerComponent>(false);
        if (sessionPlayer.Attempt != 0)
            return new LoginResult(GameError.GateNotReady);
        if (previous == null && sessionPlayer.Player != null)
            return new LoginResult(GameError.SessionReplaced);

        var address = session.Address;
        ulong attempt = accounts.NextAttempt++;
        sessionPlayer.Attempt = attempt;

        try
        {
            var database = persistence.Database;
            long playerId = previous?.PlayerId ?? await database.FindOrCreateAccount(name);
            var player = accounts.GetOrCreatePlayer(playerId);
            var balanceLock = player.BalanceLock;
            await balanceLock.WaitAsync();
            try
            {
                long balance = await database.ReadBalance(playerId);
                // 读库期间，可能已有较新的登录尝试完成绑定。
                if (scene.IsDisposed || session.IsDisposed || session.Address != address || sessionPlayer.Attempt != attempt ||
                    attempt < player.LastBoundAttempt)
                    return new LoginResult(GameError.SessionReplaced);

                player.Balance = balance;
                if (previous != null)
                    return BuildLoginResult(accounts, player);

                var replaced = player.Session;
                long replacedAddress = player.SessionAddress;
                long replacedMatchId = player.RoutedMatchId;

                ulong version = accounts.NextVersion++;
                player.AttachSession(session, address, version, name, attempt);
                sessionPlayer.Player = player;
                sessionPlayer.SessionVersion = version;
                var result = BuildLoginResult(accounts, player);
                if (replaced != null && !replaced.IsDisposed)
                {
                    scene.GetComponent<MatchComponent>()?.RevokeSession(replaced, playerId, replacedAddress, replacedMatchId);
                    replaced.Send(new G2C_SessionReplaced { Reason = (uint)GameError.SessionReplaced });
                    CloseReplaced(replaced, replacedAddress).Coroutine();
                }
                return result;
            }
            finally
            {
                balanceLock.Release();
            }
        }
        catch (GateDatabaseException error)
        {
            Log.Error(error);
            return new LoginResult(GameError.DatabaseUnavailable);
        }
        finally
        {
            if (!sessionPlayer.IsDisposed && sessionPlayer.Attempt == attempt)
                sessionPlayer.Attempt = 0;
        }
    }

    /// <summary>读取房间与对局当前投影。复制待结算视图，使协议响应可独立回收而不影响已保存的视图。</summary>
    private static LoginResult BuildLoginResult(GateAccountComponent accounts, GatePlayer player)
    {
        long id = player.PlayerId;
        long balance = player.Balance;
        var rooms = accounts.Scene.GetComponent<GateRoomComponent>();
        if (!rooms.TryGetMember(id, out var room, out var member))
            return new LoginResult(GameError.None, id, balance);

        var roomView = GateRoomComponentSystem.View(room);
        long pending = member.PendingSettlementMatchId;
        var matches = accounts.Scene.GetComponent<MatchComponent>();
        if (matches != null && matches.TryGetSettlement(pending, id, out var settlement))
            return new LoginResult(GameError.None, id, balance, EntryPage.Settlement, roomView, settlement);

        return new LoginResult(GameError.None, id, balance, EntryPage.Room, roomView);
    }

    /// <summary>延迟关闭旧连接，让顶号通知有机会送达。等待后核对地址，避免关闭已回收的会话。</summary>
    private static async FTask CloseReplaced(Session session, long address)
    {
        await session.Scene.TimerComponent.Net.WaitAsync(160);
        if (!session.IsDisposed && session.Address == address)
            session.Dispose();
    }
}

/// <summary>会话标签销毁时把清理交给 Gate 账号组件。</summary>
public sealed class GateSessionPlayerDestroySystem : DestroySystem<GateSessionPlayerComponent>
{
    /// <summary>用标签保存的版本定位旧连接，匹配当前版本时才撤销路由。</summary>
    protected override void Destroy(GateSessionPlayerComponent tag)
    {
        var accounts = tag.Scene?.GetComponent<GateAccountComponent>();
        accounts.OnSessionDisposed(tag.Player, tag.SessionVersion);
        tag.Player = null;
        tag.SessionVersion = 0;
        tag.Attempt = 0;
    }
}
