using Fantasy;
using Fantasy.Async;
using Fantasy.Network.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using static Game.Server.Hotfix.Battle.BattleRecovery;

namespace Game.Server.Hotfix.Battle;

/// <summary>保存帧边界返回的输入地址及回包前复核结果。</summary>
internal readonly record struct BattleResumeResult(long InputAddress, bool IsCurrent);

/// <summary>提交单局的会话恢复、撤销和退场操作。</summary>
internal static class BattleRecovery
{
    /// <summary>从 SubScene 取得匹配对局身份的单局状态。</summary>
    private static BattleMatch Linked(Scene scene, long id)
    {
        var match = scene.GetComponent<BattleMatchLinkComponent>()?.Match;
        return match?.MatchId == id ? match : null;
    }

    /// <summary>禁用并销毁输入实体，再清空旧版本接收信息和未来输入。</summary>
    private static void Drop(BattleSeat seat)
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

    /// <summary>匹配玩家后在帧边界换绑，先发当前快照，再启用后续确认和输入。</summary>
    public static async FTask<BattleResumeResult?> ResumeAsync(Scene scene, long matchId, long playerId, ulong version, long address, ulong requestId)
    {
        var match = Linked(scene, matchId);
        var participant = match?.Roster.FirstOrDefault(entry => entry.PlayerId == playerId);
        if (!participant.HasValue || participant.Value.PlayerId <= 0)
            return null;

        var seat = participant.Value.Seat;
        var result = await match.Registry.EnqueueControl(_ =>
        {
            var runtime = match.Seats[seat];
            if (match.Status != MatchStatus.Active || version == 0 || requestId == 0 ||
                address == 0 || (match.LeftMask & (1 << seat)) != 0 ||
                runtime.RevokedVersions.Contains(version) || version < runtime.HighestVersion)
                return 0L;
            var binding = runtime.Binding;
            if (binding == null && version == runtime.HighestVersion)
                return 0L;
            if (binding == null || binding.Version != version)
                binding = BattleSystem.Bind(match, seat, version);
            if (runtime.Receiver.Address != 0 && runtime.Receiver.Address != address)
                return 0L;
            // 快照包含当前帧末状态，重新登记的接收者从下一帧开始接收确认。
            BattleSystem.PushSnapshot(match, seat, address, SnapshotPurpose.Resume, requestId);
            binding.Enabled = true;
            runtime.Receiver = new BattleReceiver(address, version, match.State.CompletedFrame + 1);
            return binding.Address;
        });
        // 调度后再次确认本次地址仍在使用，避免成功回复已被撤销的旧绑定。
        bool isCurrent = result != 0 && match.Seats[seat].Binding?.Address == result && match.Status == MatchStatus.Active;
        return new BattleResumeResult(result, isCurrent);
    }

    /// <summary>在帧边界复用当前绑定和已缓冲输入，快照后从下一帧开始发送确认。</summary>
    public static async FTask<int?> GetSnapshotAsync(Scene scene, long matchId, long playerId, ulong version, long address, ulong requestId, int lastVerifiedFrame)
    {
        var match = Linked(scene, matchId);
        var participant = match?.Roster.FirstOrDefault(entry => entry.PlayerId == playerId);
        if (!participant.HasValue || participant.Value.PlayerId <= 0)
            return null;

        var seat = participant.Value.Seat;
        return await match.Registry.EnqueueControl(_ =>
        {
            var current = match.Seats[seat];
            if (match.Status != MatchStatus.Active || requestId == 0 ||
                current.Binding is not { Enabled: true } binding || binding.Version != version ||
                current.Receiver.Address != address ||
                lastVerifiedFrame < 0 || lastVerifiedFrame > match.State.CompletedFrame)
                return -1;
            // 在线恢复复用当前绑定和输入缓冲，只更新该接收者从哪一帧继续接收。
            BattleSystem.PushSnapshot(match, seat, address, SnapshotPurpose.Resync, requestId);
            current.Receiver = current.Receiver with { SendFromFrame = match.State.CompletedFrame + 1 };
            return match.State.CompletedFrame;
        });
    }

