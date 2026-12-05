using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Game.Network;
using Game.Server.Gate;
using MongoDB.Driver;

namespace Game.Server.Hotfix.Gate;

/// <summary>房间操作回执的当前语义和可返回的房间投影，退房时携带原房间与原对局标识。</summary>
public readonly record struct RoomResult(GameError Error, RoomView View, long RoomId = 0, long MatchId = 0);

/// <summary>处理 Gate 房间请求、成员与座位变更、阶段转换及版本广播。</summary>
public static class GateRoomComponentSystem
{
    /// <summary>申请房间 ID 并提交新房。查库返回后重新确认会话及既有回执，防止重复建房。</summary>
    public static async FTask<RoomResult> Create(this GateRoomComponent rooms, Session session, ulong requestId)
    {
        if (!rooms.TryBegin(session, RoomOperation.Create, requestId, default, out var binding, out var key, out var result))
            return result;

        var scene = session.Scene;
        var original = binding.Stamp;
        long id = 0;
        if (!rooms.Memberships.ContainsKey(key.PlayerId))
        {
            try
            {
                id = await scene.GetComponent<GatePersistenceComponent>().Store.NextId("roomId");
            }
            catch (Exception error) when (error is MongoException or TimeoutException)
            {
                return new RoomResult(GameError.DatabaseUnavailable, null);
            }
        }

        // 申请房间 ID 会让出执行权，返回后要重新检查请求回执、会话和成员身份。
        if (!rooms.TryBegin(session, RoomOperation.Create, requestId, default, out binding, out key, out result))
            return result;
        if (binding.Stamp != original)
            return new RoomResult(GameError.SessionReplaced, null);
        if (rooms.Memberships.ContainsKey(key.PlayerId))
            return rooms.Complete(key, default, GameError.AlreadyInRoom);
        if (id == 0)
            return new RoomResult(GameError.DatabaseUnavailable, null);

        var room = new Room { Id = id, Number = rooms.NextRoomNo++, Host = key.PlayerId };
        rooms.Rooms.Add(room.Id, room);
        rooms.RoomNumbers.Add(room.Number, room.Id);
        AddMember(rooms, room, binding);
        rooms.Commit(room);
        return rooms.Complete(key, default, GameError.None, room);
    }

    /// <summary>按公开房间号加入等待中的房间，已有成员可以读取自己的当前房间。</summary>
    public static RoomResult Join(this GateRoomComponent rooms, Session session, int roomNo, ulong requestId)
    {
        var request = new RoomRequest(Value: roomNo);
        if (!rooms.TryBegin(session, RoomOperation.Join, requestId, request, out var binding, out var key, out var result))
            return result;
        if (!rooms.RoomNumbers.TryGetValue(roomNo, out long id) || !rooms.Rooms.TryGetValue(id, out var room))
            return rooms.Complete(key, request, GameError.RoomNotFound);
        // 原成员可重新取得当前房间视图，新成员只能在等待阶段加入。
        if (rooms.Memberships.TryGetValue(key.PlayerId, out var existing))
            return existing.RoomId == id
                ? rooms.Complete(key, request, GameError.None, room)
                : rooms.Complete(key, request, GameError.AlreadyInRoom);
        if (room.Phase != RoomPhase.Waiting)
            return rooms.Complete(key, request, GameError.RoomUnavailable);
        if (room.Members.Count >= room.Seats.Length)
            return rooms.Complete(key, request, GameError.RoomFull);

        AddMember(rooms, room, binding);
        rooms.Commit(room);
        return rooms.Complete(key, request, GameError.None, room);
    }

