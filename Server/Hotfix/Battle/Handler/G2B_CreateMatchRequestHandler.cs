using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle.Handler;

/// <summary>接收 Gate 的CreateMatch RPC。</summary>
public sealed class G2B_CreateMatchRequestHandler : AddressRPC<Scene, G2B_CreateMatchRequest, B2G_CreateMatchResponse>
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
            new FrozenSeat(player.PlayerId, (byte)player.Seat, (Team)player.Team)).ToArray();
        var match = await registry.CreateMatchAsync(request.MatchId, request.RoomId, request.GateAddress,
            request.RandomSeed, roster);
        if (match == null)
        {
            response.ErrorCode = (uint)GameError.MatchConflict;
            return;
        }
        response.Status = (uint)match.Status;
        response.BattleAddress = match.Scene?.Address ?? 0;
        if (match.Status != MatchStatus.Created)
            return;
        foreach (var player in match.Players)
        {
            if (player?.Binding is { IsDisposed: false } binding)
                response.Bindings.Add(new CreatedInputBinding
                {
                    PlayerId = player.PlayerId, Seat = player.Seat, InputAddress = binding.Address
                });
        }
    }
}
