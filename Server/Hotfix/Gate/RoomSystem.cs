using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Game.Network;
using Game.Server.Gate;
using MongoDB.Driver;

namespace Game.Server.Hotfix.Gate;

public readonly record struct RoomResult(GameError Error, RoomView View, long RoomId = 0, long MatchId = 0);

public static class RoomSystem
{
    public static async FTask<RoomResult> Create(Session session, ulong requestId)
    {
        if (!TryBegin(session, RoomOperation.Create, requestId, default, out var rooms, out var binding, out var key, out var result))
            return result;

        var scene = session.Scene;
        var original = binding.Stamp;
        long id = 0;
        if (!rooms.Memberships.ContainsKey(key.PlayerId))
        {
            try
            {
                id = await scene.GetComponent<GatePersistence>().Store.NextId("roomId");
            }
            catch (Exception error) when (error is MongoException or TimeoutException)
            {
                return new RoomResult(GameError.DatabaseUnavailable, null);
            }
        }

        // 申请房间 ID 会让出执行权，返回后要重新检查请求回执、会话和成员身份。
        if (!TryBegin(session, RoomOperation.Create, requestId, default, out rooms, out binding, out key, out result))
            return result;
        if (binding.Stamp != original)
            return new RoomResult(GameError.SessionReplaced, null);
        if (rooms.Memberships.ContainsKey(key.PlayerId))
            return Complete(rooms, key, default, GameError.AlreadyInRoom);
        if (id == 0)
            return new RoomResult(GameError.DatabaseUnavailable, null);

        var room = new Room { Id = id, Number = rooms.NextRoomNo++, Host = key.PlayerId };
        rooms.Rooms.Add(room.Id, room);
        rooms.RoomNumbers.Add(room.Number, room.Id);
        AddMember(rooms, room, binding);
        Commit(scene, room);
        return Complete(rooms, key, default, GameError.None, room);
    }

    public static RoomResult Join(Session session, int roomNo, ulong requestId)
    {
        var request = new RoomRequest(Value: roomNo);
        if (!TryBegin(session, RoomOperation.Join, requestId, request, out var rooms, out var binding, out var key, out var result))
            return result;
        if (!rooms.RoomNumbers.TryGetValue(roomNo, out long id) || !rooms.Rooms.TryGetValue(id, out var room))
            return Complete(rooms, key, request, GameError.RoomNotFound);
        // 原成员可重新取得当前房间视图，新成员只能在等待阶段加入。
        if (rooms.Memberships.TryGetValue(key.PlayerId, out var existing))
            return existing.RoomId == id
                ? Complete(rooms, key, request, GameError.None, room)
                : Complete(rooms, key, request, GameError.AlreadyInRoom);
        if (room.Phase != RoomPhase.Waiting)
            return Complete(rooms, key, request, GameError.RoomUnavailable);
        if (room.Members.Count >= room.Seats.Length)
            return Complete(rooms, key, request, GameError.RoomFull);

        AddMember(rooms, room, binding);
        Commit(session.Scene, room);
        return Complete(rooms, key, request, GameError.None, room);
    }

    public static RoomResult Update(Session session, RoomOperation operation, ulong requestId, RoomRequest request)
    {
        if (!TryBegin(session, operation, requestId, request, out var rooms, out _, out var key, out var result))
            return result;
        if (!TryMember(rooms, key.PlayerId, request.RoomId, request.JoinOrder, out var room, out var member))
            return Complete(rooms, key, request, GameError.RoomContextChanged);
        if (room.Phase != RoomPhase.Waiting)
            return Complete(rooms, key, request, GameError.RoomUnavailable, room);

        if (operation == RoomOperation.SelectSeat)
        {
            int seat = (int)request.Value;
            if (seat < 0 || seat >= room.Seats.Length)
                return Complete(rooms, key, request, GameError.InvalidSeat, room);
            if (room.Seats[seat] != 0 && room.Seats[seat] != key.PlayerId)
                return Complete(rooms, key, request, GameError.SeatOccupied, room);
            if (room.Revision != request.Revision)
                return Complete(rooms, key, request, GameError.StaleRoomRevision, room);
            if (member.Seat != seat)
            {
                if (member.Seat >= 0)
                    room.Seats[member.Seat] = 0;
                room.Seats[seat] = key.PlayerId;
                member.Seat = seat;
                member.Ready = false;
                Commit(session.Scene, room);
            }
        }
        else
        {
            if (room.Revision != request.Revision)
                return Complete(rooms, key, request, GameError.StaleRoomRevision, room);
            if (room.Host == key.PlayerId)
                return Complete(rooms, key, request, GameError.InvalidRequest, room);
            if (member.Seat < 0)
                return Complete(rooms, key, request, GameError.NotSeated, room);
            if (member.PendingSettlementMatchId != 0)
                return Complete(rooms, key, request, GameError.SettlementPending, room);
            bool ready = request.Value != 0;
            if (member.Ready != ready)
            {
                member.Ready = ready;
                Commit(session.Scene, room);
            }
        }
        return Complete(rooms, key, request, GameError.None, room);
    }

