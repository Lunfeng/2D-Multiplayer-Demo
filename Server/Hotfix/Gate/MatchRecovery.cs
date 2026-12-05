using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

/// <summary>协调 Gate 发起的撤销、退场、手动重连和在线快照请求。</summary>
public static class MatchRecovery
{
    /// <summary>撤销当前会话的本地路由并通知涉及的对局，保留原房和角色。</summary>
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
        GateBattleRoute.Remove(binding, binding.RoutedMatchId);
    }

    /// <summary>取消该玩家的恢复资格，清除路由并排队提交退场。</summary>
    public static void Leave(Scene scene, SessionBinding binding, long id)
    {
        if (id == 0 || !scene.GetComponent<GateMatchesComponent>().Matches.TryGetValue(id, out var match))
            return;
        // 主动退房会立即失去恢复资格，实际退场由 Battle 写入确认帧。
        match.LeftPlayers.Add(binding.Stamp.PlayerId);
        match.PendingLeaves.Add(binding.Stamp.PlayerId);
        GateBattleRoute.Remove(binding, id);
        Flush(scene, match).Coroutine();
    }

    /// <summary>逐局发送待撤销与退场操作，收到成功回包才从待处理集合移除，允许超时后重试。</summary>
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

    /// <summary>认证恢复请求并核对原房成员和活动对局，保持错误码的判定顺序。</summary>
    private static GameError ResolveRequest(Session session, long matchId, ulong requestId, int frame,
        out GateAccountComponent accounts, out SessionBinding binding, out GateMatch match)
    {
        accounts = session.Scene?.GetComponent<GateAccountComponent>();
        match = null;
        if (!accounts.TryGetCurrent(session, out binding))
            return GameError.NotAuthenticated;
        if (requestId == 0 || frame < 0)
            return GameError.InvalidRequest;

        var scene = session.Scene;
        if (!scene.GetComponent<GateMatchesComponent>().Matches.TryGetValue(matchId, out match) ||
            !Eligible(scene, match, binding))
            return GameError.MatchUnavailable;
        if (match.Status == MatchStatus.Creating)
            return GameError.RoomUnavailable;
        if (match.Status != MatchStatus.Active || match.BattleAddress == 0)
            return GameError.MatchUnavailable;

        return GameError.None;
    }

    /// <summary>为仍在线且已安装路由的会话请求快照，回包后复核发起快照的会话与成员身份。</summary>
    public static async FTask<GameError> GetBattleSnapshotAsync(Session session, long matchId, ulong requestId, int lastVerifiedFrame)
    {
        var error = ResolveRequest(session, matchId, requestId, lastVerifiedFrame, out var accounts, out var binding, out var match);
        if (error != GameError.None)
            return error;
        if (binding.RoutedMatchId != matchId)
            return GameError.MatchUnavailable;

        var scene = session.Scene;
        var stamp = binding.Stamp;
        using var query = await scene.Call(match.BattleAddress, new G2B_GetBattleSnapshotRequest
        {
            MatchId = matchId, PlayerId = stamp.PlayerId, SessionVersion = stamp.Version,
            GateSessionAddress = stamp.Address, RequestId = requestId, LastVerifiedFrame = lastVerifiedFrame
        }) as B2G_GetBattleSnapshotResponse;
        return query?.ErrorCode == 0 && accounts.TryGetCurrent(session, out var current) &&
               current.Stamp == stamp && Eligible(scene, match, binding)
            ? GameError.None : GameError.MatchUnavailable;
    }

    /// <summary>换绑 Battle 会话。收到回包后复核，再安装路由并返回成功，使客户端可立即提交输入。</summary>
    public static async FTask<GameError> ResumeBattleAsync(Session session, long matchId, ulong requestId)
    {
        var error = ResolveRequest(session, matchId, requestId, 0, out var accounts, out var binding, out var match);
        if (error != GameError.None)
            return error;

        var scene = session.Scene;
        var stamp = binding.Stamp;
        using var result = await scene.Call(match.BattleAddress, new G2B_ResumeBattleRequest
        {
            MatchId = matchId, PlayerId = stamp.PlayerId, SessionVersion = stamp.Version,
            GateSessionAddress = stamp.Address, RequestId = requestId
        }) as B2G_ResumeBattleResponse;
        if (result == null || result.ErrorCode != 0 || result.InputAddress == 0 || result.RequestId != requestId ||
            result.SessionVersion != stamp.Version || result.MatchId != matchId)
            return GameError.MatchUnavailable;
        if (!accounts.TryGetCurrent(session, out var current) || current.Stamp != stamp ||
            !Eligible(scene, match, binding) || match.Status != MatchStatus.Active)
        {
            // 等待换绑回包期间可能再次顶号或退房，补撤销只针对本次请求的会话版本。
            match.PendingRevokes.Add((stamp.PlayerId, stamp.Version));
            Flush(scene, match).Coroutine();
            return GameError.MatchUnavailable;
        }

        GateBattleRoute.Install(binding, matchId, result.InputAddress);
        if (DemoQaOptions.RevokeRace)
        {
            ulong previous = match.Roster.First(entry => entry.PlayerId == stamp.PlayerId).SessionVersion;
            if (previous != 0 && previous < stamp.Version)
                scene.TimerComponent.Net.OnceTimer(150, () => ReplayRevoke(scene, match, stamp.PlayerId, previous).Coroutine());
        }
        return GameError.None;
    }

    /// <summary>联调时重发原版本撤销，检验 Battle 不会清除后续版本。</summary>
    private static async FTask ReplayRevoke(Scene scene, GateMatch match, long player, ulong version)
    {
        using var reply = await scene.Call(match.BattleAddress, new G2B_RevokeBattleBindingRequest
            { MatchId = match.Id, PlayerId = player, SessionVersion = version }) as B2G_RevokeBattleBindingResponse;
    }

    /// <summary>核对冻结入房序号、当前房间对局和座位，防止退房重进后恢复旧局。</summary>
    private static bool Eligible(Scene scene, GateMatch match, SessionBinding binding)
        => !scene.IsDisposed && !match.Settled && !match.LeftPlayers.Contains(binding.Stamp.PlayerId) &&
           match.JoinOrders.TryGetValue(binding.Stamp.PlayerId, out uint order) &&
           scene.GetComponent<GateRoomComponent>().TryMember(binding.Stamp.PlayerId, match.RoomId,
               order, out var room, out var member) && room.ActiveMatchId == match.Id && member.Seat >= 0;
}

/// <summary>接收已经回到房间的客户端发起的手动重连 RPC。</summary>
public sealed class ResumeOuterHandler : MessageRPC<C2G_ResumeBattleRequest, G2C_ResumeBattleResponse>
{
    /// <summary>回传请求关联标识及手动重连结果。</summary>
    protected override async FTask Run(Session session, C2G_ResumeBattleRequest request, G2C_ResumeBattleResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        response.RequestId = request.RequestId;
        response.ErrorCode = (uint)await MatchRecovery.ResumeBattleAsync(session, request.MatchId, request.RequestId);
    }
}

/// <summary>接收当前战斗连接请求的在线快照 RPC。</summary>
public sealed class ResyncOuterHandler : MessageRPC<C2G_GetBattleSnapshotRequest, G2C_GetBattleSnapshotResponse>
{
    /// <summary>传入客户端最后核验的帧号，并回传关联标识及在线快照结果。</summary>
    protected override async FTask Run(Session session, C2G_GetBattleSnapshotRequest request, G2C_GetBattleSnapshotResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        response.RequestId = request.RequestId;
        response.ErrorCode = (uint)await MatchRecovery.GetBattleSnapshotAsync(session, request.MatchId, request.RequestId, request.LastVerifiedFrame);
    }
}
