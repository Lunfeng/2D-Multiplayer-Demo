using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;

namespace Game.Network
{
    /// <summary>接收 Gate 转发的权威快照。</summary>
    public sealed class BattleSnapshotHandler : Message<B2C_BattleSnapshot>
    {
        /// <summary>复制快照并排入来源会话的队列。</summary>
        protected override async FTask Run(Session session, B2C_BattleSnapshot message)
        {
            var snapshot = BattleWire.Snapshot(message);
            if (snapshot != null)
                GameConnection.Deliver(session, NetEventKind.Snapshot, snapshot);
            await FTask.CompletedTask;
        }
    }

    /// <summary>接收服务端确认帧。</summary>
    public sealed class BattleFrameHandler : Message<B2C_BattleFrame>
    {
        /// <summary>验证和复制确认帧，合法时排入来源会话的队列。</summary>
        protected override async FTask Run(Session session, B2C_BattleFrame message)
        {
            if (BattleWire.TryFrame(message, out var frame))
                GameConnection.Deliver(session, NetEventKind.Frame, frame);
            await FTask.CompletedTask;
        }
    }
}
