using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

public sealed class CreateMatchHandler : AddressRPC<Scene, G2B_CreateMatchRequest, B2G_CreateMatchResponse>
{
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
        var match = await BattleSystem.Create(registry, request.MatchId, request.RoomId, request.GateAddress, key,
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

public sealed class QueryMatchHandler : AddressRPC<Scene, G2B_QueryMatchStatusRequest, B2G_QueryMatchStatusResponse>
{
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

public sealed class AbortMatchHandler : AddressRPC<Scene, G2B_AbortMatchStartRequest, B2G_AbortMatchStartResponse>
{
    protected override async FTask Run(Scene scene, G2B_AbortMatchStartRequest request, B2G_AbortMatchStartResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        if (scene.GetComponent<BattleRegistryComponent>() is { } registry)
        {
            long id = request.MatchId;
            var match = await BattleSystem.Queue(registry, _ => BattleSystem.Abort(registry, id));
            response.Status = (uint)match.Status;
            response.BattleAddress = match.Scene?.Address ?? 0;
        }
    }
}

public sealed class ActivateMatchHandler : AddressRPC<Scene, G2B_ActivateMatchRequest, B2G_ActivateMatchResponse>
{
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
        response.Status = (uint)await BattleSystem.Queue(registry,
            now => BattleSystem.Activate(registry, match, receivers, now));
    }
}

public sealed class BattleInputHandler : Address<BattleInputBindingComponent, C2B_BattleInput>
{
    private static readonly bool DelayOldInput = Environment.GetEnvironmentVariable("DEMO_QA_REVOKE_RACE") == "1";

    protected override async FTask Run(BattleInputBindingComponent binding, C2B_BattleInput message)
    {
        if (!DelayOldInput || message.InputSequence != 4001)
        {
            var result = BattleSystem.Accept(binding, message);
            if (DelayOldInput && message.InputSequence == 3 && result == InputDisposition.Accepted)
                Log.Info($"QA buffered input match={binding.Match.MatchId} seat={binding.Seat} version={binding.Version} target={message.TargetFrame}");
            return;
        }

        var match = binding.Match;
        var version = binding.Version;
        var seat = binding.Seat;
        var target = message.TargetFrame;
        Log.Info($"QA holding received input match={match.MatchId} seat={seat} version={version} target={target} at={match.State.CompletedFrame}");
        while (!binding.IsDisposed && binding.Enabled && match.State.CompletedFrame <= target + 30 &&
               match.Status == MatchStatus.Active)
            await match.Scene.TimerComponent.Net.WaitAsync(10);
        var disposition = BattleSystem.Accept(binding, message);
        Log.Info($"QA released received input match={match.MatchId} seat={seat} version={version} target={target} at={match.State.CompletedFrame} disposition={disposition}");
    }
}
