namespace Game.Network
{
    public readonly struct FixVec2
    {
        public const long One = 1L << 32;
        public readonly long XRaw;
        public readonly long YRaw;
        /// <summary>使用两个原始定点分量构造二维坐标。</summary>
        public FixVec2(long xRaw, long yRaw) => (XRaw, YRaw) = (xRaw, yRaw);
    }
}
