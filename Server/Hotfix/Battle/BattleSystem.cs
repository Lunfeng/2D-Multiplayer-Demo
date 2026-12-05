using System.Diagnostics;
using Fantasy;
using Fantasy.Async;
using Fantasy.Entitas;
using Fantasy.Event;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

public sealed class InitializeBattle : AsyncEventSystem<OnCreateScene>
{
    protected override async FTask Handler(OnCreateScene message)
    {
        var scene = message.Scene;
        if (scene.SceneConfigId == 1002 && scene is not SubScene)
        {
            var registry = scene.AddComponent<BattleRegistryComponent>(false);
            registry.TimerId = scene.TimerComponent.Net.RepeatedTimer(10, () => BattleSystem.Wake(registry, Stopwatch.GetTimestamp()));
        }
        await FTask.CompletedTask;
    }
}

public static class BattleSystem
{
    public static async FTask<BattleMatch> Create(BattleRegistryComponent registry, long id, long room, long gate,
        BattleConfigKey key, uint seed, FrozenSeat[] roster)
    {
        if (registry.Matches.TryGetValue(id, out var existing))
        {
            if (existing.Status == MatchStatus.Aborted && existing.Config == null)
                return existing;
            if (existing.RoomId != room || existing.GateAddress != gate || existing.Seed != seed ||
                !existing.Config.Key.Equals(key) || !existing.Roster.SequenceEqual(roster))
                return null;
            if (existing.Status == MatchStatus.Creating)
                await existing.Creation.Task;
            return existing;
        }

        var config = BattleRelease.Load(out _);
        byte mask = 0;
        var players = new HashSet<long>();
        foreach (var entry in roster)
        {
            if (entry.Seat >= 6 || entry.PlayerId <= 0 || !players.Add(entry.PlayerId) ||
                (mask & (1 << entry.Seat)) != 0 || entry.Team != (entry.Seat < 3 ? Team.Upper : Team.Lower))
                return null;
            mask |= (byte)(1 << entry.Seat);
        }
        if (id <= 0 || room <= 0 || gate == 0 || seed == 0 || (mask & 7) == 0 || (mask & 56) == 0 ||
            !config.Key.Equals(key))
            return null;

        var match = new BattleMatch { MatchId = id, RoomId = room, GateAddress = gate, Config = config, Registry = registry,
            Seed = seed, Roster = roster, Status = MatchStatus.Creating };
        // 先登记 Creating，再异步创建 SubScene。重复创建请求会等待同一份登记。
        registry.Matches.Add(id, match);
        try
        {
            match.State = BattleSimulation.CreateInitial(id, config, mask, seed);
            match.Hash = BattleStateCodec.ComputeHash(match.State);
            var scene = await Scene.CreateSubScene(registry.Scene, registry.Scene.SceneType);
            if (scene == null)
                throw new InvalidOperationException("Battle SubScene creation returned no scene.");
            if (match.Status == MatchStatus.Aborted)
            {
                await scene.Close();
                return match;
            }

            match.Scene = scene;
            scene.AddComponent<BattleMatchLinkComponent>(false).Match = match;
            foreach (var player in roster)
                if (player.SessionVersion != 0)
                    Bind(match, player.Seat, player.SessionVersion);
            match.Status = MatchStatus.Created;
            Log.Info($"Battle created match={id} address={scene.Address} roster={mask:x2}");
        }
        catch (Exception error)
        {
            Log.Error(error);
            if (match.Status != MatchStatus.Aborted)
                match.Status = MatchStatus.Failed;
            await CloseScene(match);
        }
        finally
        {
            match.Creation.TrySetResult(true);
        }
        return match;
    }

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

