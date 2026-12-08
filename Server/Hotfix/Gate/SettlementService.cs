using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

/// <summary>协调结果验证、持久结算、账号余额投影和房间通知。</summary>
public static class SettlementService
{
    /// <summary>按冻结参赛名单校验终局。并发提交相同结果时等待同一持久化操作。</summary>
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

    /// <summary>比较决定结算的终局字段，拒绝同一对局的不同冻结结果。</summary>
    private static bool SameFinal(MatchResult first, MatchResult next)
        => first.FinalFrame == next.FinalFrame && first.UpperScore == next.UpperScore &&
           first.LowerScore == next.LowerScore && first.Outcome == next.Outcome && first.Hash == next.Hash;

    /// <summary>等待持久化回执，首次成功后发布 Gate 投影。无开局登记时仅查历史回执。</summary>
    private static async FTask<GameError> Commit(Scene scene, GateMatch known, MatchResult result)
    {
        var database = scene.GetComponent<GatePersistenceComponent>().Database;
        try
        {
            if (known == null)
                return await database.IsMatchComplete(result) ? GameError.None : GameError.MatchUnavailable;

            await database.RecordMatchResult(result);
            var accounts = scene.GetComponent<GateAccountComponent>();
            var rewards = new List<Reward>(result.Roster.Length);
            foreach (var player in result.Roster.OrderBy(entry => entry.PlayerId))
            {
                var gatePlayer = accounts.GetOrCreatePlayer(player.PlayerId);
                var balanceLock = gatePlayer.BalanceLock;
                long balance;
                await balanceLock.WaitAsync();
                try
                {
                    var reward = await database.ApplyReward(result, player);
                    rewards.Add(reward.Receipt);
                    balance = reward.CurrentBalance;
                    gatePlayer.Balance = balance;
                }
                finally
                {
                    balanceLock.Release();
                }

                if (gatePlayer.CurrentBinding is { } binding && !binding.Session.IsDisposed)
                    binding.Session.Send(new G2C_AccountBalanceChanged { PlayerId = player.PlayerId, Balance = balance });
            }

            await database.CompleteMatch(result.MatchId);
            Publish(scene, known, result, rewards);
            return GameError.None;
        }
        catch (SettlementConflict) { return GameError.MatchConflict; }
        catch (InvalidDataException failure)
        {
            Log.Error(failure);
            return GameError.MatchConflict;
        }
        catch (GateDatabaseException failure)
        {
            Log.Warning(failure.Message);
            return GameError.DatabaseUnavailable;
        }
    }

    /// <summary>核对结算仍属于 Gate 原登记的房间、配置和冻结名单。</summary>
    private static bool Matches(GateMatch known, MatchResult result)
        => known.RoomId == result.RoomId && known.Key.Equals(result.Config) &&
           known.Status is not MatchStatus.Aborted and not MatchStatus.Failed &&
           known.Roster.Select(entry => (entry.PlayerId, entry.Seat, entry.Team))
               .SequenceEqual(result.Roster.Select(entry => (entry.PlayerId, entry.Seat, entry.Team)));

    /// <summary>同步投影已持久化结算并下发消息。先发 MatchFinished，再广播房间版本。</summary>
    private static void Publish(Scene scene, GateMatch match, MatchResult result, List<Reward> rewards)
    {
        var accounts = scene.GetComponent<GateAccountComponent>();
        var rooms = scene.GetComponent<GateRoomComponent>();
        match.Settled = true;
        match.Status = MatchStatus.Finished;
        bool sameMatch = rooms.TryApplyMatchSettlement(match, out var room);
        foreach (var reward in rewards)
        {
            long player = reward.Player;
            accounts.TryGetBinding(player, out var binding);
            if (binding != null)
                GateBattleRoute.Remove(binding, match.Id);
            // 金币按开局名单发放。结算页只交给仍保有原房间成员身份的玩家。
            if (sameMatch && room.Members.TryGetValue(player, out var member) && member.PendingSettlementMatchId == match.Id)
            {
                var view = new SettlementView { MatchId = match.Id, RoomId = room.Id, FinalFrame = result.FinalFrame,
                    UpperScore = result.UpperScore, LowerScore = result.LowerScore, PlayerOutcome = reward.Outcome,
                    RewardCoins = reward.Coins, Balance = reward.Balance };
                match.SettlementViews[player] = view;
                if (binding != null && !binding.Session.IsDisposed)
                    binding.Session.Send(new G2C_MatchFinished { Settlement = view.DeepCopy() });
            }
        }
        if (sameMatch)
            rooms.Broadcast(room);
        Log.Info($"Settlement persisted and projected match={match.Id} rewards={rewards.Count}");
    }
}

/// <summary>接收 Battle 的终局结算 RPC，返回持久化结果。</summary>
public sealed class SubmitMatchResultHandler : AddressRPC<Scene, B2G_SubmitMatchResultRequest, G2B_SubmitMatchResultResponse>
{
    /// <summary>验证协议字段并构造冻结结果，调用结算服务后填写回执。</summary>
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
