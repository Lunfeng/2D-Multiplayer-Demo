using Fantasy.Entitas;
using Fantasy.Network;
using Game.Network;

namespace Game.Server.Gate;

public readonly record struct AccountBalance(long Coins, long Version);
public readonly record struct SessionStamp(long PlayerId, long Address, ulong Version);
public readonly record struct RoomMembership(long RoomId, uint JoinOrder);
public readonly record struct RoomRequestKey(long PlayerId, RoomOperation Operation, ulong RequestId);
public readonly record struct RoomRequest(long RoomId = 0, uint JoinOrder = 0, ulong Revision = 0, long Value = 0);
public readonly record struct RoomReceipt(RoomRequest Request, GameError Error, long RoomId, uint JoinOrder, long MatchId, ulong Revision);
public enum RoomOperation : byte { Create, Join, SelectSeat, SetReady, Leave, Start, CloseSettlement }

public sealed class SessionBinding
{
    public required Session Session;
    public required SessionStamp Stamp;
    public required string AccountName;
    public long RoutedMatchId;
    public long InputAddress;
}

public sealed class GateSessionTagComponent : Entity
{
    public SessionStamp Stamp;
    public ulong Attempt;
    public string PendingAccount;
}

public sealed class GateAccountComponent : Entity
{
    public ulong NextVersion = 1;
    public ulong NextAttempt = 1;
    public bool Ready;
    public readonly Dictionary<long, SessionBinding> Current = new();
    public readonly Dictionary<string, ulong> LatestBinding = new(StringComparer.Ordinal);
    public readonly Dictionary<string, int> InFlight = new(StringComparer.Ordinal);
    public readonly Dictionary<long, AccountBalance> Balances = new();
}

public sealed class GateRoomComponent : Entity
{
    public int NextRoomNo = 100001;
    public readonly Dictionary<long, Room> Rooms = new();
    public readonly Dictionary<int, long> RoomNumbers = new();
    public readonly Dictionary<long, RoomMembership> Memberships = new();
    public readonly Dictionary<RoomRequestKey, RoomReceipt> Receipts = new();
}

public sealed class Room
{
    public required long Id;
    public required int Number;
    public long Host;
    public ulong Revision;
    public long ActiveMatchId;
    public RoomPhase Phase = RoomPhase.Waiting;
    public uint NextJoinOrder = 1;
    public readonly long[] Seats = new long[6];
    public readonly Dictionary<long, RoomMember> Members = new();
}

public sealed class RoomMember
{
    public required long PlayerId;
    public required string AccountName;
    public required uint JoinOrder;
    public int Seat = -1;
    public bool Ready;
    public long PendingSettlementMatchId;
}
