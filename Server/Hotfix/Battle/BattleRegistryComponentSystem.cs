using System.Diagnostics;
using Fantasy;
using Fantasy.Async;
using Fantasy.Entitas.Interface;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Hotfix.Battle.Config;

namespace Game.Server.Hotfix.Battle;

/// <summary>登记 Battle Root 对局，并推进各局的逻辑帧。</summary>
public static class BattleRegistryComponentSystem
{
    /// <summary>启动 Root 的唯一调度定时器。单局 SubScene 由 Root 驱动。</summary>
    public static void StartTimer(this BattleRegistryComponent registry)
    {
        registry.TimerId = registry.Scene.TimerComponent.Net.RepeatedTimer(30, () => registry.Tick(Stopwatch.GetTimestamp()));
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

    /// <summary>只解析发送到该对局子场景的控制请求。</summary>
    internal static BattleMatch FindMatch(this Scene scene, long matchId)
    {
        var registry = scene is SubScene { IsDisposed: false } subScene
            ? subScene.RootScene.GetComponent<BattleRegistryComponent>()
            : null;
        return registry != null && registry.Matches.TryGetValue(matchId, out var match) &&
               ReferenceEquals(match.Scene, scene) ? match : null;
    }

    /// <summary>按对局 ID 登记一次创建，重复请求直接读取当前阶段。</summary>
    public static async FTask<BattleMatch> CreateMatchAsync(this BattleRegistryComponent registry, long id, long room, long gate,
        uint seed, FrozenSeat[] roster)
    {
        if (registry.Matches.TryGetValue(id, out var existing))
            return existing;

        byte mask = 0;
        var players = new HashSet<long>();
        foreach (var entry in roster)
        {
            if (entry.Seat >= 6 || entry.PlayerId <= 0 || !players.Add(entry.PlayerId) ||
                (mask & (1 << entry.Seat)) != 0 || entry.Team != (entry.Seat < 3 ? Team.Blue : Team.Red))
                return null;
            mask |= (byte)(1 << entry.Seat);
        }
        if (id <= 0 || room <= 0 || gate == 0 || seed == 0 || (mask & 7) == 0 || (mask & 56) == 0)
            return null;

        var match = new BattleMatch { MatchId = id, RoomId = room, GateAddress = gate,
            Status = MatchStatus.Creating };
        foreach (var entry in roster)
            match.Players[entry.Seat] = new BattlePlayer { Match = match, PlayerId = entry.PlayerId, Seat = entry.Seat };
        // 先登记 Creating，保证异步创建期间同一个 ID 只有一份实例。
        registry.Matches.Add(id, match);
        try
        {
            match.Config = BattleConfigLoader.Load();
            match.State = BattleSimulation.CreateInitial(id, match.Config, mask, seed);
            var scene = await Scene.CreateSubScene(registry.Scene, registry.Scene.SceneType);
            if (scene == null)
                throw new InvalidOperationException("Battle SubScene creation returned no scene.");

            match.Scene = scene;
            foreach (var player in match.Players)
                player?.CreateBinding();
            match.Status = MatchStatus.Created;
            Log.Info($"Battle created match={id} address={scene.Address} roster={mask:x2}");
        }
        catch (Exception error)
        {
            Log.Error(error);
            match.Status = MatchStatus.Failed;
            await registry.CloseMatchAsync(match);
        }
        return match;
    }

    /// <summary>激活已创建的唯一对局。先发送第 0 帧，再启用输入和后续广播。</summary>
    public static MatchStatus Activate(this BattleMatch match, IEnumerable<StartReceiver> receivers)
    {
        if (match.Status != MatchStatus.Created)
            return match.Status;
        long activatedAtMs = Fantasy.Helper.TimeHelper.Now;
        int tickRate = match.Config.Rules.TickRate;
        match.PhaseDeadline = Stopwatch.GetTimestamp() + match.Config.Rules.PrepareFrames * Stopwatch.Frequency / tickRate;
        match.StartAtMs = activatedAtMs + match.Config.Rules.PrepareFrames * 1000L / tickRate;
        match.EndAtMs = match.StartAtMs + match.Config.Rules.BattleFrames * 1000L / tickRate;
        BattleSystem.CaptureSyncState(match);
        foreach (var receiver in receivers)
        {
            var player = match.FindPlayer(receiver.PlayerId);
            if (player?.Binding == null || receiver.GateSessionAddress == 0)
                continue;
            player.SendInitialFrame(receiver.GateSessionAddress);
        }
        match.Status = MatchStatus.Active;
        Log.Info($"Battle activated match={match.MatchId} frame=0");
        return match.Status;
    }

    /// <summary>关闭实例后释放对局登记。</summary>
    internal static async FTask CloseMatchAsync(this BattleRegistryComponent registry, BattleMatch match)
    {
        var scene = match.Scene;
        match.Scene = null;
        if (scene != null)
            await scene.Close();
        registry.Matches.Remove(match.MatchId);
    }

    /// <summary>每次唤醒为活动对局推进一帧，阶段按单调时钟截止时间切换。</summary>
    public static void Tick(this BattleRegistryComponent registry, long now)
    {
        foreach (var match in registry.Matches.Values)
        {
            if (match.Status != MatchStatus.Active)
                continue;

            var timing = BattleFrameTiming.Continue;
            if (now >= match.PhaseDeadline)
            {
                if (match.State.Phase == BattlePhase.Prepare)
                {
                    var rules = match.Config.Rules;
                    match.PhaseDeadline = now + rules.BattleFrames * Stopwatch.Frequency / rules.TickRate;
                    match.StartAtMs = Fantasy.Helper.TimeHelper.Now;
                    match.EndAtMs = match.StartAtMs + rules.BattleFrames * 1000L / rules.TickRate;
                    timing = BattleFrameTiming.StartPlaying;
                }
                else
                {
                    timing = BattleFrameTiming.TimeExpired;
                }
            }

            BattleSystem.Advance(registry, match, timing);
        }
    }
}

/// <summary>在 Battle Root 注册表销毁时停止它拥有的调度定时器。</summary>
public sealed class BattleRegistryComponentDestroySystem : DestroySystem<BattleRegistryComponent>
{
    /// <summary>持有 ID 时撤销计时任务，并清空注册表的 ID。</summary>
    protected override void Destroy(BattleRegistryComponent registry) => registry.StopTimer();
}
