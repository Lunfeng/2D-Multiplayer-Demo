using UnityEngine;

public sealed class BattlePlayer : MonoBehaviour
{
    [SerializeField] private SpriteRenderer body;
    [SerializeField] private SpriteRenderer outline;

    /// <summary>为角色表现设置队伍颜色和本地玩家标记。</summary>
    internal void Configure(Color teamColor, bool isLocal)
    {
        body.color = teamColor;
        outline.enabled = isLocal;
    }
}
