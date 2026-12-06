using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>接收 Gate 的CreateMatch RPC。</summary>
public sealed class CreateMatchHandler : AddressRPC<Scene, G2B_CreateMatchRequest, B2G_CreateMatchResponse>
{
    /// <summary>创建单局并填充有效的初始输入地址。</summary>
    protected override async FTask Run(Scene scene, G2B_CreateMatchRequest request, B2G_CreateMatchResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var registry = scene.GetComponent<BattleRegistryComponent>();
        if (registry == null || request.Roster.Count is < 2 or > 6 || request.Roster.Any(seat => seat.Seat >= 6 || seat.Team is < 1 or > 2))
        {
            response.ErrorCode = (uint)GameError.InvalidRequest;
            return;
        }

        var roster = request.Roster.OrderBy(player => player.Seat).Select(player =>
            new FrozenSeat(player.PlayerId, (byte)player.Seat, (Team)player.Team, player.InitialSessionVersion)).ToArray();
        var key = new BattleConfigKey(request.SimulationVersion, request.MapId, request.MapVersion, request.RulesVersion);
        var match = await registry.CreateMatchAsync(request.MatchId, request.RoomId, request.GateAddress, key,
            request.RandomSeed, roster);
        if (match == null)
        {
            response.ErrorCode = (uint)GameError.MatchConflict;
            return;
        }
        response.Status = (uint)match.Status;
        response.BattleAddress = match.Scene?.Address ?? 0;
        foreach (var player in match.Roster)
        {
            var binding = match.Seats[player.Seat].Binding;
            if (binding != null && !binding.IsDisposed && binding.Version == player.SessionVersion)
                response.Bindings.Add(new CreatedInputBinding
                {
                    PlayerId = player.PlayerId, Seat = player.Seat, SessionVersion = binding.Version, InputAddress = binding.Address
                });
        }
    }
}

/// <summary>接收 Gate 的QueryMatch RPC。</summary>
public sealed class QueryMatchHandler : AddressRPC<Scene, G2B_QueryMatchStatusRequest, B2G_QueryMatchStatusResponse>
{
    /// <summary>查询保留在 Battle Root 的对局状态。</summary>
    protected override async FTask Run(Scene scene, G2B_QueryMatchStatusRequest request, B2G_QueryMatchStatusResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        if (scene.GetComponent<BattleRegistryComponent>() is { } registry && registry.Matches.TryGetValue(request.MatchId, out var match))
        {
            response.Status = (uint)match.Status;
            response.BattleAddress = match.Scene?.Address ?? 0;
        }
        await FTask.CompletedTask;
    }
}

/// <summary>接收 Gate 的AbortMatch RPC。</summary>
public sealed class AbortMatchHandler : AddressRPC<Scene, G2B_AbortMatchStartRequest, B2G_AbortMatchStartResponse>
{
    /// <summary>将中止排到下一次调度的帧边界。</summary>
    protected override async FTask Run(Scene scene, G2B_AbortMatchStartRequest request, B2G_AbortMatchStartResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        if (scene.GetComponent<BattleRegistryComponent>() is { } registry)
        {
            long id = request.MatchId;
            var match = await registry.EnqueueControl(_ => registry.Abort(id));
            response.Status = (uint)match.Status;
            response.BattleAddress = match.Scene?.Address ?? 0;
        }
    }
}

/// <summary>接收 Gate 的ActivateMatch RPC。</summary>
public sealed class ActivateMatchHandler : AddressRPC<Scene, G2B_ActivateMatchRequest, B2G_ActivateMatchResponse>
{
    /// <summary>提交激活及可接收第 0 帧快照的会话列表。</summary>
    protected override async FTask Run(Scene scene, G2B_ActivateMatchRequest request, B2G_ActivateMatchResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var match = scene.GetComponent<BattleMatchLinkComponent>()?.Match;
        if (match == null || match.MatchId != request.MatchId)
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }
        var receivers = request.Receivers.Take(6).Select(receiver => new StartReceiver
        {
            PlayerId = receiver.PlayerId, SessionVersion = receiver.SessionVersion, GateSessionAddress = receiver.GateSessionAddress
        }).ToArray();
        var registry = match.Registry;
        response.Status = (uint)await registry.EnqueueControl(
            now => registry.Activate(match, receivers, now));
    }
}

/// <summary>将客户端战斗输入交给消息路由命中的座位绑定。</summary>
public sealed class BattleInputHandler : Address<BattleInputBindingComponent, C2B_BattleInput>
{
    /// <summary>提交战斗输入，采用结果由 Battle 确认帧提供。</summary>
    protected override async FTask Run(BattleInputBindingComponent binding, C2B_BattleInput message)
    {
        binding.AcceptInput(message);
        await FTask.CompletedTask;
    }
}
