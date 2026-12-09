using Game.Network;
using UnityEngine;

[RequireComponent(typeof(SpriteRenderer))]
public sealed class Pickup : MonoBehaviour
{
    private SpriteRenderer _sprite;

    private void Awake() => _sprite = GetComponent<SpriteRenderer>();

    internal void SetKind(PickupKind kind) => _sprite.color = kind == PickupKind.Health ? Color.green : Color.yellow;
}