    /// <summary>选择座位并在换座时清除准备状态。座位占用优先于版本过期，以保留抢座请求的回执语义。</summary>
    public static RoomResult SelectSeat(this GateRoomComponent rooms, Session session, long roomId, ulong requestId,
        uint joinOrder, ulong revision, int seat)
    {
        var request = new RoomRequest(roomId, joinOrder, revision, seat);
        if (!rooms.TryBegin(session, RoomOperation.SelectSeat, requestId, request, out _, out var key, out var result))
            return result;
        if (!rooms.TryMember(key.PlayerId, roomId, joinOrder, out var room, out var member))
            return rooms.Complete(key, request, GameError.RoomContextChanged);
        if (room.Phase != RoomPhase.Waiting)
            return rooms.Complete(key, request, GameError.RoomUnavailable, room);
        if (seat < 0 || seat >= room.Seats.Length)
            return rooms.Complete(key, request, GameError.InvalidSeat, room);
        if (room.Seats[seat] != 0 && room.Seats[seat] != key.PlayerId)
            return rooms.Complete(key, request, GameError.SeatOccupied, room);
        if (room.Revision != revision)
            return rooms.Complete(key, request, GameError.StaleRoomRevision, room);
        if (member.Seat != seat)
        {
            if (member.Seat >= 0)
                room.Seats[member.Seat] = 0;
            room.Seats[seat] = key.PlayerId;
            member.Seat = seat;
            member.Ready = false;
            rooms.Commit(room);
        }
        return rooms.Complete(key, request, GameError.None, room);
    }

    /// <summary>更新指定成员的准备状态，只有值实际变化时提交新的房间版本。</summary>
    public static RoomResult SetReady(this GateRoomComponent rooms, Session session, long roomId, ulong requestId,
        uint joinOrder, ulong revision, bool ready)
    {
        var request = new RoomRequest(roomId, joinOrder, revision, ready ? 1 : 0);
        if (!rooms.TryBegin(session, RoomOperation.SetReady, requestId, request, out _, out var key, out var result))
            return result;
        if (!rooms.TryMember(key.PlayerId, roomId, joinOrder, out var room, out var member))
            return rooms.Complete(key, request, GameError.RoomContextChanged);
        if (room.Phase != RoomPhase.Waiting)
            return rooms.Complete(key, request, GameError.RoomUnavailable, room);
        if (room.Revision != revision)
            return rooms.Complete(key, request, GameError.StaleRoomRevision, room);
        if (room.Host == key.PlayerId)
            return rooms.Complete(key, request, GameError.InvalidRequest, room);
        if (member.Seat < 0)
            return rooms.Complete(key, request, GameError.NotSeated, room);
        if (member.PendingSettlementMatchId != 0)
            return rooms.Complete(key, request, GameError.SettlementPending, room);
        if (member.Ready != ready)
        {
            member.Ready = ready;
            rooms.Commit(room);
        }
        return rooms.Complete(key, request, GameError.None, room);
    }

    /// <summary>清除当前成员的指定待结算标记。相同请求重发时沿用回执，避免再次提交房间版本。</summary>
    public static RoomResult CloseSettlement(this GateRoomComponent rooms, Session session, long roomId, ulong requestId, long matchId)
    {
        var request = new RoomRequest(roomId, Value: matchId);
        if (!rooms.TryBegin(session, RoomOperation.CloseSettlement, requestId, request, out _, out var key, out var result))
            return result;

        Room room = null;
        if (!rooms.Memberships.TryGetValue(key.PlayerId, out var member) ||
            !rooms.TryMember(key.PlayerId, roomId, member.JoinOrder, out room, out var row) ||
            row.PendingSettlementMatchId != matchId || matchId <= 0)
            return rooms.Complete(key, request, GameError.RoomContextChanged, room);

        row.PendingSettlementMatchId = 0;
        rooms.Commit(room);
        return rooms.Complete(key, request, GameError.None, room);
    }

    /// <summary>提交退房回执和成员移除，再通知 Battle 在帧边界退场。同一请求可重复获得原语义。</summary>
    public static RoomResult Leave(this GateRoomComponent rooms, Session session, ulong requestId, RoomRequest request)
    {
        if (!rooms.TryBegin(session, RoomOperation.Leave, requestId, request, out var binding, out var key, out var result))
            return result;
        if (!rooms.TryMember(key.PlayerId, request.RoomId, request.JoinOrder, out var room, out var member) ||
            room.ActiveMatchId != request.Value)
            return rooms.Complete(key, request, GameError.RoomContextChanged);

        var receipt = new RoomReceipt(request, GameError.None, room.Id, member.JoinOrder, request.Value, room.Revision + 1);
        rooms.Receipts.Add(key, receipt);
        room.Members.Remove(key.PlayerId);
        // Gate 提交退房时移除成员资格、释放座位，并通知 Battle 在逻辑帧中退场。
        rooms.Memberships.Remove(key.PlayerId);
        MatchRecovery.Leave(session.Scene, binding, request.Value);
        if (member.Seat >= 0)
            room.Seats[member.Seat] = 0;
        if (room.Members.Count == 0)
        {
            rooms.Rooms.Remove(room.Id);
            rooms.RoomNumbers.Remove(room.Number);
        }
        else
        {
            if (room.Host == key.PlayerId)
                room.Host = NextHost(room, member.Seat);
            rooms.Commit(room);
        }

        return new RoomResult(GameError.None, null, room.Id, request.Value);
    }

