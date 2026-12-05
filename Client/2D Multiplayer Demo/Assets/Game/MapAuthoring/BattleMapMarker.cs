using UnityEngine;

namespace Game.MapAuthoring
{
    public sealed class BattleMapMarker : MonoBehaviour
    {
        public enum MarkerKind { BoundsMin, BoundsMax, Spawn, Pickup }
        public MarkerKind Kind;
        public int Seat;
        public uint PointId;
    }
}
