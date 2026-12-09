using Fantasy.Network;
using Game.Network;

namespace Game.Server.Gate;

/// <summary>玩家在 Gate 内的余额与会话状态，断线后继续用于结算和重登。</summary>
public sealed class GatePlayer(long playerId)
{
    public long PlayerId { get; } = playerId;
    public string AccountName { get; private set; }
    public long Balance { get; set; }
    public SemaphoreSlim BalanceLock { get; } = new(1, 1);
    public Session Session { get; private set; }
    public long SessionAddress { get; private set; }
    public ulong SessionVersion { get; private set; }
    /// <summary>最近一次成功绑定的登录编号，断线后仍用于拒绝迟到请求。</summary>
    public ulong LastBoundAttempt { get; private set; }
    public long RoutedMatchId { get; set; }
    public long InputAddress { get; set; }

    /// <summary>清除旧连接及战斗路由后绑定新会话，并记录会话版本和登录尝试号。</summary>
    public void AttachSession(Session session, long address, ulong version, string accountName, ulong attempt)
    {
        ResetSession();
        AccountName = accountName;
        Session = session;
        SessionAddress = address;
        SessionVersion = version;
        LastBoundAttempt = attempt;
    }

    /// <summary>清除当前会话和输入路由，保留用于重登与结算的玩家状态。</summary>
    public void ResetSession()
    {
        Session = null;
        SessionAddress = 0;
        SessionVersion = 0;
        RoutedMatchId = 0;
        InputAddress = 0;
    }
}