    /// <summary>认证并读取玩家、操作、请求号对应的回执，相同请求复用结果且参数变化返回冲突。</summary>
    private static bool TryBegin(this GateRoomComponent rooms, Session session, RoomOperation operation, ulong requestId,
        RoomRequest request, out SessionBinding binding, out RoomRequestKey key, out RoomResult result)
    {
        key = default;
        result = default;
        var accounts = session.Scene?.GetComponent<GateAccountComponent>();
        if (!accounts.TryGetCurrent(session, out binding))
        {
            result = new RoomResult(GameError.NotAuthenticated, null);
            return false;
        }
        if (requestId == 0)
        {
            result = new RoomResult(GameError.InvalidRequest, null);
            return false;
        }

        // 用玩家、操作和请求 ID 查找回执。相同请求可重试，ID 相同但参数不同属于冲突。
        key = new RoomRequestKey(binding.Stamp.PlayerId, operation, requestId);
        if (!rooms.Receipts.TryGetValue(key, out var receipt))
            return true;
        if (receipt.Request != request)
        {
            result = new RoomResult(GameError.RequestConflict, null);
            return false;
        }

        if (operation == RoomOperation.Leave)
        {
            result = new RoomResult(receipt.Error, null, receipt.RoomId, receipt.MatchId);
            return false;
        }

        bool sameMember = rooms.TryMember(key.PlayerId, receipt.RoomId, receipt.JoinOrder, out var room, out _);
        if (receipt.Error == GameError.None && receipt.RoomId != 0 && !sameMember)
            result = new RoomResult(GameError.RoomContextChanged, null, receipt.RoomId, receipt.MatchId);
        else
            result = new RoomResult(receipt.Error, sameMember ? View(room) : null, receipt.RoomId, receipt.MatchId);
        return false;
    }

    /// <summary>按房间与入房序号核对成员资格，区分先后加入同一房间的同一玩家。</summary>
    public static bool TryMember(this GateRoomComponent rooms, long player, long id, uint order, out Room room, out RoomMember member)
    {
        room = null;
        member = null;
        // JoinOrder 区分同一玩家两次加入同一房间，旧成员发出的请求不能影响新成员。
        return rooms.Memberships.TryGetValue(player, out var active) && active.RoomId == id && active.JoinOrder == order &&
            rooms.Rooms.TryGetValue(id, out room) && room.Members.TryGetValue(player, out member);
    }

    /// <summary>记录本次操作回执，并返回当前版本对应的视图和标识。</summary>
    private static RoomResult Complete(this GateRoomComponent rooms, RoomRequestKey key, RoomRequest request, GameError error, Room room = null)
    {
        uint order = room != null && room.Members.TryGetValue(key.PlayerId, out var member) ? member.JoinOrder : 0;
        rooms.Receipts.Add(key, new RoomReceipt(request, error, room?.Id ?? 0, order, room?.ActiveMatchId ?? 0, room?.Revision ?? 0));
        return new RoomResult(error, room == null ? null : View(room), room?.Id ?? 0, room?.ActiveMatchId ?? 0);
    }

