using System;
using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;

namespace Game.Network
{
    /// <summary>接收 Gate 提交后的新房间投影。</summary>
    public sealed class RoomStateChangedHandler : Message<G2C_RoomStateChanged>
    {
        /// <summary>复制房间投影并入队。</summary>
        protected override async FTask Run(Session session, G2C_RoomStateChanged message)
        {
            GameConnection.Deliver(session, NetEventKind.Room, RoomData.Copy(message.Room));
            await FTask.CompletedTask;
        }
    }

    /// <summary>接收账号绑定被新会话取代的通知。</summary>
    public sealed class SessionReplacedHandler : Message<G2C_SessionReplaced>
    {
        /// <summary>把顶号事件排入同一连接的主线程队列。</summary>
        protected override async FTask Run(Session session, G2C_SessionReplaced message)
        {
            GameConnection.Deliver(session, NetEventKind.Replaced);
            await FTask.CompletedTask;
        }
    }

    /// <summary>接收当前账号的余额及版本通知。</summary>
    public sealed class BalanceChangedHandler : Message<G2C_AccountBalanceChanged>
    {
        /// <summary>复制账号 ID、余额和版本并入队。</summary>
        protected override async FTask Run(Session session, G2C_AccountBalanceChanged message)
        {
            GameConnection.Deliver(session, NetEventKind.Balance, (message.PlayerId, message.Balance, message.BalanceVersion));
            await FTask.CompletedTask;
        }
    }

    /// <summary>接收服务端持久化完成后的结算。</summary>
    public sealed class MatchFinishedHandler : Message<G2C_MatchFinished>
    {
        /// <summary>复制结算字段供页面核对对局归属。</summary>
        protected override async FTask Run(Session session, G2C_MatchFinished message)
        {
            GameConnection.Deliver(session, NetEventKind.Finished, SettlementData.Copy(message.Settlement));
            await FTask.CompletedTask;
        }
    }
}
