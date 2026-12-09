using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Game.Network;
using Game.Server.Gate;
using Game.Server.Hotfix.Gate.Database;

namespace Game.Server.Hotfix.Gate;

/// <summary>返回房间操作的业务错误码及可用的房间快照。</summary>
public readonly record struct RoomResult(GameError Error, RoomView View = null);

public static class GateRoomComponentSystem
{
    // 按双方交替的顺序分配空座，前两名玩家默认分在两队。
    private static readonly int[] AutoSeatOrder = [0, 3, 1, 4, 2, 5];

    /// <summary>为当前登录玩家分配房间 ID，等待返回后重新核对会话与成员关系，再创建房间。</summary>
    public static async FTask<RoomResult> Create(this GateRoomComponent rooms, Session session)
    {
        var scene = session.Scene;
        var accounts = scene?.GetComponent<GateAccountComponent>();
        if (!accounts.TryGetCurrent(session, out var player))
            return new RoomResult(GameError.NotAuthenticated);
        if (rooms.RoomIdByPlayer.ContainsKey(player.PlayerId))
            return new RoomResult(GameError.AlreadyInRoom);

        ulong version = player.SessionVersion;
        long id;
        try
        {
            id = await scene.GetComponent<GatePersistenceComponent>().Database.NextId("roomId");
        }
        catch (GateDatabaseException)
        {
            return new RoomResult(GameError.DatabaseUnavailable);
        }

        if (!accounts.TryGetCurrent(session, out player) || player.SessionVersion != version)
            return new RoomResult(GameError.SessionReplaced);
        if (rooms.RoomIdByPlayer.ContainsKey(player.PlayerId))
            return new RoomResult(GameError.AlreadyInRoom);

        var room = new Room { Id = id, Number = rooms.NextRoomNo++, Host = player.PlayerId };
        rooms.Rooms.Add(room.Id, room);
        rooms.RoomNumbers.Add(room.Number, room.Id);
        rooms.AddMember(room, player);
        rooms.Commit(room);
        return new RoomResult(GameError.None, View(room));
    }

    /// <summary>按展示房号加入等待中的房间，重复加入当前房间时返回现有视图。</summary>
    public static RoomResult Join(this GateRoomComponent rooms, Session session, int roomNo)
    {
        if (!rooms.Accounts().TryGetCurrent(session, out var player))
            return new RoomResult(GameError.NotAuthenticated);
        if (!rooms.RoomNumbers.TryGetValue(roomNo, out long id) || !rooms.Rooms.TryGetValue(id, out var room))
            return new RoomResult(GameError.RoomNotFound);
        if (rooms.RoomIdByPlayer.TryGetValue(player.PlayerId, out long current))
            return current == id ? new RoomResult(GameError.None, View(room)) : new RoomResult(GameError.AlreadyInRoom);
        if (room.Phase != RoomPhase.Waiting)
            return new RoomResult(GameError.RoomUnavailable);
        if (room.Members.Count >= Room.SeatCount)
            return new RoomResult(GameError.RoomFull);

        rooms.AddMember(room, player);
        rooms.Commit(room);
        return new RoomResult(GameError.None, View(room));
    }

    /// <summary>在等待阶段为成员更换到合法空座，并清除原准备状态。</summary>
    public static RoomResult SelectSeat(this GateRoomComponent rooms, Session session, long roomId, int seat)
    {
        var error = rooms.FindMember(session, roomId, out _, out var room, out var member);
        if (error != GameError.None)
            return new RoomResult(error);
        if (room.Phase != RoomPhase.Waiting)
            return new RoomResult(GameError.RoomUnavailable, View(room));
        if (seat < 0 || seat >= Room.SeatCount)
            return new RoomResult(GameError.InvalidSeat, View(room));
        if (member.Seat == seat)
            return new RoomResult(GameError.None, View(room));
        if (room.SeatOwner(seat) != 0)
            return new RoomResult(GameError.SeatOccupied, View(room));

        member.Seat = seat;
        member.Ready = false;
        rooms.Commit(room);
        return new RoomResult(GameError.None, View(room));
    }

    /// <summary>更新已落座且无待结算记录的普通成员的准备状态。</summary>
    public static RoomResult SetReady(this GateRoomComponent rooms, Session session, long roomId, bool ready)
    {
        var error = rooms.FindMember(session, roomId, out _, out var room, out var member);
        if (error != GameError.None)
            return new RoomResult(error);
        if (room.Phase != RoomPhase.Waiting)
            return new RoomResult(GameError.RoomUnavailable, View(room));
        if (room.Host == member.PlayerId)
            return new RoomResult(GameError.InvalidRequest, View(room));
        if (member.Seat < 0)
            return new RoomResult(GameError.NotSeated, View(room));
        if (member.PendingSettlementMatchId != 0)
            return new RoomResult(GameError.SettlementPending, View(room));
        if (member.Ready != ready)
        {
            member.Ready = ready;
            rooms.Commit(room);
        }
        return new RoomResult(GameError.None, View(room));
    }

