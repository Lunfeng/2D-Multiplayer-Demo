using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Game.Battle.Core;
using Game.Client;
using Game.Network;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Game.Tests
{
    /// <summary>通过 KCP 和 Play Mode 验证重连、快照恢复、道具输入和会话换绑。</summary>
    public sealed class RecoveryIntegrationTests
    {
        /// <summary>验证重连快照先于 RPC 回包到达时只加载一次地图。</summary>
        [UnityTest]
        public IEnumerator ResumeSnapshotBeforeReply()
            => Await(ResumeOrder(true));

        /// <summary>验证重连回包先于快照到达时仍按同一请求配对。</summary>
        [UnityTest]
        public IEnumerator ResumeReplyBeforeSnapshot()
            => Await(ResumeOrder(false));

        /// <summary>验证确认帧出现缺口后发起在线恢复。</summary>
        [UnityTest]
        public IEnumerator MissingFrameResyncsAfterOneSecond()
            => Await(OnlineRecovery("gap"));

        /// <summary>验证在线恢复拒绝覆盖不到丢弃上限的快照。</summary>
        [UnityTest]
        public IEnumerator BufferOverflowRejectsSnapshotBelowDiscardedFrame()
            => Await(OnlineRecovery("overflow"));

        /// <summary>验证哈希首错触发恢复，第二次连续失配结束同步。</summary>
        [UnityTest]
        public IEnumerator HashMismatchRecoversOnceAndReportsASecondMismatch()
            => Await(OnlineRecovery("hash"));

        /// <summary>验证不兼容的快照产生专用版本提示。</summary>
        [UnityTest]
        public IEnumerator IncompatibleSnapshotReportsTheVersionError()
            => Await(OnlineRecovery("version"));

        /// <summary>验证恢复后的道具显示和一次按下只提交一次指令。</summary>
        [UnityTest]
        public IEnumerator ResumeRestoresHeldPickupAndAppliesOneEPress()
            => Await(PickupRecovery(false));

        /// <summary>验证恢复后属性满值时一次按键不会消耗道具。</summary>
        [UnityTest]
        public IEnumerator ResumeAtFullValueKeepsTheHeldPickup()
            => Await(PickupRecovery(true));

        /// <summary>在 Unity 测试协程中等待异步验收，超时后报告失败。</summary>
        private static IEnumerator Await(Task test)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 35;
            while (!test.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            Assert.That(test.IsCompleted, Is.True, "Recovery integration timed out.");
            test.GetAwaiter().GetResult();
        }

        /// <summary>建立两个真实 KCP 会话并分队开局，返回来宾身份。</summary>
        private static async Task<(long Match, long Player, string Account)> Start(GameConnection host, GameConnection guest)
        {
            const string endpoint = "127.0.0.1:20000";
            Assert.That(await host.Connect(endpoint), Is.True);
            Assert.That(await guest.Connect(endpoint), Is.True);
            string tag = "resume-" + Guid.NewGuid().ToString("N").Substring(0, 9);
            long owner = (await host.Login(tag + "a")).Value.PlayerId;
            long player = (await guest.Login(tag + "b")).Value.PlayerId;
            var room = (await host.Create(1)).Value;
            room = (await guest.Join(room.Number, 1)).Value;
            room = (await host.Seat(room, room.Find(owner).JoinOrder, 0, 2)).Value;
            room = (await guest.Seat(room, room.Find(player).JoinOrder, 3, 2)).Value;
            room = (await guest.Ready(room, room.Find(player).JoinOrder, true, 3)).Value;
            var started = await host.StartMatch(room, 3);
            Assert.That(started.Error, Is.EqualTo(GameError.None));
            return (started.Value.Match, player, tag + "b");
        }

        /// <summary>复制快照并替换请求 ID，构造不属于当前操作的消息。</summary>
        private static BattleSnapshot Copy(BattleSnapshot snapshot, ulong request)
            => new BattleSnapshot(snapshot.MatchId, snapshot.CompletedFrame, snapshot.StateHash, snapshot.Purpose,
                request, snapshot.LocalSeat, snapshot.StateBytes.Span);

        /// <summary>构造只篡改确认帧哈希的网络事件。</summary>
        private static ClientNetEvent CorruptHash(ClientNetEvent item)
        {
            var frame = (ConfirmedFrame)item.Payload;
            return new ClientNetEvent(item.Generation, item.Kind,
                new ConfirmedFrame(frame.MatchId, frame.Commands, frame.StateHash ^ 1));
        }

        /// <summary>等待指定条件，期间按需要推进网络事件和战斗。</summary>
        private static async Task Until(Func<bool> test, string failure, Action pump = null, int timeout = 5000)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + timeout / 1000d;
            while (!test() && Time.realtimeSinceStartupAsDouble < deadline)
            {
                pump?.Invoke();
                await Task.Yield();
            }
            Assert.That(test(), Is.True, failure);
        }

        /// <summary>按指定顺序交付补发快照与重连回包，核对进场和连续确认。</summary>
        private static async Task ResumeOrder(bool snapshotFirst)
        {
            using var host = new GameConnection();
            using var guest = new GameConnection();
            var match = await Start(host, guest);
            await Snapshot(guest, SnapshotPurpose.Start, 0);
            ulong previous = guest.Generation;
            guest.Dispose();
            Assert.That(await guest.Connect("127.0.0.1:20000"), Is.True);
            var login = await guest.Login(match.Account);
            Assert.That(login.Value.PlayerId, Is.EqualTo(match.Player));
            Assert.That(login.Value.Room.MatchId, Is.EqualTo(match.Match));
            const ulong request = 110;
            var flow = new BattleConnection(guest) { DelayLoadUntil = .65d };
            flow.SetRoom(login.Value.Room, match.Player, true);
            using var releaseReply = new System.Threading.SemaphoreSlim(0);
            var ack = new TaskCompletionSource<Reply<(long Match, ulong Request)>>();
            var operation = flow.Resume(request, async (id, nonce) =>
            {
                var reply = await guest.Resume(id, nonce);
                ack.SetResult(reply);
                if (snapshotFirst)
                    await releaseReply.WaitAsync();
                return reply;
            });

            var frames = new List<ClientNetEvent>();
            ClientNetEvent snapshotEvent = default;
            BattleSnapshot snapshot = null;
            void Drain()
            {
                while (guest.TryDequeue(out var item))
                {
                    if (item.Kind == NetEventKind.Frame)
                        frames.Add(item);
                    if (item.Kind == NetEventKind.Snapshot && item.Payload is BattleSnapshot value &&
                        value.Purpose == SnapshotPurpose.Resume)
                    {
                        snapshot = value;
                        snapshotEvent = item;
                    }
                }
            }

            try
            {
                await Until(() => ack.Task.IsCompleted && snapshot != null && frames.Count != 0,
                    "Missing correlated RPC, snapshot or following frame.", Drain);
                Assert.That(ack.Task.Result.Error, Is.EqualTo(GameError.None));
                Assert.That(snapshot.RequestId, Is.EqualTo(request));
                Assert.That(snapshot.LocalSeat, Is.EqualTo(3));
                Assert.That(((ConfirmedFrame)frames[0].Payload).Commands.Frame, Is.EqualTo(snapshot.CompletedFrame + 1));

                flow.OnBattleEvent(new ClientNetEvent(previous, NetEventKind.Snapshot, snapshot));
                flow.OnBattleEvent(new ClientNetEvent(guest.Generation, NetEventKind.Snapshot, Copy(snapshot, request + 1)));
                Assert.That(flow.MapLoads, Is.Zero, "An unrelated snapshot admitted the client.");
                if (snapshotFirst)
                    flow.OnBattleEvent(snapshotEvent);
                else
                    Assert.That(await operation, Is.EqualTo(GameError.None));
                Assert.That(flow.MapLoads, Is.Zero, "Only one of the correlated pair was delivered.");
                Assert.That(flow.ResumePending, Is.True);
                Debug.Log($"RECOVER-02 match={match.Match} generation={guest.Generation} old={previous} request={request} first={(snapshotFirst ? "snapshot" : "RPC")} N={snapshot.CompletedFrame} loads=0");

                if (snapshotFirst)
                    releaseReply.Release();
                else
                    flow.OnBattleEvent(snapshotEvent);
                Assert.That(await operation, Is.EqualTo(GameError.None));
                Assert.That(flow.Loading, Is.True);
                Assert.That(flow.MapLoads, Is.EqualTo(1));
                flow.OnBattleEvent(snapshotEvent);
                await Until(() => frames.Count >= 6, "Did not receive six frames during load.", Drain);
                flow.OnBattleEvent(frames[0]);
                flow.OnBattleEvent(frames[2]);
                flow.OnBattleEvent(frames[1]);
                Assert.That(flow.BufferedFrames, Is.EqualTo(3));
                Assert.That(flow.Runner.Verified.CompletedFrame, Is.EqualTo(snapshot.CompletedFrame));
                await Until(() => flow.Running, "Map did not activate.", flow.Tick);
                flow.Tick();
                Assert.That(flow.Runner.Verified.CompletedFrame, Is.EqualTo(snapshot.CompletedFrame + 3));
                Assert.That(BattleStateCodec.ComputeHash(flow.Runner.Verified),
                    Is.EqualTo(((ConfirmedFrame)frames[2].Payload).StateHash));
                Assert.That(flow.MapLoads, Is.EqualTo(1));
                Assert.That(flow.AppliedSnapshots, Is.EqualTo(1));
                Debug.Log($"RECOVER-02 match={match.Match} verified N+1..N+3 from frame {snapshot.CompletedFrame + 1}; old generation and wrong request rejected; one load");
            }
            finally
            {
                flow.Clear();
                if (snapshotFirst && !operation.IsCompleted && releaseReply.CurrentCount == 0 && ack.Task.IsCompleted)
                    releaseReply.Release();
                await Until(() => !SceneManager.GetSceneByName("DemoArena").isLoaded, "Arena still loaded after clear.");
            }
        }

        /// <summary>注入指定故障，核对请求身份、恢复结果与同步失败语义。</summary>
        private static async Task OnlineRecovery(string fault)
        {
            using var host = new GameConnection();
            using var guest = new GameConnection();
            var match = await Start(host, guest);
            await Snapshot(guest, SnapshotPurpose.Start, 0);
            Assert.That(await guest.Connect("127.0.0.1:20000"), Is.True);
            var login = await guest.Login(match.Account);
            var flow = new BattleConnection(guest);
            flow.SetRoom(login.Value.Room, match.Player, true);

            void Drain()
            {
                while (guest.TryDequeue(out var item))
                    flow.OnBattleEvent(item);
                flow.Tick();
            }

            try
            {
                Assert.That(await flow.Resume(112), Is.EqualTo(GameError.None));
                await Until(() => flow.Running && flow.Runner.Verified.CompletedFrame >= 12,
                    "Resumed view did not advance.", Drain);
                int verified = flow.Runner.Verified.CompletedFrame;
                double stalledAt = Time.realtimeSinceStartupAsDouble;
                var captured = new List<ClientNetEvent>();
                BattleSnapshot recovery = null;
                BattleSnapshot older = null;
                int dropped = 0;
                int received = 0;

                void Inject()
                {
                    while (guest.TryDequeue(out var item))
                    {
                        if (item.Kind == NetEventKind.Snapshot && item.Payload is BattleSnapshot snap &&
                            snap.Purpose == SnapshotPurpose.Resync)
                        {
                            recovery = snap;
                            continue;
                        }
                        if (item.Kind != NetEventKind.Frame)
                            continue;
                        int number = ((ConfirmedFrame)item.Payload).Commands.Frame;
                        if (number <= verified)
                            continue;
                        captured.Add(item);
                        received++;
                        if (fault == "overflow")
                        {
                            if (dropped == 0)
                                flow.OnBattleEvent(item);
                            if (received == 121)
                            {
                                dropped = number;
                                Assert.That(flow.Recovering, Is.True);
                                Assert.That(flow.BufferedFrames, Is.Zero);
                            }
                        }
                        else if (number == verified + 1)
                        {
                            if (fault != "gap")
                                flow.OnBattleEvent(CorruptHash(item));
                        }
                        else if (recovery == null && !flow.Recovering)
                            flow.OnBattleEvent(item);
                    }
                    if (fault != "overflow" || dropped != 0)
                        flow.Tick();
                }

                if (fault == "overflow")
                {
                    // This retained, valid snapshot predates the queued frame stream.
                    Assert.That((await guest.Resync(match.Match, 113, verified)).Error, Is.EqualTo(GameError.None));
                    older = await Snapshot(guest, SnapshotPurpose.Resync, 113);
                    await Until(() => dropped > 0, "Real stream did not fill the 120-frame buffer.", Inject, 8000);
                    await Until(() => recovery != null, "Missing overflow snapshot.", Inject);
                    Assert.That(older.CompletedFrame, Is.LessThan(dropped));
                    flow.OnBattleEvent(new ClientNetEvent(guest.Generation, NetEventKind.Snapshot,
                        Copy(older, recovery.RequestId)));
                    Assert.That(flow.Recovering, Is.True, "Snapshot below overflow watermark was applied.");
                }
                else
                    await Until(() => recovery != null, "Missing online recovery snapshot.", Inject);

                Assert.That(flow.Recovering, Is.True);
                Assert.That(flow.AppliedSnapshots, Is.EqualTo(1));
                Assert.That(flow.Runner.Verified.CompletedFrame, Is.EqualTo(verified));
                Assert.That(recovery.MatchId, Is.EqualTo(match.Match));
                Assert.That(recovery.CompletedFrame, Is.GreaterThanOrEqualTo(Math.Max(verified, dropped)));
                flow.OnBattleEvent(new ClientNetEvent(guest.Generation, NetEventKind.Snapshot,
                    Copy(recovery, recovery.RequestId ^ 2)));
                Assert.That(flow.Recovering, Is.True);
                if (fault == "gap")
                    Assert.That(Time.realtimeSinceStartupAsDouble - stalledAt, Is.GreaterThanOrEqualTo(.95d));

                if (fault == "version")
                {
                    byte[] state = recovery.StateBytes.ToArray();
                    state[0] ^= 16;
                    var invalid = new BattleSnapshot(recovery.MatchId, recovery.CompletedFrame, recovery.StateHash,
                        recovery.Purpose, recovery.RequestId, recovery.LocalSeat, state);
                    flow.OnBattleEvent(new ClientNetEvent(guest.Generation, NetEventKind.Snapshot, invalid));
                    Assert.That(flow.Failed, Is.True);
                    Assert.That(flow.SyncFailureMessage, Does.Contain("版本"));
                    Assert.That(flow.Runner.Verified.CompletedFrame, Is.EqualTo(verified));
                    Debug.Log($"RECOVER-04 fault=version match={match.Match} request={recovery.RequestId} N={recovery.CompletedFrame} status={flow.SyncFailureMessage}");
                    return;
                }

                flow.OnBattleEvent(new ClientNetEvent(guest.Generation, NetEventKind.Snapshot, recovery));
                Assert.That(flow.Recovering, Is.False);
                Assert.That(flow.AppliedSnapshots, Is.EqualTo(2));
                Assert.That(flow.Runner.Verified.CompletedFrame, Is.EqualTo(recovery.CompletedFrame));
                int next = recovery.CompletedFrame + 1;
                await Until(() => captured.Exists(item => ((ConfirmedFrame)item.Payload).Commands.Frame == next),
                    "Missing N+1 after online snapshot.", Inject);
                var continuous = captured.Find(item => ((ConfirmedFrame)item.Payload).Commands.Frame == next);
                if (fault == "hash")
                {
                    flow.OnBattleEvent(CorruptHash(continuous));
                    flow.Tick();
                    Assert.That(flow.Failed, Is.True);
                    Assert.That(flow.Runner.Verified.CompletedFrame, Is.EqualTo(recovery.CompletedFrame));
                    Assert.That(flow.Runner.LastCalculatedHash, Is.EqualTo(((ConfirmedFrame)continuous.Payload).StateHash));
                }
                else
                {
                    flow.OnBattleEvent(continuous);
                    flow.Tick();
                    Assert.That(flow.Runner.Verified.CompletedFrame, Is.GreaterThanOrEqualTo(next));
                    Assert.That(flow.Failed, Is.False);
                }
                Debug.Log($"RECOVER-04 fault={fault} match={match.Match} lastVerified={verified} droppedThrough={dropped} request={recovery.RequestId} N={recovery.CompletedFrame} N+1={next} failed={flow.Failed}");
            }
            finally
            {
                flow.Clear();
                await Until(() => !SceneManager.GetSceneByName("DemoArena").isLoaded, "Arena still loaded after clear.");
            }
        }

        /// <summary>恢复携带道具的来宾，核对道具槽、按键提示和服务器实际采用的输入。</summary>
        private static async Task PickupRecovery(bool full)
        {
            using var host = new GameConnection();
            using var guest = new GameConnection();
            var match = await Start(host, guest);
            var hostRunner = Runner(await Snapshot(host, SnapshotPurpose.Start, 0));
            var before = Runner(await Snapshot(guest, SnapshotPurpose.Start, 0));
            await Frame(guest, before, 88);
            if (!full)
            {
                Assert.That(host.SendInput(match.Match, 93, 1,
                    new FrameInput(0, 0, 0, -32767, FireButtons.Pressed, false)), Is.True);
            }
            for (int frame = 93; frame < 117; frame++)
            {
                Assert.That(guest.SendInput(match.Match, frame, (uint)frame,
                    new FrameInput(0, 1, 0, 32767, FireButtons.None, false)), Is.True);
                await Frame(guest, before, frame - 4);
            }
            var rules = BattleRelease.Load(out _).Rules;
            await Frame(guest, before, rules.FirstPickupFrame);
            var held = before.Verified.GetPlayer(3).HeldPickup;
            Assert.That(held, Is.Not.EqualTo(PickupKind.None), "Guest missed the scheduled pickup.");
            Assert.That(before.Verified.GetPlayer(3).Health == rules.MaxHealth, Is.EqualTo(full));
            Assert.That(before.Verified.LowerScore == rules.MaxScore, Is.EqualTo(full));
            int lastBefore = before.Verified.CompletedFrame;
            guest.Dispose();
            await Frame(host, hostRunner, lastBefore + 6);
            Assert.That(await guest.Connect("127.0.0.1:20000"), Is.True);
            var login = await guest.Login(match.Account);
            var flow = new BattleConnection(guest);
            flow.SetRoom(login.Value.Room, match.Player, true);
            var settings = InputSystem.settings;
            var previousBackground = settings.backgroundBehavior;
            var previousEditorInput = settings.editorInputBehaviorInPlayMode;
            Keyboard keyboard = null;
            try
            {
                // 注入键盘只用于测试，编辑器焦点不应影响按键是否交付。退出时恢复原设置。
                settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                keyboard = InputSystem.AddDevice<Keyboard>();
                Assert.That(flow.Runner, Is.Null);
                Assert.That(await flow.Resume(114), Is.EqualTo(GameError.None));
                int snapshotFrame = 0;
                int stopAt = int.MaxValue;
                void Deliver()
                {
                    while (guest.TryDequeue(out var item))
                    {
                        if (item.Kind == NetEventKind.Frame && ((ConfirmedFrame)item.Payload).Commands.Frame > stopAt)
                            continue;
                        flow.OnBattleEvent(item);
                        if (item.Kind == NetEventKind.Snapshot && item.Payload is BattleSnapshot snap &&
                            snap.Purpose == SnapshotPurpose.Resume)
                        {
                            snapshotFrame = snap.CompletedFrame;
                            Assert.That(flow.Runner.Verified.GetPlayer(3).HeldPickup, Is.EqualTo(held));
                        }
                    }
                    flow.Tick();
                }
                await Until(() => flow.Running && flow.Runner.Verified.CompletedFrame >= snapshotFrame + 3,
                    "Pickup recovery failed to load.", Deliver);
                Assert.That(snapshotFrame, Is.GreaterThan(lastBefore));
                var view = SceneManager.GetSceneByName("DemoArena").GetRootGameObjects()
                    .Select(root => root.GetComponentInChildren<BattleSceneView>()).First(value => value != null);
                var slot = (Text)typeof(BattleSceneView).GetField("held", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(view);
                var pickupKey = (Text)typeof(BattleSceneView).GetField("pickupKey", BindingFlags.Instance | BindingFlags.NonPublic)
                    .GetValue(view);
                string pickupName = held == PickupKind.Health ? "生命道具" : "积分道具";
                Assert.That(slot.text, Is.EqualTo(pickupName));
                Assert.That(pickupKey.gameObject.activeInHierarchy, Is.True);
                Assert.That(pickupKey.text, Is.EqualTo("E"));
                int start = flow.Runner.Verified.CompletedFrame;
                stopAt = start + 18;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                int pressed = 0, used = 0, usedFrame = 0;
                for (int frame = hostRunner.Verified.CompletedFrame + 1; frame <= stopAt; frame++)
                {
                    var read = Frame(host, hostRunner, frame);
                    await Until(() => read.IsCompleted, $"Missing observer frame {frame}.", Deliver);
                    var confirmed = await read;
                    if (confirmed.Commands.Inputs[3].UsePickupPressed)
                        pressed++;
                    if (hostRunner.Events.Any(item => item.Kind == BattleEventKind.PickupUsed && item.Seat == 3))
                    {
                        used++;
                        usedFrame = frame;
                    }
                }
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                int end = hostRunner.Verified.CompletedFrame;
                await Until(() => flow.Runner.Verified.CompletedFrame == end, "Did not verify the final pickup frame.", Deliver);
                Assert.That(BattleStateCodec.ComputeHash(flow.Runner.Verified), Is.EqualTo(BattleStateCodec.ComputeHash(hostRunner.Verified)));
                Assert.That(pressed, Is.EqualTo(1));
                Assert.That(used, Is.EqualTo(full ? 0 : 1));
                Assert.That(flow.Runner.Verified.GetPlayer(3).HeldPickup, Is.EqualTo(full ? held : PickupKind.None));
                Assert.That(slot.text, Is.EqualTo(full ? pickupName : "空"));
                Assert.That(pickupKey.gameObject.activeInHierarchy, Is.EqualTo(full));
                Debug.Log($"RECOVER-03 match={match.Match} full={full} before={lastBefore} snapshot={snapshotFrame} pickup={held} useInputs={pressed} usedEvents={used} usedFrame={usedFrame} HUD={slot.text} end={end} hash={BattleStateCodec.ComputeHash(flow.Runner.Verified):x16}");
            }
            finally
            {
                if (keyboard != null)
                    InputSystem.RemoveDevice(keyboard);
                settings.backgroundBehavior = previousBackground;
                settings.editorInputBehaviorInPlayMode = previousEditorInput;
                flow.Clear();
                await Until(() => !SceneManager.GetSceneByName("DemoArena").isLoaded, "Arena still loaded after clear.");
            }
        }

        /// <summary>验证顶号和断线后恢复原房间座位及输入授权。</summary>
        [UnityTest]
        public IEnumerator ReplacedAndDisconnectedSessionsRecoverWithoutLosingSeat()
        {
            var task = Run();
            double deadline = Time.realtimeSinceStartupAsDouble + 35;
            while (!task.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            Assert.That(task.IsCompleted, Is.True, "Recovery integration timed out.");
            task.GetAwaiter().GetResult();
        }

        /// <summary>执行会话换绑、旧输入排除与退场的完整联机流程。</summary>
        private static async Task Run()
        {
            using var host = new GameConnection();
            using var previous = new GameConnection();
            using var next = new GameConnection();
            using var afterDisconnect = new GameConnection();
            foreach (var client in new[] { host, previous, next, afterDisconnect })
                Assert.That(await client.Connect("127.0.0.1:20000"), Is.True);

            string tag = "recover-" + Guid.NewGuid().ToString("N").Substring(0, 9);
            var firstLogin = (await host.Login(tag + "a")).Value;
            var second = (await previous.Login(tag + "b")).Value;
            Assert.That(firstLogin, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            var room = (await host.Create(1)).Value;
            room = (await previous.Join(room.Number, 1)).Value;
            room = (await host.Seat(room, room.Find(firstLogin.PlayerId).JoinOrder, 0, 2)).Value;
            room = (await previous.Seat(room, room.Find(second.PlayerId).JoinOrder, 3, 2)).Value;
            room = (await previous.Ready(room, room.Find(second.PlayerId).JoinOrder, true, 3)).Value;
            long id = (await host.StartMatch(room, 3)).Value.Match;
            var observer = Runner(await Snapshot(host, SnapshotPurpose.Start, 0));
            var before = Runner(await Snapshot(previous, SnapshotPurpose.Start, 0));
            await Frame(previous, before, 92);
            var played = new FrameInput(1, 0, 0, 0, FireButtons.None, false);
            Assert.That(previous.SendInput(id, 96, 2, played), Is.True);
            Assert.That((await Frame(previous, before, 96)).Commands.Inputs[3], Is.EqualTo(played));
            Assert.That((await Frame(host, observer, 96)).Commands.Inputs[3], Is.EqualTo(played));

            int oldTarget = before.Verified.CompletedFrame + 10;
            var oldInput = new FrameInput(-1, 0, 0, 0, FireButtons.Held, true);
            Assert.That(previous.SendInput(id, oldTarget, 3, oldInput), Is.True);
            Assert.That(previous.SendInput(id, oldTarget + 1, 4001, oldInput), Is.True);
            await Task.Delay(45);
            var login = await next.Login(tag + "b");
            Assert.That(login.Error, Is.EqualTo(GameError.None));
            Assert.That(login.Value.PlayerId, Is.EqualTo(second.PlayerId));
            Assert.That(login.Value.Room.Id, Is.EqualTo(room.Id));
            Assert.That(login.Value.Room.Find(second.PlayerId).Seat, Is.EqualTo(3));
            await Task.Delay(450);
            Assert.That(next.TryDequeue(out _), Is.False, "Unrouted replacement received battle traffic.");
            Assert.That((await next.Resume(id, 31)).Error, Is.EqualTo(GameError.None));
            var resume = await Snapshot(next, SnapshotPurpose.Resume, 31);
            Assert.That(resume.MatchId, Is.EqualTo(id));
            Assert.That(resume.LocalSeat, Is.EqualTo(3));
            var restored = Runner(resume);
            await Frame(next, restored, resume.CompletedFrame + 2);
            int target = restored.Verified.CompletedFrame + 6;
            Assert.That(next.SendInput(id, target, 5, new FrameInput(1, 0, 0, 0, FireButtons.None, false)), Is.True);
            var hostFrame = await Frame(host, observer, target, oldTarget, oldTarget + 1);
            Assert.That(hostFrame.Commands.Inputs[3].MoveX, Is.EqualTo(1));
            var resumedFrame = await Frame(next, restored, target);
            Assert.That(resumedFrame.StateHash, Is.EqualTo(hostFrame.StateHash));
            Debug.Log($"SESSION-01 completed frame 96 preserved; old targets {oldTarget}/{oldTarget + 1} scrubbed, new target={target}, match={id} shared hash={hostFrame.StateHash:x16}");

            Assert.That((await next.Resync(id, 32, restored.Verified.CompletedFrame)).Error, Is.EqualTo(GameError.None));
            var resync = await Snapshot(next, SnapshotPurpose.Resync, 32);
            Assert.That(restored.Restore(resync, out var error), Is.True, error.ToString());
            await Frame(next, restored, resync.CompletedFrame + 2);

            next.Dispose();
            var after = await afterDisconnect.Login(tag + "b");
            Assert.That(after.Value.Room.MatchId, Is.EqualTo(id));
            Assert.That(after.Value.Room.Find(second.PlayerId).Seat, Is.EqualTo(3));
            await Task.Delay(330);
            Assert.That(afterDisconnect.TryDequeue(out _), Is.False);
            Assert.That((await afterDisconnect.Leave(after.Value.Room, after.Value.Room.Find(second.PlayerId).JoinOrder, 33)).Error,
                Is.EqualTo(GameError.None));
            int count = 0;
            int retirementDeadline = restored.Verified.CompletedFrame + 40;
            for (int frame = observer.Verified.CompletedFrame + 1; frame <= retirementDeadline; frame++)
            {
                var actual = await Frame(host, observer, frame);
                if ((actual.Commands.RetiredThisFrameMask & 8) != 0)
                    count++;
            }
            Assert.That(count, Is.EqualTo(1));
            Assert.That((await afterDisconnect.Resume(id, 34)).Error, Is.EqualTo(GameError.MatchUnavailable));
            Debug.Log($"RECOVER-01 regained original room={room.Id} and seat=3; re-login followed by exit sent one retirement. RECOVER-04 routed snapshot frame={resync.CompletedFrame} verified from N+1.");
        }

        /// <summary>在当前连接的队列中等待匹配用途及请求 ID 的快照。</summary>
        private static async Task<BattleSnapshot> Snapshot(GameConnection client, SnapshotPurpose purpose, ulong request)
        {
            double end = Time.realtimeSinceStartupAsDouble + 5;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                while (client.TryDequeue(out var item))
                    if (item.Kind == NetEventKind.Snapshot && item.Payload is BattleSnapshot snapshot &&
                        snapshot.Purpose == purpose && snapshot.RequestId == request)
                        return snapshot;
                await Task.Delay(10);
            }
            throw new TimeoutException($"Missing {purpose} snapshot.");
        }

        /// <summary>用验收配置和对应本地座位创建帧执行器并校验初始快照。</summary>
        private static BattleFrameRunner Runner(BattleSnapshot snapshot)
        {
            var runner = new BattleFrameRunner(BattleRelease.Load(out _), snapshot.LocalSeat);
            Assert.That(runner.Restore(snapshot, out var error), Is.True, error.ToString());
            return runner;
        }

        /// <summary>按顺序核验确认帧并返回指定目标帧。</summary>
        private static async Task<ConfirmedFrame> Frame(GameConnection client, BattleFrameRunner runner, int target,
            int rejected = -1, int alsoRejected = -1)
        {
            double end = Time.realtimeSinceStartupAsDouble + 6;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                while (client.TryDequeue(out var item))
                {
                    if (item.Kind != NetEventKind.Frame || item.Payload is not ConfirmedFrame frame ||
                        frame.Commands.Frame <= runner.Verified.CompletedFrame)
                        continue;
                    Assert.That(runner.Confirm(frame), Is.EqualTo(ConfirmResult.Applied), $"Frame {frame.Commands.Frame}");
                    if (frame.Commands.Frame == rejected || frame.Commands.Frame == alsoRejected)
                        Assert.That(frame.Commands.Inputs[3], Is.EqualTo(default(FrameInput)));
                    if (frame.Commands.Frame == target)
                        return frame;
                }
                await Task.Delay(10);
            }
            throw new TimeoutException($"Missing frame {target} after {runner.Verified.CompletedFrame}.");
        }
    }
}
