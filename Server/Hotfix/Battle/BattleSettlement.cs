using System.Diagnostics;
using Fantasy;
using Fantasy.Async;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>按冻结结果投递结算，Gate 确认持久化后回收单局 SubScene。</summary>
internal static class BattleSettlement
{
    private static bool _loseAck = DemoQaOptions.LoseSettlementAck;

    /// <summary>提交或重试同一终局结果。持久化确认后关闭场景，冲突时停止重试。</summary>
    public static async FTask Send(BattleMatch match, long now)
    {
        match.SettlementInFlight = true;
        try
        {
            // 每次重试都提交同一份冻结结果，让 Gate 在回包丢失后仍能按原结算确认。
            var frozen = match.Final.Value;
            var request = MakeRequest(frozen);
            var first = match.Scene.Call(match.GateAddress, request);
            bool duplicate = DemoQaOptions.ParallelSettlement && match.SettlementAttempts == 0 &&
                frozen.Outcome != Game.Battle.Core.BattleOutcome.Draw;
            using var retry = duplicate
                ? await match.Scene.Call(match.GateAddress, MakeRequest(frozen)) as G2B_SubmitMatchResultResponse
                : null;
            using var reply = await first as G2B_SubmitMatchResultResponse;
            if (duplicate && reply?.ErrorCode == 0 && retry?.ErrorCode == 0)
            {
                using var conflict = await match.Scene.Call(match.GateAddress, MakeRequest(frozen with { Hash = frozen.Hash ^ 1 }))
                    as G2B_SubmitMatchResultResponse;
                Log.Info($"QA settlement parallel match={frozen.MatchId} first={reply.Persisted} duplicate={retry.Persisted} altered={(GameError)(conflict?.ErrorCode ?? uint.MaxValue)}");
            }
            if (reply?.ErrorCode == (uint)GameError.MatchConflict)
            {
                match.SettleConflict = true;
                Log.Error($"Conflicting settlement for {match.MatchId}.");
                return;
            }

            if (reply?.ErrorCode == 0 && reply.Persisted && reply.MatchId == match.MatchId)
            {
                if (_loseAck)
                {
                    _loseAck = false;
                    Log.Info($"QA lost settlement ACK match={match.MatchId} at frame={match.State.CompletedFrame}.");
                }
                else
                {
                    // Gate 确认结果已持久化后才关闭 SubScene，根场景保留可查询的终态。
                    var scene = match.Scene;
                    long address = scene.Address;
                    await scene.Close();
                    match.Scene = null;
                    Log.Info($"Battle closed match={match.MatchId} address={address} frame={match.State.CompletedFrame}.");
                    if (DemoQaOptions.ParallelSettlement)
                    {
                        var registryScene = match.Registry.Scene;
                        using var status = await registryScene.Call(registryScene.Address,
                            new G2B_QueryMatchStatusRequest { MatchId = match.MatchId }) as B2G_QueryMatchStatusResponse;
                        Log.Info($"QA closed query match={match.MatchId} status={(MatchStatus)(status?.Status ?? 0)} address={status?.BattleAddress}");
                    }
                    return;
                }
            }
        }
        catch (Exception error)
        {
            Log.Warning($"Settlement for {match.MatchId}: {error.Message}");
        }
        finally
        {
            match.SettlementInFlight = false;
            int backoff = Math.Min(5000, 250 * (1 << Math.Min(5, match.SettlementAttempts++)));
            if (DemoQaOptions.AbortSettlement && match.SettlementAttempts == 1)
                backoff = 2800;
            match.NextSettlement = Math.Max(now, Stopwatch.GetTimestamp()) + Stopwatch.Frequency * backoff / 1000;
        }
    }

    /// <summary>把冻结终局和开局参赛名单映射到 Gate 结算 RPC。</summary>
    private static B2G_SubmitMatchResultRequest MakeRequest(MatchResult result)
    {
        var request = new B2G_SubmitMatchResultRequest
        {
            MatchId = result.MatchId, RoomId = result.RoomId, SimulationVersion = result.Config.SimulationVersion,
            MapId = result.Config.MapId, MapVersion = result.Config.MapVersion, RulesVersion = result.Config.RulesVersion,
            FinalFrame = result.FinalFrame, UpperScore = result.UpperScore, LowerScore = result.LowerScore,
            Outcome = (uint)result.Outcome, FinalHash = result.Hash
        };
        foreach (var entry in result.Roster)
            request.Roster.Add(new ResultSeat { PlayerId = entry.PlayerId, Seat = entry.Seat, Team = (uint)entry.Team });
        return request;
    }
}