    public static RoomResult Leave(Session session, ulong requestId, RoomRequest request)
    {
        if (!TryBegin(session, RoomOperation.Leave, requestId, request, out var rooms, out var binding, out var key, out var result))
            return result;
        if (!TryMember(rooms, key.PlayerId, request.RoomId, request.JoinOrder, out var room, out var member) ||
            room.ActiveMatchId != request.Value)
            return Complete(rooms, key, request, GameError.RoomContextChanged);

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
            Commit(session.Scene, room);
        }

        return new RoomResult(GameError.None, null, room.Id, request.Value);
    }

    public static bool TryBegin(Session session, RoomOperation operation, ulong requestId, RoomRequest request,
        out GateRoomComponent rooms, out SessionBinding binding, out RoomRequestKey key, out RoomResult result)
    {
        rooms = null;
        key = default;
        result = default;
        if (!GateAccountSystem.TryCurrent(session, out binding))
        {
            result = new RoomResult(GameError.NotAuthenticated, null);
            return false;
        }
        if (requestId == 0)
        {
            result = new RoomResult(GameError.InvalidRequest, null);
            return false;
        }

        rooms = session.Scene.GetComponent<GateRoomComponent>();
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

        bool sameMember = TryMember(rooms, key.PlayerId, receipt.RoomId, receipt.JoinOrder, out var room, out _);
        if (receipt.Error == GameError.None && receipt.RoomId != 0 && !sameMember)
            result = new RoomResult(GameError.RoomContextChanged, null, receipt.RoomId, receipt.MatchId);
        else
            result = new RoomResult(receipt.Error, sameMember ? View(room) : null, receipt.RoomId, receipt.MatchId);
        return false;
    }

    public static bool TryMember(GateRoomComponent rooms, long player, long id, uint order, out Room room, out RoomMember member)
    {
        room = null;
        member = null;
        // JoinOrder 区分同一玩家两次加入同一房间，旧成员发出的请求不能影响新成员。
        return rooms.Memberships.TryGetValue(player, out var active) && active.RoomId == id && active.JoinOrder == order &&
            rooms.Rooms.TryGetValue(id, out room) && room.Members.TryGetValue(player, out member);
    }

    public static RoomResult Complete(GateRoomComponent rooms, RoomRequestKey key, RoomRequest request, GameError error, Room room = null)
    {
        uint order = room != null && room.Members.TryGetValue(key.PlayerId, out var member) ? member.JoinOrder : 0;
        rooms.Receipts.Add(key, new RoomReceipt(request, error, room?.Id ?? 0, order, room?.ActiveMatchId ?? 0, room?.Revision ?? 0));
        return new RoomResult(error, room == null ? null : View(room), room?.Id ?? 0, room?.ActiveMatchId ?? 0);
    }

    public static void Commit(Scene scene, Room room)
    {
        // 所有房间字段先修改完毕，再增加一次版本并广播完整视图。
        room.Revision++;
        var accounts = scene.GetComponent<GateAccountComponent>();
        foreach (long player in room.Members.Keys)
            if (accounts.Current.TryGetValue(player, out var binding) && !binding.Session.IsDisposed)
                binding.Session.Send(new G2C_RoomStateChanged { Room = View(room) });
    }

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

    private static void AddMember(GateRoomComponent rooms, Room room, SessionBinding binding)
    {
        long player = binding.Stamp.PlayerId;
        var member = new RoomMember { PlayerId = player, AccountName = binding.AccountName, JoinOrder = room.NextJoinOrder++ };
        room.Members.Add(player, member);
        rooms.Memberships.Add(player, new RoomMembership(room.Id, member.JoinOrder));
    }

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
