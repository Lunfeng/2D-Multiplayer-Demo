using Fantasy;
using Fantasy.Network;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

/// <summary>同步修改会话的 Fantasy 输入路由与 Gate 对局绑定记录。</summary>
public static class GateBattleRoute
{
    /// <summary>安装指定对局的 Battle 输入地址，同一地址重发时直接复用。</summary>
    public static void Install(GatePlayer player, long id, long address)
    {
        if (player.RoutedMatchId == id && player.InputAddress == address)
            return;
        var route = player.Session.GetOrAddComponent<RouteComponent>();
        route.RemoveAddress(RouteType.BattleInputRoute);
        route.AddAddress(RouteType.BattleInputRoute, address);
        player.RoutedMatchId = id;
        player.InputAddress = address;
    }

    /// <summary>撤销匹配的旧对局路由，保留可能已建立的下一局路由。</summary>
    public static void Remove(GatePlayer player, long matchId)
    {
        // 迟到的清理请求只删除自己所属对局的路由，避免切断玩家新开的对局。
        if (player.RoutedMatchId != matchId)
            return;
        Clear(player.Session);
        player.RoutedMatchId = 0;
        player.InputAddress = 0;
    }

    /// <summary>移除该会话登记的战斗输入路由。</summary>
    internal static void Clear(Session session)
    {
        if (!session.IsDisposed)
            session.GetComponent<RouteComponent>()?.RemoveAddress(RouteType.BattleInputRoute);
    }
}
