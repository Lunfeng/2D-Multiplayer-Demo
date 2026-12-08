using Fantasy;
using Fantasy.Async;
using Fantasy.Entitas.Interface;
using Fantasy.Network;
using Game.Network;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

/// <summary>登录成功时携带 Gate 投影。失败时只返回协议错误码。</summary>
public readonly record struct LoginResult(GameError Error, long PlayerId = 0, long Balance = 0,
    EntryPage EntryPage = EntryPage.Lobby, RoomView Room = null, SettlementView Settlement = null);

/// <summary>管理 Gate 的登录尝试、会话归属和账号余额投影。</summary>
public static class GateAccountComponentSystem
{
    /// <summary>认证请求来自仍存活的当前会话。完整标识和实例都要匹配，以拒绝被替换连接上的迟到请求。</summary>
    public static bool TryGetCurrent(this GateAccountComponent accounts, Session session, out SessionBinding binding)
    {
        binding = null;
        if (session.IsDisposed)
            return false;

        var tag = session.GetComponent<GateSessionTagComponent>();
        if (tag is null || tag.Stamp.PlayerId == 0 ||
            !accounts.TryGetBinding(tag.Stamp.PlayerId, out var current) ||
            current.Stamp != tag.Stamp || !ReferenceEquals(current.Session, session))
            return false;

        binding = current;
        return true;
    }

    /// <summary>按玩家读取已登记的绑定。发包或安装路由前由调用方检查连接是否仍存活。</summary>
    public static bool TryGetBinding(this GateAccountComponent accounts, long playerId, out SessionBinding binding)
    {
        binding = null;
        return accounts is not null && accounts.Current.TryGetValue(playerId, out binding);
    }

    /// <summary>登录和结算共享同一把玩家锁，锁随 Gate 组件存活。</summary>
    public static SemaphoreSlim GetBalanceLock(this GateAccountComponent accounts, long playerId)
        => accounts.BalanceLocks.GetOrAdd(playerId, static _ => new SemaphoreSlim(1, 1));

    /// <summary>清除精确匹配销毁标识的绑定并撤销战斗路由。原房成员由房间系统保留，迟到销毁不能影响新会话。</summary>
    public static void OnSessionDisposed(this GateAccountComponent accounts, SessionStamp stamp)
    {
        if (!accounts.TryGetBinding(stamp.PlayerId, out var binding) || binding.Stamp != stamp)
            return;

        accounts.Current.Remove(stamp.PlayerId);
        MatchRecovery.Revoke(accounts.Scene, binding);
        if (!accounts.InFlight.ContainsKey(binding.AccountName))
            accounts.LatestBinding.Remove(binding.AccountName);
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

        var tag = session.GetOrAddComponent<GateSessionTagComponent>(false);
        if (tag.Attempt != 0)
            return new LoginResult(GameError.GateNotReady);
        if (previous == null && tag.Stamp.PlayerId != 0)
            return new LoginResult(GameError.SessionReplaced);

        var address = session.Address;
        ulong attempt = accounts.NextAttempt++;
        tag.Attempt = attempt;
        tag.PendingAccount = name;
        accounts.InFlight.TryGetValue(name, out int waiting);
        accounts.InFlight[name] = waiting + 1;

        try
        {
            var database = persistence.Database;
            long playerId = previous?.Stamp.PlayerId ?? await database.FindOrCreateAccount(name);
            var balanceLock = accounts.GetBalanceLock(playerId);
            await balanceLock.WaitAsync();
            try
            {
                long balance = await database.ReadBalance(playerId);
                // 读库期间，可能已有较新的登录尝试完成绑定。
                if (scene.IsDisposed || session.IsDisposed || session.Address != address || tag.Attempt != attempt ||
                    (accounts.LatestBinding.TryGetValue(name, out ulong latest) && latest > attempt))
                    return new LoginResult(GameError.SessionReplaced);

                accounts.Balances[playerId] = balance;
                if (previous != null)
                    return BuildLoginResult(accounts, previous);

                var stamp = new SessionStamp(playerId, address, accounts.NextVersion++);
                var binding = new SessionBinding { Session = session, Stamp = stamp, AccountName = name };
                accounts.TryGetBinding(playerId, out var replaced);
                accounts.Current[playerId] = binding;
                accounts.LatestBinding[name] = attempt;
                tag.Stamp = stamp;
                var result = BuildLoginResult(accounts, binding);
                if (replaced != null && !replaced.Session.IsDisposed)
                {
                    MatchRecovery.Revoke(scene, replaced);
                    replaced.Session.Send(new G2C_SessionReplaced { Reason = (uint)GameError.SessionReplaced });
                    CloseReplaced(replaced).Coroutine();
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
            if (!tag.IsDisposed && tag.Attempt == attempt)
            {
                tag.Attempt = 0;
                tag.PendingAccount = null;
            }
            if (accounts.InFlight.TryGetValue(name, out int count))
            {
                if (count > 1)
                    accounts.InFlight[name] = count - 1;
                else
                {
                    accounts.InFlight.Remove(name);
                    // 只有同名在途尝试和当前绑定均已消失，才可丢弃已提交尝试的顺序记录。
                    if (!accounts.Current.Values.Any(entry => entry.AccountName == name))
                        accounts.LatestBinding.Remove(name);
                }
            }
        }
    }

    /// <summary>读取房间与对局当前投影。复制待结算视图，使协议响应可独立回收而不影响已保存的视图。</summary>
    private static LoginResult BuildLoginResult(GateAccountComponent accounts, SessionBinding binding)
    {
        long id = binding.Stamp.PlayerId;
        var balance = accounts.Balances[id];
        var rooms = accounts.Scene.GetComponent<GateRoomComponent>();
        if (!rooms.Memberships.TryGetValue(id, out var membership) ||
            !rooms.Rooms.TryGetValue(membership.RoomId, out var room))
            return new LoginResult(GameError.None, id, balance);

        var roomView = GateRoomComponentSystem.View(room);
        long pending = room.Members[id].PendingSettlementMatchId;
        var matches = accounts.Scene.GetComponent<GateMatchesComponent>();
        if (pending != 0 && matches.Matches.TryGetValue(pending, out var match) &&
            match.SettlementViews.TryGetValue(id, out var settlement))
            return new LoginResult(GameError.None, id, balance, EntryPage.Settlement, roomView, settlement.DeepCopy());

        return new LoginResult(GameError.None, id, balance, EntryPage.Room, roomView);
    }

    /// <summary>延迟关闭旧连接，让顶号通知有机会送达。等待后核对地址，避免关闭已回收的会话。</summary>
    private static async FTask CloseReplaced(SessionBinding binding)
    {
        var session = binding.Session;
        await session.Scene.TimerComponent.Net.WaitAsync(160);
        if (!session.IsDisposed && session.Address == binding.Stamp.Address)
            session.Dispose();
    }
}

/// <summary>会话标签销毁时把清理交给 Gate 账号组件。</summary>
public sealed class GateSessionTagDestroySystem : DestroySystem<GateSessionTagComponent>
{
    /// <summary>清空标签前捕获完整会话标识，供账号组件核对登记并撤销对应版本的路由。</summary>
    protected override void Destroy(GateSessionTagComponent tag)
    {
        var stamp = tag.Stamp;
        var accounts = tag.Scene?.GetComponent<GateAccountComponent>();
        accounts.OnSessionDisposed(stamp);
        tag.Stamp = default;
        tag.Attempt = 0;
        tag.PendingAccount = null;
    }
}
