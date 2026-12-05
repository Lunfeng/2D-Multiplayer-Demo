using Fantasy;
using Fantasy.Async;
using Fantasy.Entitas;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>管理单局输入绑定、帧确认和状态快照。</summary>
public static class BattleSystem
{
    /// <summary>为指定座位安装会话版本，并清空旧版本输入和接收地址。</summary>
    public static BattleInputBindingComponent Bind(BattleMatch match, byte seat, ulong version)
    {
        var runtime = match.Seats[seat];
        var previous = runtime.Binding;
        if (previous != null)
        {
            previous.Enabled = false;
            previous.Dispose();
        }
        Array.Clear(runtime.Inputs);
        runtime.Receiver = default;
        var binding = Entity.Create<BattleInputBindingComponent>(match.Scene, false, true);
        binding.Match = match;
        binding.Seat = seat;
        binding.Version = version;
        runtime.Binding = binding;
        runtime.HighestVersion = version;
        return binding;
    }

    /// <summary>取走单局的场景引用并关闭场景，使重复清理复用同一关闭状态。</summary>
    public static async FTask CloseScene(BattleMatch match)
    {
        var scene = match.Scene;
        match.Scene = null;
        if (scene != null)
            await scene.Close();
    }

    /// <summary>发送当前帧末快照。开局或恢复必须先发送快照，接收方才能从下一帧连续验证。</summary>
    public static void PushSnapshot(BattleMatch match, byte seat, long address, SnapshotPurpose purpose, ulong request,
        byte[] bytes = null)
    {
        match.Scene.Send(address, new B2C_BattleSnapshot
        {
            MatchId = match.MatchId, CompletedFrame = match.State.CompletedFrame, StateHash = match.Hash,
            Purpose = (uint)purpose, LocalSeat = seat, RequestId = request, StateBytes = bytes ?? BattleStateCodec.Encode(match.State)
        });
    }

    /// <summary>推进一个逻辑帧，依次消费输入、模拟、计算哈希、广播和冻结终局。</summary>
    public static ConfirmedFrame Advance(BattleRegistryComponent registry, BattleMatch match)
    {
        var commands = ConsumeInputs(match);
        BattleSimulation.Step(match.State, match.Config, commands, match.Events);
        match.Hash = BattleStateCodec.ComputeHash(match.State);
        BroadcastFrame(match, commands);
        if (match.State.Phase == BattlePhase.Finished)
            FreezeResult(registry, match, commands.Frame);
        return new ConfirmedFrame(match.MatchId, commands, match.Hash);
    }

    /// <summary>取出下一帧有效绑定的输入和退场位。缺失、撤销和退场座位按空操作推进。</summary>
    private static FrameCommands ConsumeInputs(BattleMatch match)
    {
        int frame = match.State.CompletedFrame + 1;
        byte retiring = match.PendingRetireMask;
        match.PendingRetireMask = 0;
        Span<FrameInput> inputs = stackalloc FrameInput[6];
        // 缺失输入默认为无操作。以下只采用当前仍有效的绑定所提交的输入。
        inputs.Clear();
        for (int seat = 0; seat < 6; seat++)
        {
            var runtime = match.Seats[seat];
            int index = frame % runtime.Inputs.Length;
            var buffered = runtime.Inputs[index];
            if (buffered.Frame != frame)
                continue;
            runtime.Inputs[index] = default;
            if ((retiring & (1 << seat)) == 0 && runtime.Binding is { Enabled: true } binding &&
                binding.Version == buffered.Version)
                inputs[seat] = buffered.Input;
        }

        return new FrameCommands(frame, new FrameInputs(inputs[0], inputs[1], inputs[2], inputs[3], inputs[4], inputs[5]), retiring);
    }

    /// <summary>向已收取快照且会话版本仍有效的接收者发送本帧确认。</summary>
    private static void BroadcastFrame(BattleMatch match, FrameCommands commands)
    {
        int frame = commands.Frame;
        foreach (var seat in match.Seats)
        {
            var receiver = seat.Receiver;
            if (receiver.Address == 0 || frame < receiver.SendFromFrame || seat.Binding?.Version != receiver.Version)
                continue;
            var packet = new B2C_BattleFrame { MatchId = match.MatchId, Frame = frame, StateHash = match.Hash,
                RetiredThisFrameMask = commands.RetiredThisFrameMask };
            for (int index = 0; index < 6; index++)
                packet.Inputs.Add(BattleWire.Pack(commands.Inputs[index]));
            match.Scene.Send(receiver.Address, packet);
        }
    }

    /// <summary>最后一帧广播后冻结一次结果，停止推进并等待结算回执。</summary>
    private static void FreezeResult(BattleRegistryComponent registry, BattleMatch match, int frame)
    {
        // 最后一帧先广播，再冻结结果并停止逻辑推进。持久化回执到达后再回收 SubScene。
        registry.Active.Remove(match.MatchId);
        match.Status = MatchStatus.Finished;
        match.Final = new MatchResult(match.MatchId, match.RoomId, match.Config.Key, frame,
            match.State.UpperScore, match.State.LowerScore, match.State.Outcome, match.Hash, match.Roster);
        foreach (var seat in match.Seats)
        {
            seat.Receiver = default;
            if (seat.Binding != null)
                seat.Binding.Enabled = false;
        }
        Log.Info($"Battle finished match={match.MatchId} frame={frame} hash={match.Hash:x16}");
    }
}
