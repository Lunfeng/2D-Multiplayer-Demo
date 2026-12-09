using UnityEngine;

public sealed class BattlePlayer : MonoBehaviour
{
    [SerializeField] private SpriteRenderer body;
    [SerializeField] private SpriteRenderer outline;

    internal void Configure(Color teamColor, bool isLocal)
    {
        body.color = teamColor;
        outline.enabled = isLocal;
    }
}
