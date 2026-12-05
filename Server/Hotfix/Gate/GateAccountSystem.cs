using Fantasy;
using Fantasy.Async;
using Fantasy.Entitas.Interface;
using Fantasy.Network;
using Game.Network;
using Game.Server.Gate;
using MongoDB.Driver;

namespace Game.Server.Hotfix.Gate;

public static class GateAccountSystem
{
    public static bool TryCurrent(Session session, out SessionBinding binding)
    {
        binding = null;
        if (session.IsDisposed)
            return false;
        var tag = session.GetComponent<GateSessionTagComponent>();
        var accounts = session.Scene.GetComponent<GateAccountComponent>();
        return tag is not null && tag.Stamp.PlayerId != 0 && accounts is not null &&
            accounts.Current.TryGetValue(tag.Stamp.PlayerId, out binding) &&
            binding.Stamp == tag.Stamp && ReferenceEquals(binding.Session, session);
    }

    public static async FTask<GameError> Login(Session session, string requestedName, G2C_LoginResponse response)
    {
        var scene = session.Scene;
        var accounts = scene.GetComponent<GateAccountComponent>();
        var rooms = scene.GetComponent<GateRoomComponent>();
        var persistence = scene.GetComponent<GatePersistence>();
        if (accounts is null || !accounts.Ready)
            return GameError.GateNotReady;
        var name = requestedName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 32 || name.Any(char.IsControl))
            return GameError.InvalidAccount;
        if (TryCurrent(session, out var previous))
        {
            if (!StringComparer.Ordinal.Equals(name, previous.AccountName))
                return GameError.RequestConflict;
            FillLogin(rooms, accounts, previous, response);
            return GameError.None;
        }

        var tag = session.GetOrAddComponent<GateSessionTagComponent>(false);
        if (tag.Attempt != 0)
            return GameError.GateNotReady;
        if (tag.Stamp.PlayerId != 0)
            return GameError.SessionReplaced;

        var address = session.Address;
        ulong attempt = accounts.NextAttempt++;
        tag.Attempt = attempt;
        tag.PendingAccount = name;
        accounts.InFlight.TryGetValue(name, out int waiting);
        accounts.InFlight[name] = waiting + 1;

        try
        {
            var document = await persistence.Store.FindOrCreate(name);
            // 数据库返回时重新检查连接和登录尝试。较早的请求可能在较新的请求绑定成功后才返回。
            if (scene.IsDisposed || session.IsDisposed || session.Address != address || tag.Attempt != attempt ||
                (accounts.LatestBinding.TryGetValue(name, out ulong latest) && latest > attempt))
                return GameError.SessionReplaced;

            var stamp = new SessionStamp(document.PlayerId, address, accounts.NextVersion++);
            var binding = new SessionBinding { Session = session, Stamp = stamp, AccountName = name };
            accounts.Current.TryGetValue(document.PlayerId, out var replaced);
            // 先登记新会话，再撤销旧会话。旧会话延迟销毁时会按会话标识重新检查。
            accounts.Current[document.PlayerId] = binding;
            accounts.LatestBinding[name] = attempt;
            tag.Stamp = stamp;
            // 结算可能在查库期间更新余额，按版本保留较新的账面值。
            if (!accounts.Balances.TryGetValue(document.PlayerId, out var balance) || document.BalanceVersion > balance.Version)
                accounts.Balances[document.PlayerId] = new AccountBalance(document.Balance, document.BalanceVersion);
            FillLogin(rooms, accounts, binding, response);
            if (replaced != null && !replaced.Session.IsDisposed)
            {
                MatchRecovery.Revoke(scene, replaced);
                replaced.Session.Send(new G2C_SessionReplaced { Reason = (uint)GameError.SessionReplaced });
                CloseReplaced(replaced).Coroutine();
            }
            return GameError.None;
        }
        catch (Exception error) when (error is MongoException or TimeoutException)
        {
            Log.Error(error);
            return GameError.DatabaseUnavailable;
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
                    if (!accounts.Current.Values.Any(entry => entry.AccountName == name))
                        accounts.LatestBinding.Remove(name);
                }
            }
        }
    }

    private static void FillLogin(GateRoomComponent rooms, GateAccountComponent accounts,
        SessionBinding binding, G2C_LoginResponse response)
    {
        long id = binding.Stamp.PlayerId;
        var balance = accounts.Balances[id];
        response.PlayerId = id;
        response.Balance = balance.Coins;
        response.BalanceVersion = balance.Version;
        response.EntryPage = (uint)EntryPage.Lobby;
        if (rooms.Memberships.TryGetValue(id, out var member) && rooms.Rooms.TryGetValue(member.RoomId, out var room))
        {
            response.Room = RoomSystem.View(room);
            response.EntryPage = (uint)EntryPage.Room;
            long pending = room.Members[id].PendingSettlementMatchId;
            if (pending != 0 && binding.Session.Scene.GetComponent<GateMatchesComponent>().Matches.TryGetValue(pending, out var match) &&
                match.SettlementViews.TryGetValue(id, out var settlement))
            {
                response.EntryPage = (uint)EntryPage.Settlement;
                response.Settlement = settlement.DeepCopy();
            }
        }
    }

    private static async FTask CloseReplaced(SessionBinding binding)
    {
        var session = binding.Session;
        await session.Scene.TimerComponent.Net.WaitAsync(160);
        if (!session.IsDisposed && session.Address == binding.Stamp.Address)
            session.Dispose();
    }
}

public sealed class GateSessionTagDestroySystem : DestroySystem<GateSessionTagComponent>
{
    protected override void Destroy(GateSessionTagComponent tag)
    {
        var accounts = tag.Scene?.GetComponent<GateAccountComponent>();
        // 销毁回调只移除这个 Session 对应的绑定。掉线保留房间成员和座位，原账号可重新登录。
        var stamp = tag.Stamp;
        if (accounts != null && accounts.Current.TryGetValue(stamp.PlayerId, out var binding) && binding.Stamp == stamp)
        {
            accounts.Current.Remove(stamp.PlayerId);
            MatchRecovery.Revoke(tag.Scene, binding);
            if (!accounts.InFlight.ContainsKey(binding.AccountName))
                accounts.LatestBinding.Remove(binding.AccountName);
        }
        tag.Stamp = default;
        tag.Attempt = 0;
        tag.PendingAccount = null;
    }
}
