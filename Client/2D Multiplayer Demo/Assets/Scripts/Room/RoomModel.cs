using Game.Network;

namespace Game.Client
{
    /// <summary>保存当前账号附着的房间投影，只在主线程由房间流程写入。</summary>
    internal sealed class RoomModel
    {
        public RoomData Current { get; private set; }

        /// <summary>按房间 ID 和严格递增的版本提交包含本人的房间投影。</summary>
        /// <param name="attach">登录或进房成功后允许建立新房间归属。</param>
        /// <returns>提交成功时返回 true，调用方可以刷新页面及战斗资格。</returns>
        public bool TryApply(RoomData incoming, long player, bool attach)
        {
            if (incoming?.Find(player) == null ||
                (!attach && Current?.Id != incoming.Id) ||
                (Current?.Id == incoming.Id && incoming.Revision <= Current.Revision))
                return false;
            Current = incoming;
            return true;
        }

        /// <summary>退出房间或切换会话后清空原归属。</summary>
        public void Detach() => Current = null;
    }
    internal static class RoomSeat
    {
        internal const int TeamSize = 3;
        internal static Team TeamFor(int seat) => seat < TeamSize ? Team.Blue : Team.Red;
    }
}
