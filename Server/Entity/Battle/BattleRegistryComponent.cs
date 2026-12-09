using Fantasy.Entitas;

namespace Game.Server.Battle;

/// <summary>Battle Root 的对局索引及共享定时器。</summary>
public sealed class BattleRegistryComponent : Entity
{
    public long TimerId;
    public readonly Dictionary<long, BattleMatch> Matches = new();
}
