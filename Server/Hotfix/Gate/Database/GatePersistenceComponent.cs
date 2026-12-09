using Fantasy.Entitas;
using Game.Server.Hotfix.Gate.Database;

namespace Game.Server.Hotfix.Gate;

/// <summary>保存 Gate Scene 的数据库服务。</summary>
public sealed class GatePersistenceComponent : Entity
{
    public DatabaseService Database;
}