    /// <summary>核对待关闭的对局编号，清除成员的待结算标记并提交房间更新。</summary>
    public static RoomResult CloseSettlement(this GateRoomComponent rooms, Session session, long roomId, long matchId)
    {
        var error = rooms.FindMember(session, roomId, out _, out var room, out var member);
        if (error != GameError.None)
            return new RoomResult(error);
        if (matchId <= 0 || member.PendingSettlementMatchId != matchId)
            return new RoomResult(GameError.RoomContextChanged, View(room));

        member.PendingSettlementMatchId = 0;
        rooms.Commit(room);
        return new RoomResult(GameError.None, View(room));
    }

    /// <summary>移除房间成员，按需交接房主或回收空房，并通知对局编排处理退场。</summary>
    public static GameError Leave(this GateRoomComponent rooms, Session session, long roomId, out long matchId)
    {
        matchId = 0;
        var error = rooms.FindMember(session, roomId, out var player, out var room, out var member);
        if (error != GameError.None)
            return error;

        matchId = room.ActiveMatchId;
        room.Members.Remove(member);
        rooms.RoomIdByPlayer.Remove(player.PlayerId);
        if (room.Members.Count == 0)
        {
            rooms.Rooms.Remove(room.Id);
            rooms.RoomNumbers.Remove(room.Number);
        }
        else
        {
            if (room.Host == player.PlayerId)
                room.Host = NextHost(room, member.Seat);
            rooms.Commit(room);
        }

        rooms.Scene.GetComponent<MatchComponent>()?.LeaveMatch(player, matchId);
        return GameError.None;
    }

    /// <summary>校验会话和请求中的房间 ID，取得当前玩家及其成员记录。</summary>
    private static GameError FindMember(this GateRoomComponent rooms, Session session, long roomId,
        out GatePlayer player, out Room room, out RoomMember member)
    {
        room = null;
        member = null;
        if (!rooms.Accounts().TryGetCurrent(session, out player))
            return GameError.NotAuthenticated;
        return rooms.TryMember(player.PlayerId, roomId, out room, out member)
            ? GameError.None : GameError.RoomContextChanged;
    }

    /// <summary>按玩家反查当前房间，并取得该玩家在房内的成员记录。</summary>
    public static bool TryGetMember(this GateRoomComponent rooms, long playerId, out Room room, out RoomMember member)
    {
        member = null;
        room = null;
        return rooms.RoomIdByPlayer.TryGetValue(playerId, out long roomId) &&
               rooms.Rooms.TryGetValue(roomId, out room) && (member = room.FindMember(playerId)) != null;
    }

    /// <summary>读取玩家当前成员关系，并核对它是否仍属于请求指定的房间。</summary>
    public static bool TryMember(this GateRoomComponent rooms, long playerId, long roomId, out Room room, out RoomMember member)
        => rooms.TryGetMember(playerId, out room, out member) && room.Id == roomId;

    /// <summary>从房间组件所属的 Gate 场景取得账号组件。</summary>
    private static GateAccountComponent Accounts(this GateRoomComponent rooms)
        => rooms.Scene.GetComponent<GateAccountComponent>();

    /// <summary>依照原错误码优先级核对房主、阶段、版本、待结算状态及参赛准备。</summary>
    public static GameError CanStartMatch(this GateRoomComponent rooms, long player, long id, ulong revision, out Room room)
    {
        if (!rooms.Rooms.TryGetValue(id, out room) || room.FindMember(player) == null)
            return GameError.RoomContextChanged;
        if (room.Host != player)
            return GameError.NotRoomHost;
        if (room.Phase != RoomPhase.Waiting)
            return GameError.RoomUnavailable;
        if (room.Revision != revision)
            return GameError.StaleRoomRevision;
        if (room.Members.Any(member => member.PendingSettlementMatchId != 0))
            return GameError.SettlementPending;
        if (!room.Members.Any(member => member.Seat is >= 0 and < 3) || !room.Members.Any(member => member.Seat >= 3) ||
            room.Members.Any(member => member.Seat < 0 || member.PlayerId != player && !member.Ready))
            return GameError.StartConditions;
        return GameError.None;
    }

