using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;

namespace Game.Network
{
    public sealed class BattleSnapshotHandler : Message<B2C_BattleSnapshot>
    {
        protected override async FTask Run(Session session, B2C_BattleSnapshot message)
        {
            var snapshot = BattleWire.Snapshot(message);
            if (snapshot != null)
                GameConnection.Deliver(session, NetEventKind.Snapshot, snapshot);
            await FTask.CompletedTask;
        }
    }

    public sealed class BattleFrameHandler : Message<B2C_BattleFrame>
    {
        protected override async FTask Run(Session session, B2C_BattleFrame message)
        {
            if (BattleWire.TryFrame(message, out var frame))
                GameConnection.Deliver(session, NetEventKind.Frame, frame);
            await FTask.CompletedTask;
        }
    }
}
