using Fantasy.Entitas;

namespace Game.Server.Gate;

/// <summary>Gate Root 的房间、成员与回执索引，统一由房间组件系统提交。</summary>
public sealed class GateRoomComponent : Entity
{
    public int NextRoomNo = 100001;
    public readonly Dictionary<long, Room> Rooms = new();
    public readonly Dictionary<int, long> RoomNumbers = new();
    public readonly Dictionary<long, long> RoomIdByPlayer = new();
}