    public static Task<T> Queue<T>(BattleRegistryComponent registry, Func<long, T> apply)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        registry.Controls.Enqueue(now =>
        {
            try { done.SetResult(apply(now)); }
            catch (Exception error) { done.SetException(error); }
        });
        return done.Task;
    }

    public static MatchStatus Activate(BattleRegistryComponent registry, BattleMatch match, StartReceiver[] receivers, long now)
    {
        if (match.Status != MatchStatus.Created)
            return match.Status;
        var snapshot = BattleStateCodec.Encode(match.State);
        foreach (var receiver in receivers)
        {
            int index = Array.FindIndex(match.Roster, player => player.PlayerId == receiver.PlayerId);
            if (index < 0 || receiver.GateSessionAddress == 0)
                continue;
            var seat = match.Roster[index].Seat;
            var runtime = match.Seats[seat];
            var binding = runtime.Binding;
            if (binding == null || binding.Version != receiver.SessionVersion ||
                runtime.RevokedVersions.Contains(binding.Version) || (match.LeftMask & (1 << seat)) != 0)
                continue;
            // 先发送第 0 帧快照，再为该会话启用输入和第 1 帧起的广播。
            PushSnapshot(match, seat, receiver.GateSessionAddress, SnapshotPurpose.Start, 0, snapshot);
            binding.Enabled = true;
            runtime.Receiver = new BattleReceiver(receiver.GateSessionAddress, binding.Version, 1);
        }
        match.ActivatedAt = now;
        match.Status = MatchStatus.Active;
        registry.Active.Add(match.MatchId);
        Log.Info($"Battle activated match={match.MatchId} frame=0 hash={match.Hash:x16}");
        return match.Status;
    }

    public static BattleMatch Abort(BattleRegistryComponent registry, long id)
    {
        if (!registry.Matches.TryGetValue(id, out var match))
        {
            // 记录早于创建请求到达的中止，使迟到的创建请求直接看到终态。
            match = new BattleMatch { MatchId = id, Status = MatchStatus.Aborted };
            registry.Matches.Add(id, match);
        }
        else if (match.Status == MatchStatus.Creating || match.Status == MatchStatus.Created)
        {
            match.Status = MatchStatus.Aborted;
            match.Creation.TrySetResult(true);
            if (match.Scene != null)
                registry.Scene.ThreadSynchronizationContext.Post(() => CloseScene(match).Coroutine());
        }
        return match;
    }

    public static async FTask CloseScene(BattleMatch match)
    {
        var scene = match.Scene;
        match.Scene = null;
        if (scene != null)
            await scene.Close();
    }

    public static void PushSnapshot(BattleMatch match, byte seat, long address, SnapshotPurpose purpose, ulong request,
        byte[] bytes = null)
    {
        match.Scene.Send(address, new B2C_BattleSnapshot
        {
            MatchId = match.MatchId, CompletedFrame = match.State.CompletedFrame, StateHash = match.Hash,
            Purpose = (uint)purpose, LocalSeat = seat, RequestId = request, StateBytes = bytes ?? BattleStateCodec.Encode(match.State)
        });
    }

    public static InputDisposition Accept(BattleInputBindingComponent binding, C2B_BattleInput message)
    {
        var match = binding.Match;
        if (match == null || !binding.Enabled)
            return InputDisposition.BindingInactive;
        var seat = match.Seats[binding.Seat];
        if (match.Status != MatchStatus.Active || !ReferenceEquals(seat.Binding, binding) ||
            (match.LeftMask & (1 << binding.Seat)) != 0)
            return InputDisposition.BindingInactive;
        if (message.MatchId != match.MatchId)
            return InputDisposition.MatchMismatch;
        int target = message.TargetFrame;
        if (target <= match.State.CompletedFrame || target > match.State.CompletedFrame + seat.Inputs.Length)
            return InputDisposition.OutOfWindow;
        if (!BattleWire.TryInput(message.Input, out var input))
            return InputDisposition.InvalidInput;
        // 槽位按帧号循环复用。同一目标帧、同一会话只采用第一份合法输入。
        int index = target % seat.Inputs.Length;
        if (seat.Inputs[index].Frame == target && seat.Inputs[index].Version == binding.Version)
            return InputDisposition.AlreadyReceived;
        seat.Inputs[index] = new InputSlot(target, message.InputSequence, binding.Version, input);
        return InputDisposition.Accepted;
    }

    public static int Due(long elapsed, long frequency, int maximum)
    {
        if (elapsed <= 0)
            return 0;
        long seconds = elapsed / frequency;
        if (seconds >= (maximum + 29) / 30)
            return maximum;
        return (int)Math.Min(maximum, seconds * 30 + elapsed % frequency * 30 / frequency);
    }

    public static void Wake(BattleRegistryComponent registry, long now)
    {
        // 在推进逻辑帧前应用这一批控制操作，使换绑、撤销、退场和快照以已完成帧为边界。
        int controls = registry.Controls.Count;
        while (controls-- > 0)
            registry.Controls.Dequeue()(now);
        foreach (long id in registry.Active.ToArray())
        {
            var match = registry.Matches[id];
            int due = Due(BattleSettlement.Elapsed(now, match.ActivatedAt), Stopwatch.Frequency, match.State.LastBattleFrame);
            // 按单调时钟计算应完成的帧。每次唤醒最多补四帧，剩余积压留到下一次。
            int advance = Math.Min(4, due - match.State.CompletedFrame);
            while (advance-- > 0 && match.Status == MatchStatus.Active)
                Advance(registry, match);
        }

        foreach (var match in registry.Matches.Values.ToArray())
            if (match.Status == MatchStatus.Finished && match.Scene != null && !match.SettlementInFlight &&
                !match.SettleConflict && now >= match.NextSettlement)
                BattleSettlement.Send(match, now).Coroutine();
    }

    public static ConfirmedFrame Advance(BattleRegistryComponent registry, BattleMatch match)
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

        var commands = new FrameCommands(frame, new FrameInputs(inputs[0], inputs[1], inputs[2], inputs[3], inputs[4], inputs[5]), retiring);
        BattleSimulation.Step(match.State, match.Config, commands, match.Events);
        match.Hash = BattleStateCodec.ComputeHash(match.State);
        foreach (var seat in match.Seats)
        {
            var receiver = seat.Receiver;
            if (receiver.Address == 0 || frame < receiver.SendFromFrame || seat.Binding?.Version != receiver.Version)
                continue;
            var packet = new B2C_BattleFrame { MatchId = match.MatchId, Frame = frame, StateHash = match.Hash,
                RetiredThisFrameMask = retiring };
            foreach (var input in inputs)
                packet.Inputs.Add(BattleWire.Pack(input));
            match.Scene.Send(receiver.Address, packet);
        }
        if (match.State.Phase == BattlePhase.Finished)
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
        return new ConfirmedFrame(match.MatchId, commands, match.Hash);
    }
}