    /// <summary>依照原错误码优先级核对房主、阶段、版本、待结算状态及参赛准备。</summary>
    public static GameError CanStartMatch(this GateRoomComponent rooms, long player, long id, ulong revision, out Room room)
    {
        if (!rooms.Rooms.TryGetValue(id, out room) || !room.Members.ContainsKey(player))
            return GameError.RoomContextChanged;
        if (room.Host != player)
            return GameError.NotRoomHost;
        if (room.Phase != RoomPhase.Waiting)
            return GameError.RoomUnavailable;
        if (room.Revision != revision)
            return GameError.StaleRoomRevision;
        if (room.Members.Values.Any(member => member.PendingSettlementMatchId != 0))
            return GameError.SettlementPending;
        if (!room.Seats.Take(3).Any(seat => seat != 0) || !room.Seats.Skip(3).Any(seat => seat != 0) ||
            room.Members.Values.Any(member => member.Seat < 0 || member.PlayerId != player && !member.Ready))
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

    /// <summary>原房仍指向本局时提交活动阶段，保留对局身份供重连和结算使用。</summary>
    public static void ConfirmMatchStarted(this GateRoomComponent rooms, GateMatch match)
    {
        if (!rooms.Rooms.TryGetValue(match.RoomId, out var room) || room.ActiveMatchId != match.Id)
            return;

        room.Phase = RoomPhase.InMatch;
        rooms.Commit(room);
        match.Revision = room.Revision;
    }

    /// <summary>原房仍指向本局时撤回开局，避免迟到的失败回包覆盖其他对局。</summary>
    public static void RollbackMatchStart(this GateRoomComponent rooms, GateMatch match)
    {
        if (!rooms.Rooms.TryGetValue(match.RoomId, out var room) || room.ActiveMatchId != match.Id)
            return;

        room.ActiveMatchId = 0;
        room.Phase = RoomPhase.Waiting;
        rooms.Commit(room);
        match.Revision = room.Revision;
    }

    /// <summary>提交原对局的房间结算状态。冻结的入房序号决定待结算资格，提交后由结算协调器按消息顺序广播。</summary>
    public static bool TryApplyMatchSettlement(this GateRoomComponent rooms, GateMatch match, out Room room)
    {
        if (!rooms.Rooms.TryGetValue(match.RoomId, out room) || room.ActiveMatchId != match.Id)
            return false;

        room.ActiveMatchId = 0;
        room.Phase = RoomPhase.Waiting;
        foreach (var member in room.Members.Values)
        {
            member.Ready = false;
            if (match.JoinOrders.TryGetValue(member.PlayerId, out uint order) && member.JoinOrder == order)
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
        foreach (long player in room.Members.Keys)
            if (accounts.TryGetBinding(player, out var binding) && !binding.Session.IsDisposed)
                binding.Session.Send(new G2C_RoomStateChanged { Room = View(room) });
    }

    /// <summary>生成房间协议投影，按入房序号排列成员。</summary>
    public static RoomView View(Room room)
    {
        var result = new RoomView
        {
            RoomId = room.Id, RoomNo = room.Number, Revision = room.Revision, Phase = (uint)room.Phase,
            HostPlayerId = room.Host, ActiveMatchId = room.ActiveMatchId
        };
        result.SeatOwners.AddRange(room.Seats);
        foreach (var member in room.Members.Values.OrderBy(member => member.JoinOrder))
            result.Members.Add(new RoomMemberView
            {
                PlayerId = member.PlayerId, AccountName = member.AccountName, Seat = member.Seat, Ready = member.Ready,
                JoinOrder = member.JoinOrder, PendingSettlementMatchId = member.PendingSettlementMatchId
            });
        return result;
    }

    /// <summary>分配本房递增的入房序号，并提交房间和 Gate 两份成员索引。</summary>
    private static void AddMember(GateRoomComponent rooms, Room room, SessionBinding binding)
    {
        long player = binding.Stamp.PlayerId;
        var member = new RoomMember { PlayerId = player, AccountName = binding.AccountName, JoinOrder = room.NextJoinOrder++ };
        room.Members.Add(player, member);
        rooms.Memberships.Add(player, new RoomMembership(room.Id, member.JoinOrder));
    }

    /// <summary>从原房主席位按座位环寻找继任者，无人入座时由最早加入的成员接任。</summary>
    private static long NextHost(Room room, int oldSeat)
    {
        for (int offset = 1; offset <= room.Seats.Length; offset++)
        {
            long player = room.Seats[(oldSeat + offset) % room.Seats.Length];
            if (player != 0)
                return player;
        }
        return room.Members.Values.MinBy(member => member.JoinOrder).PlayerId;
    }
}
