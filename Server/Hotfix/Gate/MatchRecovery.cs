using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

public static class MatchRecovery
{
    private static readonly bool ReplayOldRevoke = Environment.GetEnvironmentVariable("DEMO_QA_REVOKE_RACE") == "1";

    public static void Revoke(Scene scene, SessionBinding binding)
    {
        var matches = scene.GetComponent<GateMatchesComponent>();
        if (matches == null || scene.IsDisposed)
            return;
        // 掉线或顶号撤销的是会话绑定，房间成员和战斗角色继续保留。
        foreach (var match in matches.Matches.Values)
        {
            if (match.Settled || match.Status is MatchStatus.Failed or MatchStatus.Aborted ||
                !match.JoinOrders.ContainsKey(binding.Stamp.PlayerId) ||
                (binding.RoutedMatchId != match.Id &&
                 !match.Roster.Any(entry => entry.PlayerId == binding.Stamp.PlayerId && entry.SessionVersion == binding.Stamp.Version)))
                continue;
            match.PendingRevokes.Add((binding.Stamp.PlayerId, binding.Stamp.Version));
            Flush(scene, match).Coroutine();
        }
        MatchCoordinator.RemoveRoute(binding, binding.RoutedMatchId);
    }

    public static void Leave(Scene scene, SessionBinding binding, long id)
    {
        if (id == 0 || !scene.GetComponent<GateMatchesComponent>().Matches.TryGetValue(id, out var match))
            return;
        // 主动退房会立即失去恢复资格，实际退场由 Battle 写入确认帧。
        match.LeftPlayers.Add(binding.Stamp.PlayerId);
        match.PendingLeaves.Add(binding.Stamp.PlayerId);
        MatchCoordinator.RemoveRoute(binding, id);
        Flush(scene, match).Coroutine();
    }

    public static async FTask Flush(Scene scene, GateMatch match)
    {
        // 每局只运行一条清理循环。撤销和退场保留在待处理集合中，收到 Battle 成功回包后才移除。
        if (match.BattleAddress == 0 || match.FlushInFlight)
            return;
        match.FlushInFlight = true;
        try
        {
            while (!scene.IsDisposed && !match.Settled && match.Status is not MatchStatus.Aborted and not MatchStatus.Failed)
            {
                foreach (var item in match.PendingRevokes.ToArray())
                {
                    using var reply = await scene.Call(match.BattleAddress, new G2B_RevokeBattleBindingRequest
                        { MatchId = match.Id, PlayerId = item.Player, SessionVersion = item.Version }) as B2G_RevokeBattleBindingResponse;
                    if (reply?.ErrorCode == 0)
                        match.PendingRevokes.Remove(item);
                }
                foreach (var player in match.PendingLeaves.ToArray())
                {
                    using var reply = await scene.Call(match.BattleAddress, new G2B_LeaveBattleRequest
                        { MatchId = match.Id, PlayerId = player }) as B2G_LeaveBattleResponse;
                    if (reply?.ErrorCode == 0)
                        match.PendingLeaves.Remove(player);
                }
                if (match.PendingLeaves.Count == 0 && match.PendingRevokes.Count == 0)
                    break;
                await scene.TimerComponent.Net.WaitAsync(150);
            }
        }
        catch (Exception error)
        {
            Log.Warning($"Battle cleanup {match.Id}: {error.Message}");
            if (!scene.IsDisposed)
                scene.TimerComponent.Net.OnceTimer(150, () => Flush(scene, match).Coroutine());
        }
        finally { match.FlushInFlight = false; }
    }

