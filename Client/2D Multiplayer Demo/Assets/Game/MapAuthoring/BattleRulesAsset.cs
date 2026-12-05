using UnityEngine;

namespace Game.MapAuthoring
{
    [CreateAssetMenu(fileName = "DemoRules", menuName = "Multiplayer Demo/Battle Rules")]
    public sealed class BattleRulesAsset : ScriptableObject
    {
        public uint Version = 1;
        public string MoveSpeed = "5";
        public string BulletSpeed = "10";
        public string BulletRange = "8";
        public string FootRadius = "0.20";
        public string BulletRadius = "0.08";
        public string PickupRadius = "0.50";
    }
}
