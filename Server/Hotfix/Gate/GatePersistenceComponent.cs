using Fantasy.Entitas;

namespace Game.Server.Hotfix.Gate;

/// <summary>保存 Gate Scene 使用的账号和结算存储实例，随该场景存活。</summary>
public sealed class GatePersistenceComponent : Entity
{
    public GateMongoStore Store;
    public SettlementStore Settlements;
}
