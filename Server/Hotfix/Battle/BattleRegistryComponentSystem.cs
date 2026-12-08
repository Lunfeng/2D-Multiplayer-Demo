using System.Diagnostics;
using Fantasy;
using Fantasy.Async;
using Fantasy.Entitas.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;

namespace Game.Server.Hotfix.Battle;

/// <summary>登记 Battle Root 对局，并在同一调度线程依序提交控制、逻辑帧和结算重试。</summary>
public static class BattleRegistryComponentSystem
{
    /// <summary>启动 Root 的唯一调度定时器。单局 SubScene 由 Root 驱动。</summary>
    public static void StartTimer(this BattleRegistryComponent registry)
    {
        registry.TimerId = registry.Scene.TimerComponent.Net.RepeatedTimer(10, () => registry.Tick(Stopwatch.GetTimestamp()));
        Log.Info($"Battle registry timer started scene={registry.Scene.SceneConfigId} timer={registry.TimerId}");
    }

    /// <summary>先清空当前定时器 ID。Root 销毁可能已经释放 TimerComponent，此时其调度器已清理全部任务。</summary>
    public static void StopTimer(this BattleRegistryComponent registry)
    {
        long timerId = registry.TimerId;
        registry.TimerId = 0;
        if (timerId == 0)
            return;

        var timer = registry.Scene?.TimerComponent;
        if (timer is { IsDisposed: false })
            timer.Net.Remove(timerId);
        Log.Info($"Battle registry timer stopped scene={registry.Scene?.SceneConfigId} timer={timerId}");
    }

    /// <summary>为匹配的创建请求返回同一登记和 SubScene。先登记 Creating，使并发重试可等待同一创建结果。</summary>
    public static async FTask<BattleMatch> CreateMatchAsync(this BattleRegistryComponent registry, long id, long room, long gate,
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
                    BattleSystem.Bind(match, player.Seat, player.SessionVersion);
            match.Status = MatchStatus.Created;
            Log.Info($"Battle created match={id} address={scene.Address} roster={mask:x2}");
        }
        catch (Exception error)
        {
            Log.Error(error);
            if (match.Status != MatchStatus.Aborted)
                match.Status = MatchStatus.Failed;
            await BattleSystem.CloseScene(match);
        }
        finally
        {
            match.Creation.TrySetResult(true);
        }
        return match;
    }

    /// <summary>排队等待下一个帧边界处理控制。排队者获得该控制操作自己的结果或异常。</summary>
    public static Task<T> EnqueueControl<T>(this BattleRegistryComponent registry, Func<long, T> apply)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        registry.Controls.Enqueue(now =>
        {
            try { done.SetResult(apply(now)); }
            catch (Exception error) { done.SetException(error); }
        });
        return done.Task;
    }

    /// <summary>激活已创建的唯一对局。先发送第 0 帧快照，再启用对应版本输入和后续广播。</summary>
    public static MatchStatus Activate(this BattleRegistryComponent registry, BattleMatch match, StartReceiver[] receivers, long now)
    {
        if (match.Status != MatchStatus.Created)
            return match.Status;
        long activatedAtMs = Fantasy.Helper.TimeHelper.Now;
        int tickRate = match.Config.Rules.TickRate;
        match.StartAtMs = activatedAtMs + ((match.State.LastPrepareFrame + 1L) * 1000 + tickRate - 1) / tickRate;
        match.EndAtMs = activatedAtMs + (match.State.LastBattleFrame * 1000L + tickRate - 1) / tickRate;
        BattleSystem.CaptureSyncState(match);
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
            BattleSystem.PushSnapshot(match, seat, receiver.GateSessionAddress, SnapshotPurpose.Start, 0);
            binding.Enabled = true;
            runtime.Receiver = new BattleReceiver(receiver.GateSessionAddress, binding.Version, 1);
        }
        match.ActivatedAt = now;
        match.Status = MatchStatus.Active;
        registry.Active.Add(match.MatchId);
        Log.Info($"Battle activated match={match.MatchId} frame=0 hash={match.SyncHash:x16}");
        return match.Status;
    }

    /// <summary>提交幂等中止。先到中止会留下终态，已激活时沿用原对局。</summary>
    public static BattleMatch Abort(this BattleRegistryComponent registry, long id)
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
                registry.Scene.ThreadSynchronizationContext.Post(() => BattleSystem.CloseScene(match).Coroutine());
        }
        return match;
    }

    /// <summary>用单调时钟计算 30 Hz 的应完成帧，按比赛上限限制结果。</summary>
    private static int Due(long elapsed, long frequency, int maximum)
    {
        if (elapsed <= 0)
            return 0;
        long seconds = elapsed / frequency;
        if (seconds >= (maximum + 29) / 30)
            return maximum;
        return (int)Math.Min(maximum, seconds * 30 + elapsed % frequency * 30 / frequency);
    }

    /// <summary>完成本轮控制后补到期逻辑帧，再尝试投递已冻结的结算。</summary>
    public static void Tick(this BattleRegistryComponent registry, long now)
    {
        // 捕获队列长度，执行时新排入的控制需等下一次唤醒。
        int controls = registry.Controls.Count;
        while (controls-- > 0)
            registry.Controls.Dequeue()(now);

        foreach (long id in registry.Active.ToArray())
        {
            var match = registry.Matches[id];
            long elapsed = now - match.ActivatedAt;
            int due = Due(elapsed, Stopwatch.Frequency, match.State.LastBattleFrame);
            // 每次唤醒最多补四帧，剩余积压留到下一次。确认帧保持连续。
            int advance = Math.Min(4, due - match.State.CompletedFrame);
            while (advance-- > 0 && match.Status == MatchStatus.Active)
                BattleSystem.Advance(registry, match);
        }

        foreach (var match in registry.Matches.Values.ToArray())
            if (match.Status == MatchStatus.Finished && match.Scene != null && !match.SettlementInFlight &&
                !match.SettleConflict && now >= match.NextSettlement)
                BattleSettlement.Send(match, now).Coroutine();
    }
}

/// <summary>在 Battle Root 注册表销毁时停止它拥有的调度定时器。</summary>
public sealed class BattleRegistryComponentDestroySystem : DestroySystem<BattleRegistryComponent>
{
    /// <summary>持有 ID 时撤销计时任务，并清空注册表的 ID。</summary>
    protected override void Destroy(BattleRegistryComponent registry) => registry.StopTimer();
}