    /// <summary>提交开局中的对局身份和阶段。调用者在同一段 Gate 执行中先登记对局索引。</summary>
    public static void BeginMatch(this GateRoomComponent rooms, Room room, GateMatch match)
    {
        room.ActiveMatchId = match.Id;
        room.Phase = RoomPhase.Starting;
        rooms.Commit(room);
        match.Revision = room.Revision;
    }

    /// <summary>将房间阶段设为活动。</summary>
    public static void ConfirmMatchStarted(this GateRoomComponent rooms, GateMatch match)
    {
        if (!rooms.Rooms.TryGetValue(match.RoomId, out var room))
            return;

        room.Phase = RoomPhase.InMatch;
        rooms.Commit(room);
        match.Revision = room.Revision;
    }

    /// <summary>撤回房间开局。</summary>
    public static void RollbackMatchStart(this GateRoomComponent rooms, GateMatch match)
    {
        if (!rooms.Rooms.TryGetValue(match.RoomId, out var room))
            return;

        room.ActiveMatchId = 0;
        room.Phase = RoomPhase.Waiting;
        rooms.Commit(room);
        match.Revision = room.Revision;
    }

    /// <summary>给仍在原房的参赛成员登记待展示结算，由结算服务发送通知。</summary>
    public static bool TryApplyMatchSettlement(this GateRoomComponent rooms, GateMatch match, out Room room)
    {
        if (!rooms.Rooms.TryGetValue(match.RoomId, out room))
            return false;

        room.ActiveMatchId = 0;
        room.Phase = RoomPhase.Waiting;
        // 活动局期间禁止入房，名单和主动退场记录即可判断本局结算资格。
        foreach (var member in room.Members)
        {
            member.Ready = false;
            if (!match.LeftPlayers.Contains(member.PlayerId) && match.Roster.Any(seat => seat.PlayerId == member.PlayerId))
                member.PendingSettlementMatchId = match.Id;
        }
        room.Revision++;
        return true;
    }

    /// <summary>提交一份房间版本并广播完整视图，调用前应完成本次房间字段变更。</summary>
    private static void Commit(this GateRoomComponent rooms, Room room)
    {
        room.Revision++;
        rooms.Broadcast(room);
    }

    /// <summary>发送已提交的房间视图。结算路径须先发送 MatchFinished，再调用此入口。</summary>
    public static void Broadcast(this GateRoomComponent rooms, Room room)
    {
        var accounts = rooms.Scene.GetComponent<GateAccountComponent>();
        foreach (var member in room.Members)
            if (accounts.TryGetOnlinePlayer(member.PlayerId, out var onlinePlayer) && !onlinePlayer.Session.IsDisposed)
                onlinePlayer.Session.Send(new G2C_RoomStateChanged { Room = View(room) });
    }

    /// <summary>生成房间协议投影，按加入顺序排列成员。</summary>
    public static RoomView View(Room room)
    {
        var result = new RoomView
        {
            RoomId = room.Id, RoomNo = room.Number, Revision = room.Revision, Phase = (uint)room.Phase,
            HostPlayerId = room.Host, ActiveMatchId = room.ActiveMatchId
        };
        var seats = new long[Room.SeatCount];
        foreach (var member in room.Members)
        {
            if (member.Seat >= 0)
                seats[member.Seat] = member.PlayerId;
            result.Members.Add(new RoomMemberView
            {
                PlayerId = member.PlayerId, AccountName = member.AccountName, Seat = member.Seat, Ready = member.Ready,
                PendingSettlementMatchId = member.PendingSettlementMatchId
            });
        }
        result.SeatOwners.AddRange(seats);
        return result;
    }

    /// <summary>按双方交替顺序选取空座，并登记玩家到房间的反向索引。</summary>
    private static void AddMember(this GateRoomComponent rooms, Room room, GatePlayer player)
    {
        int seat = AutoSeatOrder.First(seat => room.SeatOwner(seat) == 0);
        room.Members.Add(new RoomMember { PlayerId = player.PlayerId, AccountName = player.AccountName, Seat = seat });
        rooms.RoomIdByPlayer.Add(player.PlayerId, room.Id);
    }

    /// <summary>从原房主席位按座位环寻找继任者，无人入座时由最早加入的成员接任。</summary>
    private static long NextHost(Room room, int oldSeat)
    {
        for (int offset = 1; offset <= Room.SeatCount; offset++)
        {
            long player = room.SeatOwner((oldSeat + offset) % Room.SeatCount);
            if (player != 0)
                return player;
        }
        return room.Members[0].PlayerId;
    }
}
