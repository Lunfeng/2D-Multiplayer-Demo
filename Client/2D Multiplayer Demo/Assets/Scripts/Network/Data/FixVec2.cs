namespace Game.Network
{
    public readonly struct FixVec2
    {
        public const long One = 1L << 32;
        public readonly long XRaw;
        public readonly long YRaw;
        public FixVec2(long xRaw, long yRaw) => (XRaw, YRaw) = (xRaw, yRaw);
    }
}
