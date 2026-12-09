namespace Game.Battle.Core
{
    public struct PlayerState
    {
        public Team Team;
        public FixVec2 Position, Facing;
        public ushort Health;
        public int NextFireFrame, RespawnFrame;
        public PickupKind HeldPickup;
    }
}
