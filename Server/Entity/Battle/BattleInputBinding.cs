using Fantasy.Entitas;

namespace Game.Server.Battle;

/// <summary>可随连接更换的 Fantasy 输入地址。</summary>
public sealed class BattleInputBinding : Entity
{
    public BattlePlayer Player;
}
