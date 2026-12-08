using Fantasy.Entitas;
using Fantasy.Network;
using Game.Network;

namespace Game.Server.Gate;

/// <summary>玩家、Fantasy 会话地址及 Gate 签发的版本构成连接身份，用于认证和精确清理。</summary>
public readonly record struct SessionStamp(long PlayerId, long Address, ulong Version);
/// <summary>Gate 的反向成员索引，房间 ID 与入房序号共同标识一次入房。</summary>
public readonly record struct RoomMembership(long RoomId, uint JoinOrder);
/// <summary>房间回执索引，按玩家、操作类型和客户端请求号隔离幂等范围。</summary>
public readonly record struct RoomRequestKey(long PlayerId, RoomOperation Operation, ulong RequestId);
/// <summary>房间请求的规范参数，用于重试时检查同一请求号是否换参。Value 按操作保存房号、座位、准备位或对局 ID。</summary>
public readonly record struct RoomRequest(long RoomId = 0, uint JoinOrder = 0, ulong Revision = 0, long Value = 0);
/// <summary>保存房间操作的原始参数、结果与提交时的房间上下文，供后续幂等重放。</summary>
public readonly record struct RoomReceipt(RoomRequest Request, GameError Error, long RoomId, uint JoinOrder, long MatchId, ulong Revision);
/// <summary>房间操作类型，用作回执键的一部分。</summary>
public enum RoomOperation : byte { Create, Join, SelectSeat, SetReady, Leave, Start, CloseSettlement }

/// <summary>Gate 登记的当前会话及其战斗输入路由，随当前连接身份替换。</summary>
public sealed class SessionBinding
{
    public required Session Session;
    public required SessionStamp Stamp;
    public required GatePlayer Player { private get; init; }
    public string AccountName => Player.AccountName;
    public long RoutedMatchId;
    public long InputAddress;
}

/// <summary>玩家在 Gate 内的余额与会话状态，断线后继续用于结算和重登。</summary>
public sealed class GatePlayer(long playerId)
{
    public long PlayerId { get; } = playerId;
    public string AccountName { get; private set; }
    public long Balance { get; set; }
    public SemaphoreSlim BalanceLock { get; } = new(1, 1);
    public SessionBinding CurrentBinding { get; private set; }

    public SessionBinding AttachSession(Session session, SessionStamp stamp, string accountName)
    {
        var replaced = CurrentBinding;
        AccountName = accountName;
        CurrentBinding = new SessionBinding { Session = session, Stamp = stamp, Player = this };
        return replaced;
    }

    public bool TryDetachSession(SessionStamp stamp, out SessionBinding detached)
    {
        if (CurrentBinding is not { } current || current.Stamp != stamp)
        {
            detached = null;
            return false;
        }

        detached = current;
        CurrentBinding = null;
        return true;
    }
}

/// <summary>挂在连接上，保存登录尝试和已提交绑定的标识，销毁时交给 Gate 账号组件核对。</summary>
public sealed class GateSessionTagComponent : Entity
{
    public SessionStamp Stamp;
    public ulong Attempt;
    public string PendingAccount;
}

/// <summary>Gate Scene 的账号和会话状态，同一场景负责登记、撤销及余额投影。</summary>
public sealed class GateAccountComponent : Entity
{
    /// <summary>签发的会话版本从 1 开始，0 表示未绑定。</summary>
    public ulong NextVersion = 1;
    /// <summary>在查库前分配登录尝试序号。较早返回的请求不能覆盖已提交的更高序号。</summary>
    public ulong NextAttempt = 1;
    /// <summary>账号与结算存储初始化成功后置为真，启动期间用它拒绝登录。</summary>
    public bool Ready;
    private readonly Dictionary<long, GatePlayer> _players = new();
    /// <summary>同名账号最近一次已提交的尝试，保留到该账号无在途请求和当前绑定为止。</summary>
    public readonly Dictionary<string, ulong> LatestBinding = new(StringComparer.Ordinal);
    public readonly Dictionary<string, int> InFlight = new(StringComparer.Ordinal);

    public bool TryGetPlayer(long playerId, out GatePlayer player)
        => _players.TryGetValue(playerId, out player);

    public GatePlayer GetOrCreatePlayer(long playerId)
    {
        if (!_players.TryGetValue(playerId, out var player))
        {
            player = new GatePlayer(playerId);
            _players.Add(playerId, player);
        }

        return player;
    }

    public bool HasCurrentBinding(string accountName)
        => _players.Values.Any(player => player.CurrentBinding != null && player.AccountName == accountName);
}

/// <summary>Gate Root 的房间、成员与回执索引，统一由房间组件系统提交。</summary>
public sealed class GateRoomComponent : Entity
{
    public int NextRoomNo = 100001;
    public readonly Dictionary<long, Room> Rooms = new();
    public readonly Dictionary<int, long> RoomNumbers = new();
    public readonly Dictionary<long, RoomMembership> Memberships = new();
    public readonly Dictionary<RoomRequestKey, RoomReceipt> Receipts = new();
}

/// <summary>房间组件管理的一间房，含座位、成员、房主、阶段、活动局和递增版本。</summary>
public sealed class Room
{
    public required long Id;
    public required int Number;
    public long Host;
    /// <summary>每次房间状态提交递增一次，用于条件更新和客户端过滤旧视图。</summary>
    public ulong Revision;
    public long ActiveMatchId;
    public RoomPhase Phase = RoomPhase.Waiting;
    /// <summary>同一房间中每次实际入房递增，离房重进会获得不同身份。</summary>
    public uint NextJoinOrder = 1;
    public readonly long[] Seats = new long[6];
    public readonly Dictionary<long, RoomMember> Members = new();
}

/// <summary>从入房到退房的一次成员状态，保存座位、准备位和待结算局。</summary>
public sealed class RoomMember
{
    public required long PlayerId;
    public required string AccountName;
    public required uint JoinOrder;
    /// <summary>-1 表示观众席，0 至 5 表示可参赛座位。</summary>
    public int Seat = -1;
    public bool Ready;
    /// <summary>为 0 时无需确认结算，否则记录此成员尚未关闭的对局。</summary>
    public long PendingSettlementMatchId;
}
