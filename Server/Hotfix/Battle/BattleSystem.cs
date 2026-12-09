using Fantasy;
using Fantasy.Async;
using Game.Battle.Core;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>管理单局输入绑定、权威帧发送。</summary>
public static class BattleSystem
{
    /// <summary>推进一个逻辑帧，依次消费输入、模拟、计算哈希、广播和冻结终局。</summary>
    public static void Advance(BattleRegistryComponent registry, BattleMatch match, BattleFrameTiming timing)
    {
        var commands = timing == BattleFrameTiming.TimeExpired
            ? new FrameCommands(match.State.CompletedFrame + 1, 0, timing)
            : ConsumeInputs(match, timing);
        BattleSimulation.Step(match.State, match.Config, commands, match.Events);
        match.PendingRetireMask = 0;
        CaptureSyncState(match);
        BroadcastFrame(match);
        if (match.State.Phase == BattlePhase.Finished)
            FreezeResult(registry, match, timing == BattleFrameTiming.TimeExpired
                ? BattleFinishReason.TimeExpired : BattleFinishReason.ScoreDepleted);
    }

    /// <summary>取出下一帧有效绑定的输入和退场位。缺失、撤销和退场座位按空操作推进。</summary>
    private static FrameCommands ConsumeInputs(BattleMatch match, BattleFrameTiming timing)
    {
        int frame = match.State.CompletedFrame + 1;
        Span<FrameInput> inputs = stackalloc FrameInput[6];
        // 缺失输入默认为无操作。以下只采用当前仍有效的绑定所提交的输入。
        inputs.Clear();
        for (int seat = 0; seat < 6; seat++)
        {
            var player = match.Players[seat];
            if (player == null)
                continue;

            if (player.ReceiverAddress == 0)
                continue;

            var input = player.PendingInput;
            inputs[seat] = input;
            player.PendingInput = new FrameInput(input.MoveX, input.MoveY, input.AimX, input.AimY,
                input.Fire & FireButtons.Held, false);
        }

        return new FrameCommands(frame, match.PendingRetireMask, timing,
            inputs[0], inputs[1], inputs[2], inputs[3], inputs[4], inputs[5]);
    }

    /// <summary>生成帧末快照，所有接收者共用。</summary>
    internal static void CaptureSyncState(BattleMatch match)
    {
        var state = match.State;
        var sync = new BattleFrameState
        {
            MatchId = state.MatchId, CompletedFrame = state.CompletedFrame,
            SceneKey = match.Config.SceneKey,
            StartAtMs = match.StartAtMs, EndAtMs = match.EndAtMs,
            Phase = (uint)state.Phase, Outcome = (uint)state.Outcome,
            RosterMask = state.RosterMask, RetiredMask = state.RetiredMask,
            UpperScore = state.UpperScore, LowerScore = state.LowerScore, MaxHealth = (uint)match.Config.Rules.MaxHealth
        };
        for (int seat = 0; seat < match.Players.Length; seat++)
        {
            var player = state.GetPlayer(seat);
            sync.Players.Add(new BattleFramePlayerState
            {
                PositionX = player.Position.XRaw, PositionY = player.Position.YRaw,
                FacingX = player.Facing.XRaw, FacingY = player.Facing.YRaw,
                Health = player.Health, RespawnFrame = player.RespawnFrame, HeldPickup = (uint)player.HeldPickup
            });
        }
        for (int i = 0; i < state.BulletCount; i++)
        {
            var bullet = state.GetBullet(i);
            sync.Bullets.Add(new BattleFrameBulletState
            {
                Id = bullet.Id, PositionX = bullet.Position.XRaw, PositionY = bullet.Position.YRaw
            });
        }
        for (int i = 0; i < state.PickupCount; i++)
        {
            var pickup = state.GetPickup(i);
            sync.Pickups.Add(new BattleFramePickupState
            {
                Id = pickup.Id, Kind = (uint)pickup.Kind,
                PositionX = pickup.Position.XRaw, PositionY = pickup.Position.YRaw
            });
        }
        match.SyncState = sync;
    }

    /// <summary>发送当前权威状态。开局和重连发帧时省略表现事件。</summary>
    internal static void SendFrame(BattleMatch match, long address, bool includeEvents = false)
    {
        var packet = new B2C_BattleFrame { State = match.SyncState };
        if (includeEvents)
        {
            foreach (var item in match.Events)
                packet.Events.Add(new BattlePresentationEvent
                {
                    Kind = (uint)item.Kind, Seat = item.Seat, TargetSeat = item.TargetSeat, ObjectId = item.ObjectId,
                    PointId = item.PointId, Pickup = (uint)item.Pickup, Amount = item.Amount, Health = item.Health,
                    UpperScore = item.UpperScore, LowerScore = item.LowerScore, Outcome = (uint)item.Outcome
                });
        }
        match.Scene.Send(address, packet);
    }

    /// <summary>向当前已启用的会话广播本帧。</summary>
    private static void BroadcastFrame(BattleMatch match)
    {
        foreach (var player in match.Players)
            if (player is { ReceiverAddress: not 0 })
                SendFrame(match, player.ReceiverAddress, includeEvents: true);
    }

    /// <summary>最后一帧广播后冻结一次结果，停止推进并等待结算回执。</summary>
    private static void FreezeResult(BattleRegistryComponent registry, BattleMatch match, BattleFinishReason finishReason)
    {
        // 最后一帧先广播，再冻结结果并停止逻辑推进。持久化回执到达后再回收 SubScene。
        match.Status = MatchStatus.Finished;
        var result = new MatchResult(match.MatchId, match.RoomId, match.State.UpperScore, match.State.LowerScore,
            match.State.Outcome, finishReason, match.GetRoster().ToArray());
        foreach (var player in match.Players)
            player?.DropBinding();

        Log.Info($"Battle finished match={match.MatchId} frame={match.State.CompletedFrame}");
        Send(registry, match, result).Coroutine();
    }

    /// <summary>提交一次冻结结果，收到持久化确认后关闭场景。</summary>
    public static async FTask Send(BattleRegistryComponent registry, BattleMatch match, MatchResult result)
    {
        var scene = match.Scene;
        using var reply = await scene.Call(match.GateAddress, MakeRequest(result))
            as G2B_SubmitMatchResultResponse;
        if (reply?.ErrorCode != 0 || !reply.Persisted || reply.MatchId != match.MatchId)
            return;

        long address = scene.Address;
        await registry.CloseMatchAsync(match);
        Log.Info($"Battle closed match={match.MatchId} address={address} frame={match.State.CompletedFrame}.");
    }

    /// <summary>把冻结终局和开局参赛名单映射到 Gate 结算 RPC。</summary>
    private static B2G_SubmitMatchResultRequest MakeRequest(MatchResult result)
    {
        var request = new B2G_SubmitMatchResultRequest
        {
            MatchId = result.MatchId,
            RoomId = result.RoomId,
            UpperScore = result.Blue,
            LowerScore = result.Red,
            Outcome = (uint)result.Outcome,
            FinishReason = (uint)result.FinishReason
        };
        foreach (var entry in result.Roster)
            request.Roster.Add(new ResultSeat { PlayerId = entry.PlayerId, Seat = entry.Seat, Team = (uint)entry.Team });
        return request;
    }
}
