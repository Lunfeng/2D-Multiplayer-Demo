namespace Game.Battle.Core
{
    public struct BulletState
    {
        public uint Id;
        public byte ShooterSeat;
        public int SpawnFrame;
        public FixVec2 Origin, Position, Direction;
        public long DistanceRaw;
    }
}
