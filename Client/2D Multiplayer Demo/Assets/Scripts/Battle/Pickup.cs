using Game.Network;
using UnityEngine;

[RequireComponent(typeof(SpriteRenderer))]
public sealed class Pickup : MonoBehaviour
{
    private SpriteRenderer _sprite;

    /// <summary>缓存用于显示道具外观的 SpriteRenderer。</summary>
    private void Awake() => _sprite = GetComponent<SpriteRenderer>();

    /// <summary>根据道具类型更新实例的外观。</summary>
    internal void SetKind(PickupKind kind) => _sprite.color = kind == PickupKind.Health ? Color.green : Color.yellow;
}