    /// <summary>在帧边界撤销指定版本，旧撤销不能清除新会话绑定和输入。</summary>
    public static async FTask<bool> RevokeAsync(Scene scene, long matchId, long playerId, ulong version)
    {
        var match = Linked(scene, matchId);
        var participant = match?.Roster.FirstOrDefault(entry => entry.PlayerId == playerId);
        if (!participant.HasValue || participant.Value.PlayerId <= 0)
            return false;

        var seat = participant.Value.Seat;
        return await match.Registry.EnqueueControl(_ =>
        {
            var runtime = match.Seats[seat];
            if (version >= runtime.HighestVersion)
                runtime.RevokedVersions.Add(version);
            // 只清理明确撤销的版本，较早会话的回调不能移除较新的绑定。
            if (runtime.Binding?.Version == version)
                Drop(runtime);
            if (DemoQaOptions.RevokeRace)
                Log.Info($"QA revoke match={match.MatchId} seat={seat} version={version} at={match.State.CompletedFrame} current={runtime.Binding?.Version ?? 0} pending={runtime.Inputs.Count(slot => slot.Frame > 0)}");
            return true;
        });
    }

    /// <summary>安排下一帧退场，重复请求返回首次登记的退场帧。</summary>
    public static async FTask<int?> LeaveAsync(Scene scene, long matchId, long playerId)
    {
        var match = Linked(scene, matchId);
        var participant = match?.Roster.FirstOrDefault(entry => entry.PlayerId == playerId);
        if (!participant.HasValue || participant.Value.PlayerId <= 0)
            return null;

        var seat = participant.Value.Seat;
        return await match.Registry.EnqueueControl(_ =>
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

/// <summary>匹配玩家后在帧边界换绑，先发当前快照，再启用后续确认和输入。</summary>
public sealed class ResumeBattleHandler : AddressRPC<Scene, G2B_ResumeBattleRequest, B2G_ResumeBattleResponse>
{
    /// <summary>读取 RPC 字段并映射 Battle 恢复结果。</summary>
    protected override async FTask Run(Scene scene, G2B_ResumeBattleRequest request, B2G_ResumeBattleResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var result = await ResumeAsync(scene, request.MatchId, request.PlayerId, request.SessionVersion, request.GateSessionAddress, request.RequestId);
        if (!result.HasValue)
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }

        response.RequestId = request.RequestId;
        response.SessionVersion = request.SessionVersion;
        response.InputAddress = result.Value.InputAddress;
        if (!result.Value.IsCurrent)
            response.ErrorCode = (uint)GameError.MatchUnavailable;
    }
}

/// <summary>在帧边界复用当前绑定和已缓冲输入，快照后从下一帧开始发送确认。</summary>
public sealed class GetBattleSnapshotHandler : AddressRPC<Scene, G2B_GetBattleSnapshotRequest, B2G_GetBattleSnapshotResponse>
{
    /// <summary>读取 RPC 字段并映射 Battle 恢复结果。</summary>
    protected override async FTask Run(Scene scene, G2B_GetBattleSnapshotRequest request, B2G_GetBattleSnapshotResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var frame = await GetSnapshotAsync(scene, request.MatchId, request.PlayerId, request.SessionVersion, request.GateSessionAddress, request.RequestId, request.LastVerifiedFrame);
        if (!frame.HasValue)
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }

        response.RequestId = request.RequestId;
        response.CompletedFrame = frame.Value;
        if (frame.Value < 0)
            response.ErrorCode = (uint)GameError.MatchUnavailable;
    }
}

/// <summary>在帧边界撤销指定版本，旧撤销不能清除新会话绑定和输入。</summary>
public sealed class RevokeBattleBindingHandler : AddressRPC<Scene, G2B_RevokeBattleBindingRequest, B2G_RevokeBattleBindingResponse>
{
    /// <summary>读取 RPC 字段并映射 Battle 恢复结果。</summary>
    protected override async FTask Run(Scene scene, G2B_RevokeBattleBindingRequest request, B2G_RevokeBattleBindingResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        if (!await RevokeAsync(scene, request.MatchId, request.PlayerId, request.SessionVersion))
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }

        response.PlayerId = request.PlayerId;
        response.SessionVersion = request.SessionVersion;
    }
}

/// <summary>安排下一帧退场，重复请求返回首次登记的退场帧。</summary>
public sealed class LeaveBattleHandler : AddressRPC<Scene, G2B_LeaveBattleRequest, B2G_LeaveBattleResponse>
{
    /// <summary>读取 RPC 字段并映射 Battle 恢复结果。</summary>
    protected override async FTask Run(Scene scene, G2B_LeaveBattleRequest request, B2G_LeaveBattleResponse response, Action reply)
    {
        response.MatchId = request.MatchId;
        var frame = await LeaveAsync(scene, request.MatchId, request.PlayerId);
        if (!frame.HasValue)
        {
            response.ErrorCode = (uint)GameError.MatchUnavailable;
            return;
        }

        response.PlayerId = request.PlayerId;
        response.RetireFrame = frame.Value;
    }
}
