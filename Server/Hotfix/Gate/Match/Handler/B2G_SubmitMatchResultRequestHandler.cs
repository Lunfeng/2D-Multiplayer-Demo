using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Hotfix.Gate;

namespace Game.Server.Hotfix.Gate.Match.Handler;

/// <summary>接收 Battle 的终局结算 RPC，返回持久化结果。</summary>
public sealed class B2G_SubmitMatchResultRequestHandler : AddressRPC<Scene, B2G_SubmitMatchResultRequest, G2B_SubmitMatchResultResponse>
{
    /// <summary>验证协议字段并构造冻结结果，调用结算服务后填写回执。</summary>
    protected override async FTask Run(Scene scene, B2G_SubmitMatchResultRequest request,
        G2B_SubmitMatchResultResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var roster = request.Roster.OrderBy(entry => entry.Seat).ToArray();
        uint expected = request.UpperScore == request.LowerScore ? 3u : request.UpperScore > request.LowerScore ? 1u : 2u;
        if (request.MatchId <= 0 || request.RoomId <= 0 ||
            request.UpperScore > 300 || request.LowerScore > 300 || request.Outcome != expected ||
            request.FinishReason is not ((uint)BattleFinishReason.TimeExpired or (uint)BattleFinishReason.ScoreDepleted) ||
            request.FinishReason == (uint)BattleFinishReason.ScoreDepleted && request.UpperScore != 0 && request.LowerScore != 0 ||
            roster.Length is < 2 or > 6 || roster.Any(entry => entry.Seat >= 6 || entry.PlayerId <= 0 ||
                entry.Team != (entry.Seat < 3 ? 1u : 2u)) || roster.Select(entry => entry.PlayerId).Distinct().Count() != roster.Length ||
            roster.Select(entry => entry.Seat).Distinct().Count() != roster.Length ||
            roster[0].Team == roster[^1].Team)
        {
            response.ErrorCode = (uint)GameError.InvalidRequest;
            return;
        }

        var frozen = roster.Select(entry => new FrozenSeat(entry.PlayerId, (byte)entry.Seat, (Team)entry.Team)).ToArray();
        var result = new MatchResult(request.MatchId, request.RoomId, (ushort)request.UpperScore,
            (ushort)request.LowerScore, (BattleOutcome)request.Outcome, (BattleFinishReason)request.FinishReason, frozen);
        var matches = scene.GetComponent<MatchComponent>();
        var error = matches == null ? GameError.MatchUnavailable : await matches.SettleAsync(result);
        response.ErrorCode = (uint)error;
        response.Persisted = error == GameError.None;
    }
}