    public static async FTask<GameError> Restore(Session session, long id, ulong request, int frame, bool resume)
    {
        if (!GateAccountSystem.TryCurrent(session, out var binding))
            return GameError.NotAuthenticated;
        if (request == 0 || frame < 0)
            return GameError.InvalidRequest;
        var scene = session.Scene;
        if (!scene.GetComponent<GateMatchesComponent>().Matches.TryGetValue(id, out var match) ||
            !Eligible(scene, match, binding))
            return GameError.MatchUnavailable;
        if (match.Status == MatchStatus.Creating)
            return GameError.RoomUnavailable;
        if (match.Status != MatchStatus.Active || match.BattleAddress == 0)
            return GameError.MatchUnavailable;

        var stamp = binding.Stamp;
        // 在线请求快照沿用已安装的输入路由，重连需要 Battle 返回当前会话的输入地址。
        if (!resume)
        {
            if (binding.RoutedMatchId != id)
                return GameError.MatchUnavailable;
            using var query = await scene.Call(match.BattleAddress, new G2B_GetBattleSnapshotRequest
            {
                MatchId = id, PlayerId = stamp.PlayerId, SessionVersion = stamp.Version,
                GateSessionAddress = stamp.Address, RequestId = request, LastVerifiedFrame = frame
            }) as B2G_GetBattleSnapshotResponse;
            return query?.ErrorCode == 0 && GateAccountSystem.TryCurrent(session, out var stillCurrent) &&
                   stillCurrent.Stamp == stamp && Eligible(scene, match, binding)
                ? GameError.None : GameError.MatchUnavailable;
        }

        using var result = await scene.Call(match.BattleAddress, new G2B_ResumeBattleRequest
        {
            MatchId = id, PlayerId = stamp.PlayerId, SessionVersion = stamp.Version,
            GateSessionAddress = stamp.Address, RequestId = request
        }) as B2G_ResumeBattleResponse;
        if (result == null || result.ErrorCode != 0 || result.InputAddress == 0 || result.RequestId != request ||
            result.SessionVersion != stamp.Version || result.MatchId != id)
            return GameError.MatchUnavailable;
        if (!GateAccountSystem.TryCurrent(session, out var current) || current.Stamp != stamp ||
            !Eligible(scene, match, binding) || match.Status != MatchStatus.Active)
        {
            // 等待换绑回包期间可能再次顶号或退房，补撤销只针对本次请求的会话版本。
            match.PendingRevokes.Add((stamp.PlayerId, stamp.Version));
            Flush(scene, match).Coroutine();
            return GameError.MatchUnavailable;
        }

        MatchCoordinator.InstallRoute(binding, id, result.InputAddress);
        if (ReplayOldRevoke)
        {
            ulong previous = match.Roster.First(entry => entry.PlayerId == stamp.PlayerId).SessionVersion;
            if (previous != 0 && previous < stamp.Version)
                scene.TimerComponent.Net.OnceTimer(150, () => ReplayRevoke(scene, match, stamp.PlayerId, previous).Coroutine());
        }
        return GameError.None;
    }

    private static async FTask ReplayRevoke(Scene scene, GateMatch match, long player, ulong version)
    {
        using var reply = await scene.Call(match.BattleAddress, new G2B_RevokeBattleBindingRequest
            { MatchId = match.Id, PlayerId = player, SessionVersion = version }) as B2G_RevokeBattleBindingResponse;
    }

    private static bool Eligible(Scene scene, GateMatch match, SessionBinding binding)
        => !scene.IsDisposed && !match.Settled && !match.LeftPlayers.Contains(binding.Stamp.PlayerId) &&
           match.JoinOrders.TryGetValue(binding.Stamp.PlayerId, out uint order) &&
           RoomSystem.TryMember(scene.GetComponent<GateRoomComponent>(), binding.Stamp.PlayerId, match.RoomId,
               order, out var room, out var member) && room.ActiveMatchId == match.Id && member.Seat >= 0;
}

public sealed class ResumeOuterHandler : MessageRPC<C2G_ResumeBattleRequest, G2C_ResumeBattleResponse>
{
    protected override async FTask Run(Session session, C2G_ResumeBattleRequest request, G2C_ResumeBattleResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        response.RequestId = request.RequestId;
        response.ErrorCode = (uint)await MatchRecovery.Restore(session, request.MatchId, request.RequestId, 0, true);
    }
}

public sealed class ResyncOuterHandler : MessageRPC<C2G_GetBattleSnapshotRequest, G2C_GetBattleSnapshotResponse>
{
    protected override async FTask Run(Session session, C2G_GetBattleSnapshotRequest request, G2C_GetBattleSnapshotResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        response.RequestId = request.RequestId;
        response.ErrorCode = (uint)await MatchRecovery.Restore(session, request.MatchId, request.RequestId, request.LastVerifiedFrame, false);
    }
}
