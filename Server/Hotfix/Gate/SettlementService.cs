using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Gate;
using MongoDB.Driver;

namespace Game.Server.Hotfix.Gate;

public static class SettlementService
{
    public static async FTask<GameError> Submit(Scene scene, MatchResult result)
    {
        var matches = scene.GetComponent<GateMatchesComponent>();
        if (matches == null)
            return GameError.MatchUnavailable;
        matches.Matches.TryGetValue(result.MatchId, out var known);
        if (known != null && !Matches(known, result))
            return GameError.MatchConflict;
        // 内存登记不存在时只核对持久化结果，首次发奖必须有开局登记。
        if (known == null)
            return await Commit(scene, null, result);
        if (known.SettlementCandidate is { } candidate && !SameFinal(candidate, result))
            return GameError.MatchConflict;
        // 同一局的并发提交共用一次持久化。进入此分支前已核对冻结结果一致。
        if (known.SettlementInFlight is { } pending)
        {
            Log.Info($"Settlement joined in-flight submission match={result.MatchId}");
            return await pending.Task;
        }
        if (known.Settled)
            return GameError.None;

        var completion = new TaskCompletionSource<GameError>(TaskCreationOptions.RunContinuationsAsynchronously);
        known.SettlementCandidate = result;
        known.SettlementInFlight = completion;
        try
        {
            var error = await Commit(scene, known, result);
            completion.SetResult(error);
            return error;
        }
        catch (Exception failure)
        {
            completion.SetException(failure);
            throw;
        }
        finally
        {
            known.SettlementInFlight = null;
        }
    }

    private static bool SameFinal(MatchResult first, MatchResult next)
        => first.FinalFrame == next.FinalFrame && first.UpperScore == next.UpperScore &&
           first.LowerScore == next.LowerScore && first.Outcome == next.Outcome && first.Hash == next.Hash;

    private static async FTask<GameError> Commit(Scene scene, GateMatch known, MatchResult result)
    {
        var persistence = scene.GetComponent<GatePersistence>();
        try
        {
            var receipt = await persistence.Settlements.Commit(result, known == null);
            if (receipt == null)
                return GameError.MatchUnavailable;
            if (known != null && !known.Settled)
                Publish(scene, known, result, receipt);
            return GameError.None;
        }
        catch (SettlementConflict) { return GameError.MatchConflict; }
        catch (InvalidDataException failure)
        {
            Log.Error(failure);
            return GameError.MatchConflict;
        }
        catch (Exception failure) when (failure is MongoException or TimeoutException)
        {
            Log.Warning(failure.Message);
            return GameError.DatabaseUnavailable;
        }
    }

    private static bool Matches(GateMatch known, MatchResult result)
        => known.RoomId == result.RoomId && known.Key.Equals(result.Config) &&
           known.Status is not MatchStatus.Aborted and not MatchStatus.Failed &&
           known.Roster.Select(entry => (entry.PlayerId, entry.Seat, entry.Team))
               .SequenceEqual(result.Roster.Select(entry => (entry.PlayerId, entry.Seat, entry.Team)));

    private static void Publish(Scene scene, GateMatch match, MatchResult result, SettlementReceipt receipt)
    {
        var accounts = scene.GetComponent<GateAccountComponent>();
        var rooms = scene.GetComponent<GateRoomComponent>();
        rooms.Rooms.TryGetValue(match.RoomId, out var room);
        // 只有原房仍处在这局时才重置它，迟到结算不能覆盖新开对局。
        bool sameMatch = room?.ActiveMatchId == match.Id;
        match.Settled = true;
        match.Status = MatchStatus.Finished;
        if (sameMatch)
        {
            room.ActiveMatchId = 0;
            room.Phase = RoomPhase.Waiting;
            foreach (var member in room.Members.Values)
                member.Ready = false;
        }
        foreach (var reward in receipt.Rewards)
        {
            long player = reward.Player;
            if (!accounts.Balances.TryGetValue(player, out var balance) || reward.Version > balance.Version)
                accounts.Balances[player] = new AccountBalance(reward.Balance, reward.Version);
            accounts.Current.TryGetValue(player, out var binding);
            if (binding != null)
                MatchCoordinator.RemoveRoute(binding, match.Id);
            // 金币按开局名单发放。结算页只交给仍保有原房间成员身份的玩家。
            if (sameMatch && room.Members.TryGetValue(player, out var member) && member.JoinOrder == match.JoinOrders[player])
            {
                member.PendingSettlementMatchId = match.Id;
                var view = new SettlementView { MatchId = match.Id, RoomId = room.Id, FinalFrame = result.FinalFrame,
                    UpperScore = result.UpperScore, LowerScore = result.LowerScore, PlayerOutcome = reward.Outcome,
                    RewardCoins = reward.Coins, Balance = reward.Balance, BalanceVersion = reward.Version };
                match.SettlementViews[player] = view;
                if (binding != null && !binding.Session.IsDisposed)
                    binding.Session.Send(new G2C_MatchFinished { Settlement = view.DeepCopy() });
            }
            else if (binding != null && !binding.Session.IsDisposed)
            {
                binding.Session.Send(new G2C_AccountBalanceChanged
                    { PlayerId = player, Balance = reward.Balance, BalanceVersion = reward.Version });
            }
        }
        if (sameMatch)
            RoomSystem.Commit(scene, room);
        Log.Info($"Settlement persisted and projected match={match.Id} rewards={receipt.Rewards.Length}");
    }
}

