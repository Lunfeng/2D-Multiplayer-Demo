using Fantasy.Entitas;

namespace Game.Server.Gate;

/// <summary>从连接直接定位玩家，保留绑定时的版本供销毁回调核对。</summary>
public sealed class GateSessionPlayerComponent : Entity
{
    public GatePlayer Player;
    public ulong SessionVersion;
    public ulong Attempt;
}
