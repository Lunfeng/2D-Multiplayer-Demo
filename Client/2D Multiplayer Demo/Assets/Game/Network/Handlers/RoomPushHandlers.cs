using System;
using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;

namespace Game.Network
{
    public sealed class RoomStateChangedHandler : Message<G2C_RoomStateChanged>
    {
        protected override async FTask Run(Session session, G2C_RoomStateChanged message)
        {
            GameConnection.Deliver(session, NetEventKind.Room, RoomData.Copy(message.Room));
            await FTask.CompletedTask;
        }
    }

    public sealed class SessionReplacedHandler : Message<G2C_SessionReplaced>
    {
        protected override async FTask Run(Session session, G2C_SessionReplaced message)
        {
            GameConnection.Deliver(session, NetEventKind.Replaced);
            await FTask.CompletedTask;
        }
    }

    public sealed class BalanceChangedHandler : Message<G2C_AccountBalanceChanged>
    {
        protected override async FTask Run(Session session, G2C_AccountBalanceChanged message)
        {
            GameConnection.Deliver(session, NetEventKind.Balance, (message.PlayerId, message.Balance, message.BalanceVersion));
            await FTask.CompletedTask;
        }
    }

    public sealed class MatchFinishedHandler : Message<G2C_MatchFinished>
    {
        protected override async FTask Run(Session session, G2C_MatchFinished message)
        {
            GameConnection.Deliver(session, NetEventKind.Finished, SettlementData.Copy(message.Settlement));
            await FTask.CompletedTask;
        }
    }
}