public sealed class SubmitMatchResultHandler : AddressRPC<Scene, B2G_SubmitMatchResultRequest, G2B_SubmitMatchResultResponse>
{
    protected override async FTask Run(Scene scene, B2G_SubmitMatchResultRequest request,
        G2B_SubmitMatchResultResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var roster = request.Roster.OrderBy(entry => entry.Seat).ToArray();
        uint expected = request.UpperScore == request.LowerScore ? 3u : request.UpperScore > request.LowerScore ? 1u : 2u;
        if (request.MatchId <= 0 || request.RoomId <= 0 || request.FinalFrame is < 91 or > 9090 ||
            request.UpperScore > 300 || request.LowerScore > 300 || request.Outcome != expected ||
            (request.FinalFrame < 9090 && request.UpperScore != 0 && request.LowerScore != 0) ||
            roster.Length is < 2 or > 6 || roster.Any(entry => entry.Seat >= 6 || entry.PlayerId <= 0 ||
                entry.Team != (entry.Seat < 3 ? 1u : 2u)) || roster.Select(entry => entry.PlayerId).Distinct().Count() != roster.Length ||
            roster.Select(entry => entry.Seat).Distinct().Count() != roster.Length ||
            roster[0].Team == roster[^1].Team)
        {
            response.ErrorCode = (uint)GameError.InvalidRequest;
            return;
        }

        var config = new BattleConfigKey(request.SimulationVersion, request.MapId, request.MapVersion, request.RulesVersion);
        var frozen = roster.Select(entry => new FrozenSeat(entry.PlayerId, (byte)entry.Seat, (Team)entry.Team, 0)).ToArray();
        var result = new MatchResult(request.MatchId, request.RoomId, config, request.FinalFrame, (ushort)request.UpperScore,
            (ushort)request.LowerScore, (BattleOutcome)request.Outcome, request.FinalHash, frozen);
        var error = await SettlementService.Submit(scene, result);
        response.ErrorCode = (uint)error;
        response.Persisted = error == GameError.None;
    }
}

public sealed class CloseSettlementHandler : MessageRPC<C2G_CloseSettlementRequest, G2C_CloseSettlementResponse>
{
    protected override async FTask Run(Session session, C2G_CloseSettlementRequest request,
        G2C_CloseSettlementResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var arguments = new RoomRequest(request.RoomId, Value: request.MatchId);
        if (!RoomSystem.TryBegin(session, RoomOperation.CloseSettlement, request.RequestId, arguments,
                out var rooms, out _, out var key, out var result))
        {
            response.ErrorCode = (uint)result.Error;
            response.Room = result.View;
            return;
        }

        var error = GameError.RoomContextChanged;
        Room room = null;
        if (rooms.Memberships.TryGetValue(key.PlayerId, out var member) &&
            RoomSystem.TryMember(rooms, key.PlayerId, request.RoomId, member.JoinOrder, out room, out var row) &&
            row.PendingSettlementMatchId == request.MatchId && request.MatchId > 0)
        {
            row.PendingSettlementMatchId = 0;
            RoomSystem.Commit(session.Scene, room);
            error = GameError.None;
        }
        result = RoomSystem.Complete(rooms, key, arguments, error, room);
        response.ErrorCode = (uint)result.Error;
        response.Room = result.View;
        await FTask.CompletedTask;
    }
}
