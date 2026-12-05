using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using static Game.Server.Hotfix.Battle.BattleRecovery;

namespace Game.Server.Hotfix.Battle;

internal static class BattleRecovery
{
    public static BattleMatch Linked(Scene scene, long id)
    {
        var match = scene.GetComponent<BattleMatchLinkComponent>()?.Match;
        return match?.MatchId == id ? match : null;
    }

    public static void Drop(BattleSeat seat)
    {
        if (seat.Binding != null)
        {
            seat.Binding.Enabled = false;
            seat.Binding.Dispose();
            seat.Binding = null;
        }
        seat.Receiver = default;
        Array.Clear(seat.Inputs);
    }
}

public sealed class ResumeBattleHandler : AddressRPC<Scene, G2B_ResumeBattleRequest, B2G_ResumeBattleResponse>
{
    protected override async FTask Run(Scene scene, G2B_ResumeBattleRequest request, B2G_ResumeBattleResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var match = Linked(scene, request.MatchId);
        var participant = match?.Roster.FirstOrDefault(entry => entry.PlayerId == request.PlayerId);
        if (!participant.HasValue || participant.Value.PlayerId <= 0)
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }
        var seat = participant.Value.Seat;
        var result = await BattleSystem.Queue(match.Registry, _ =>
        {
            var runtime = match.Seats[seat];
            if (match.Status != MatchStatus.Active || request.SessionVersion == 0 || request.RequestId == 0 ||
                request.GateSessionAddress == 0 || (match.LeftMask & (1 << seat)) != 0 ||
                runtime.RevokedVersions.Contains(request.SessionVersion) || request.SessionVersion < runtime.HighestVersion)
                return 0L;
            var binding = runtime.Binding;
            if (binding == null && request.SessionVersion == runtime.HighestVersion)
                return 0L;
            if (binding == null || binding.Version != request.SessionVersion)
                binding = BattleSystem.Bind(match, seat, request.SessionVersion);
            if (runtime.Receiver.Address != 0 && runtime.Receiver.Address != request.GateSessionAddress)
                return 0L;
            // 快照包含当前帧末状态，重新登记的接收者从下一帧开始接收确认。
            BattleSystem.PushSnapshot(match, seat, request.GateSessionAddress, SnapshotPurpose.Resume, request.RequestId);
            binding.Enabled = true;
            runtime.Receiver = new BattleReceiver(request.GateSessionAddress, request.SessionVersion, match.State.CompletedFrame + 1);
            return binding.Address;
        });
        response.SessionVersion = request.SessionVersion;
        response.RequestId = request.RequestId;
        response.InputAddress = result;
        if (result == 0 || match.Seats[seat].Binding?.Address != result || match.Status != MatchStatus.Active)
            response.ErrorCode = (uint)GameError.MatchUnavailable;
    }
}

public sealed class GetBattleSnapshotHandler : AddressRPC<Scene, G2B_GetBattleSnapshotRequest, B2G_GetBattleSnapshotResponse>
{
    protected override async FTask Run(Scene scene, G2B_GetBattleSnapshotRequest request, B2G_GetBattleSnapshotResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var match = Linked(scene, request.MatchId);
        var participant = match?.Roster.FirstOrDefault(entry => entry.PlayerId == request.PlayerId);
        if (!participant.HasValue || participant.Value.PlayerId <= 0)
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }
        var seat = participant.Value.Seat;
        response.RequestId = request.RequestId;
        int result = await BattleSystem.Queue(match.Registry, _ =>
        {
            var current = match.Seats[seat];
            if (match.Status != MatchStatus.Active || request.RequestId == 0 ||
                current.Binding is not { Enabled: true } binding || binding.Version != request.SessionVersion ||
                current.Receiver.Address != request.GateSessionAddress ||
                request.LastVerifiedFrame < 0 || request.LastVerifiedFrame > match.State.CompletedFrame)
                return -1;
            // 在线恢复复用当前绑定和输入缓冲，只更新该接收者从哪一帧继续接收。
            BattleSystem.PushSnapshot(match, seat, request.GateSessionAddress, SnapshotPurpose.Resync, request.RequestId);
            current.Receiver = current.Receiver with { SendFromFrame = match.State.CompletedFrame + 1 };
            return match.State.CompletedFrame;
        });
        response.CompletedFrame = result;
        if (result < 0)
            response.ErrorCode = (uint)GameError.MatchUnavailable;
    }
}

public sealed class RevokeBattleBindingHandler : AddressRPC<Scene, G2B_RevokeBattleBindingRequest, B2G_RevokeBattleBindingResponse>
{
    private static readonly bool TraceRevoke = Environment.GetEnvironmentVariable("DEMO_QA_REVOKE_RACE") == "1";

    protected override async FTask Run(Scene scene, G2B_RevokeBattleBindingRequest request, B2G_RevokeBattleBindingResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var match = Linked(scene, request.MatchId);
        var participant = match?.Roster.FirstOrDefault(entry => entry.PlayerId == request.PlayerId);
        if (!participant.HasValue || participant.Value.PlayerId <= 0)
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }
        var seat = participant.Value.Seat;
        await BattleSystem.Queue(match.Registry, _ =>
        {
            var runtime = match.Seats[seat];
            if (request.SessionVersion >= runtime.HighestVersion)
                runtime.RevokedVersions.Add(request.SessionVersion);
            // 只清理明确撤销的版本，较早会话的回调不能移除较新的绑定。
            if (runtime.Binding?.Version == request.SessionVersion)
                Drop(runtime);
            if (TraceRevoke)
                Log.Info($"QA revoke match={match.MatchId} seat={seat} version={request.SessionVersion} at={match.State.CompletedFrame} current={runtime.Binding?.Version ?? 0} pending={runtime.Inputs.Count(slot => slot.Frame > 0)}");
            return true;
        });
        response.PlayerId = request.PlayerId;
        response.SessionVersion = request.SessionVersion;
    }
}

public sealed class LeaveBattleHandler : AddressRPC<Scene, G2B_LeaveBattleRequest, B2G_LeaveBattleResponse>
{
    protected override async FTask Run(Scene scene, G2B_LeaveBattleRequest request, B2G_LeaveBattleResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var match = Linked(scene, request.MatchId);
        var participant = match?.Roster.FirstOrDefault(entry => entry.PlayerId == request.PlayerId);
        if (!participant.HasValue || participant.Value.PlayerId <= 0)
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }
        var seat = participant.Value.Seat;
        response.PlayerId = request.PlayerId;
        response.RetireFrame = await BattleSystem.Queue(match.Registry, _ =>
        {
            if (match.Status is MatchStatus.Finished or MatchStatus.Aborted or MatchStatus.Failed)
                return match.State.CompletedFrame;
            byte flag = (byte)(1 << seat);
            // 重复退场返回第一次记录的帧号，确认帧里只提交一次退场标记。
            if ((match.LeftMask & flag) != 0)
                return match.RetireFrames[seat];
            Drop(match.Seats[seat]);
            match.LeftMask |= flag;
            match.PendingRetireMask |= flag;
            int frame = match.State.CompletedFrame + 1;
            match.RetireFrames[seat] = frame;
            return frame;
        });
    }
}
