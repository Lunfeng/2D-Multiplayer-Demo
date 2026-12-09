using Game.Network;

namespace Game.Server.Gate;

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
    public const int SeatCount = 6;
    public readonly List<RoomMember> Members = new();

    /// <summary>按玩家 ID 查找当前房间成员。</summary>
    public RoomMember FindMember(long playerId) => Members.Find(member => member.PlayerId == playerId);
    /// <summary>返回指定座位的玩家 ID，空座返回零。</summary>
    public long SeatOwner(int seat) => Members.Find(member => member.Seat == seat)?.PlayerId ?? 0;
}
