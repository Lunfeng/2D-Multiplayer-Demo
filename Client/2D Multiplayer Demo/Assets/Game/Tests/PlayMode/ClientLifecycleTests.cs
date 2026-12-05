using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Threading.Tasks;
using Fantasy;
using Game.Battle.Core;
using Game.Client;
using Game.Network;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Game.Tests
{
    /// <summary>经真实 Gate/KCP 验证超时、幂等重试、迟到回复及房主进场竞态。</summary>
    public sealed class ClientLifecycleTests
    {
        /// <summary>扣留首个退房和开局回包，验证原样重试及在活动房间推送前进场。</summary>
        [UnityTest]
        public IEnumerator RoomRequestsCanRetryAfterUiTimeout()
        {
            var task = RunRetries();
            while (!task.IsCompleted)
                yield return null;
            task.GetAwaiter().GetResult();
        }

        /// <summary>操作真实页面，在客户端收包队列处人为扣留消息。</summary>
        private static async Task RunRetries()
        {
            using var guest = new GameConnection();
            Assert.That(await guest.Connect("127.0.0.1:20000"), Is.True);
            string prefix = "retry-" + Guid.NewGuid().ToString("N").Substring(0, 10);
            long guestId = (await guest.Login(prefix + "b")).Value.PlayerId;
            var boot = SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Additive);
            await WaitFor(() => boot.isDone, "Boot 尚未完成加载");
            var app = UnityEngine.Object.FindObjectOfType<AppFlowController>();
            Assert.That(app, Is.Not.Null);
            try
            {
                GameObject.Find("Account").GetComponent<InputField>().text = prefix + "a";
                Click("LoginButton");
                await WaitFor(() => app.Page == ClientPage.Lobby, "登录");
                Click("CreateRoom");
                await WaitFor(() => app.Page == ClientPage.Room && Button("LeaveRoom").interactable, "建房");

                var network = Field<GameConnection>(app, "_connection");
                var inbox = Field<Queue<ClientNetEvent>>(network, "_events");
                object controller = Field<object>(app, "_roomController");
                long leftRoom = app.CurrentRoom.Id;
                Click("LeaveRoom");
                var leave = Field<(ulong Request, long Room, uint JoinOrder, long Match, bool Quit)>(controller, "_leaveRequest");
                var lateLeave = await HoldFirstReply(app, inbox);
                Assert.That(lateLeave.Generation, Is.EqualTo(network.Generation));
                Assert.That(app.Page, Is.EqualTo(ClientPage.Room));
                Assert.That(Button("LeaveRoom").interactable, Is.True);
                Assert.That(Field<(ulong, long, uint, long, bool)>(controller, "_leaveRequest"), Is.EqualTo(leave));
                Click("LeaveRoom");
                Assert.That(Field<(ulong, long, uint, long, bool)>(controller, "_leaveRequest"), Is.EqualTo(leave));
                await WaitFor(() => app.Page == ClientPage.Lobby && Button("CreateRoom").interactable, "退房重试");

                Click("CreateRoom");
                await WaitFor(() => app.Page == ClientPage.Room && Button("Seat0").interactable, "再次建房");
                Assert.That(app.CurrentRoom.Id, Is.Not.EqualTo(leftRoom));
                inbox.Enqueue(lateLeave);
                Click("Seat0");
                await WaitFor(() => app.CurrentRoom.Find(app.PlayerId).Seat == 0, "房主入座");
                var joined = (await guest.Join(app.CurrentRoom.Number, 11)).Value;
                var seated = (await guest.Seat(joined, joined.Find(guestId).JoinOrder, 3, 12)).Value;
                Assert.That((await guest.Ready(seated, seated.Find(guestId).JoinOrder, true, 13)).Error, Is.EqualTo(GameError.None));
                await WaitFor(() => Button("RoomPrimary").interactable, "来宾已准备");
                ulong revision = app.CurrentRoom.Revision;
                Click("RoomPrimary");
                ulong request = Field<ulong>(controller, "_startRequest");
                var held = new Queue<ClientNetEvent>();
                var lateStart = await HoldFirstReply(app, inbox, held);
                Assert.That(Button("RoomPrimary").interactable, Is.True);
                Assert.That(Field<ulong>(controller, "_startRequest"), Is.EqualTo(request));
                Assert.That(Field<RoomData>(controller, "_startParameters").Revision, Is.EqualTo(revision));

                // 第 0 帧先于重试回复投递，活动视图始终保持扣留，直接验证回包授予进场资格。
                Assert.That(Array.Find(held.ToArray(), item => item.Kind == NetEventKind.Snapshot).Payload, Is.TypeOf<BattleSnapshot>());
                foreach (var item in held)
                    if (item.Kind == NetEventKind.Snapshot || item.Kind == NetEventKind.Frame)
                        inbox.Enqueue(item);
                Click("RoomPrimary");
                Assert.That(Field<ulong>(controller, "_startRequest"), Is.EqualTo(request));
                await WaitFor(() => app.Battle.Runner != null, "重试回包与第 0 帧快照未完成进场");
                Assert.That(app.CurrentRoom.MatchId, Is.Zero);
                Assert.That(app.Battle.MapLoads, Is.EqualTo(1));
                Assert.That(app.Battle.AppliedSnapshots, Is.EqualTo(1));
                inbox.Enqueue(lateStart);
                foreach (var item in held)
                    if (item.Kind == NetEventKind.Room)
                        inbox.Enqueue(item);
                await WaitFor(() => app.Page == ClientPage.Battle, "战斗地图未绑定");
                Assert.That(app.Battle.MapLoads, Is.EqualTo(1));
                Debug.Log($"Retry verification leave={leave.Request}/{leave.Room} start={request}/{revision} match={app.Battle.MatchId} mapLoads={app.Battle.MapLoads}");
            }
            finally
            {
                UnityEngine.Object.Destroy(app.gameObject);
                var scene = SceneManager.GetSceneByName("Boot");
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
            }
        }

        /// <summary>页面销毁后交付旧建房回包，检查旧连接与页面操作均失效。</summary>
        [UnityTest]
        public IEnumerator DestroyedPageRejectsQueuedRoomReply()
        {
            var task = RunDestroyedPageRace();
            while (!task.IsCompleted)
                yield return null;
            task.GetAwaiter().GetResult();
        }

        /// <summary>扣留真实 KCP 建房回复，在 Unity 销毁页面之后再执行交付回调。</summary>
        private static async Task RunDestroyedPageRace()
        {
            var boot = SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Additive);
            await WaitFor(() => boot.isDone, "Boot 尚未完成加载");
            var app = UnityEngine.Object.FindObjectOfType<AppFlowController>();
            Assert.That(app, Is.Not.Null);
            try
            {
                GameObject.Find("Account").GetComponent<InputField>().text = "destroy-" + Guid.NewGuid().ToString("N").Substring(0, 10);
                Click("LoginButton");
                await WaitFor(() => app.Page == ClientPage.Lobby && Button("CreateRoom").interactable, "登录");
                var network = Field<GameConnection>(app, "_connection");
                var inbox = Field<Queue<ClientNetEvent>>(network, "_events");
                Click("CreateRoom");
                app.enabled = false;
                await WaitFor(() => inbox.Any(item => item.Kind == NetEventKind.RpcReply), "未收到建房回包");
                var lateReply = inbox.First(item => item.Kind == NetEventKind.RpcReply);

                UnityEngine.Object.Destroy(app.gameObject);
                await WaitFor(() => app == null, "应用页面尚未销毁");
                Assert.That(network.Generation, Is.Not.EqualTo(lateReply.Generation));
                Assert.That(Field<Guid>(app, "_operation"), Is.EqualTo(Guid.Empty));
                ((Action)lateReply.Payload)();
                Assert.That(app.CurrentRoom, Is.Null);
                Assert.That(app.Page, Is.EqualTo(ClientPage.Lobby));
            }
            finally
            {
                if (app != null)
                    UnityEngine.Object.Destroy(app.gameObject);
                var scene = SceneManager.GetSceneByName("Boot");
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
            }
        }

        /// <summary>连续取消两次旧地图加载后，保留其他同名地图，只将新对局绑定一次。</summary>
        [UnityTest]
        public IEnumerator CancelledMapLoadCannotUnloadNextArena()
        {
            var unrelatedLoad = SceneManager.LoadSceneAsync("DemoArena", LoadSceneMode.Additive);
            yield return unrelatedLoad;
            var unrelatedScene = SceneManager.GetSceneAt(SceneManager.sceneCount - 1);
            Assert.That(unrelatedScene.name, Is.EqualTo("DemoArena"));
            foreach (var root in unrelatedScene.GetRootGameObjects())
                root.SetActive(false);

            using var network = new GameConnection();
            var battle = new BattleConnection(network);
            var config = BattleRelease.Load(out _);
            try
            {
                battle.DelayLoadUntil = 20;
                DeliverStart(battle, network.Generation, config, 101);
                Assert.That(battle.Loading, Is.True);
                battle.Clear();
                DeliverStart(battle, network.Generation, config, 102);
                Assert.That(battle.Loading, Is.True);
                battle.Clear();
                DeliverStart(battle, network.Generation, config, 103);

                double deadline = Time.realtimeSinceStartupAsDouble + 8;
                while (!battle.Running && Time.realtimeSinceStartupAsDouble < deadline)
                    yield return null;

                Assert.That(battle.Running, Is.True);
                Assert.That(battle.MatchId, Is.EqualTo(103));
                Assert.That(battle.MapLoads, Is.EqualTo(1));
                Assert.That(unrelatedScene.isLoaded, Is.True);
                int loadedArenas = 0;
                for (int index = 0; index < SceneManager.sceneCount; index++)
                    if (SceneManager.GetSceneAt(index).name == "DemoArena" && SceneManager.GetSceneAt(index).isLoaded)
                        loadedArenas++;
                Assert.That(loadedArenas, Is.EqualTo(2), "只应保留外部地图和第 103 局地图");
            }
            finally
            {
                battle.Clear();
                if (unrelatedScene.isLoaded)
                    SceneManager.UnloadSceneAsync(unrelatedScene);
            }
        }

        /// <summary>给战斗流程交付指定对局的活动投影和合法的初始快照。</summary>
        private static void DeliverStart(BattleConnection battle, ulong generation, BattleConfig config, long match)
        {
            var room = new RoomView { RoomId = 11, HostPlayerId = 21, ActiveMatchId = match, Phase = (uint)RoomPhase.InMatch };
            room.Members.Add(new RoomMemberView { PlayerId = 21, Seat = 0, JoinOrder = 1 });
            battle.SetRoom(RoomData.Copy(room), 21, false);
            var state = BattleSimulation.CreateInitial(match, config, 9, 1);
            byte[] payload = BattleStateCodec.Encode(state);
            var snapshot = new BattleSnapshot(match, 0, BattleStateCodec.ComputeHash(payload), SnapshotPurpose.Start, 0, 0, payload);
            battle.OnBattleEvent(new ClientNetEvent(generation, NetEventKind.Snapshot, snapshot));
        }

        /// <summary>暂停页面队列消费直到网络等待超时，再交还运行权，不断开真实 KCP。</summary>
        private static async Task<ClientNetEvent> HoldFirstReply(AppFlowController app, Queue<ClientNetEvent> inbox,
            Queue<ClientNetEvent> otherMessages = null)
        {
            app.enabled = false;
            ClientNetEvent? firstReply = null;
            try
            {
                await WaitFor(() =>
                {
                    while (inbox.TryDequeue(out var item))
                    {
                        if (item.Kind == NetEventKind.RpcReply)
                            firstReply ??= item;
                        else
                            otherMessages?.Enqueue(item);
                    }
                    return firstReply.HasValue && !(Field<bool>(app, "_busy"));
                }, "界面没有从在线 RPC 超时中恢复", 10);
                return firstReply.Value;
            }
            finally
            {
                app.enabled = true;
            }
        }

        /// <summary>在限制时间内等待主线程和网络推进，失败报告具体步骤。</summary>
        private static async Task WaitFor(Func<bool> condition, string step, double seconds = 8)
        {
            double expires = Time.realtimeSinceStartupAsDouble + seconds;
            while (!condition() && Time.realtimeSinceStartupAsDouble < expires)
                await Task.Yield();
            Assert.That(condition(), Is.True, step);
        }

        /// <summary>读取具体的私有状态或队列，只用于验收故障注入。</summary>
        private static T Field<T>(object target, string name)
            => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);

        /// <summary>取当前活跃页面的指定按钮。</summary>
        private static Button Button(string name) => GameObject.Find(name).GetComponent<Button>();

        /// <summary>确认按钮可用并提交一次真实 uGUI 点击事件。</summary>
        private static void Click(string name)
        {
            var button = Button(name);
            Assert.That(button.isActiveAndEnabled && button.interactable, Is.True, name);
            button.onClick.Invoke();
        }
    }
}
