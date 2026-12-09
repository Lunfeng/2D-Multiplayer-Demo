using System;
using System.Reflection;
using NUnit.Framework;

namespace Game.Tests
{
    public sealed class ClientStateTests
    {
        // The game uses Unity's predefined assembly, which asmdef-based tests cannot reference directly.
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>验证房间快照需要明确附着，并且必须包含当前玩家。</summary>
        [Test]
        public void RoomSnapshotRequiresMembershipAndExplicitAttachment()
        {
            var model = Create("Game.Client.RoomModel");
            Assert.That(ApplyRoom(model, 1, 5, 17, false), Is.False);
            Assert.That(ApplyRoom(model, 1, 5, 18, true), Is.False);
            Assert.That(ApplyRoom(model, 1, 5, 17, true), Is.True);
            Assert.That(ApplyRoom(model, 2, 6, 17, false), Is.False);
        }

        /// <summary>验证房间模型只接受严格递增的快照版本。</summary>
        [TestCase(4, false)]
        [TestCase(5, false)]
        [TestCase(6, true)]
        public void RoomSnapshotUsesStrictlyIncreasingRevision(int revision, bool accepted)
        {
            var model = Create("Game.Client.RoomModel");
            Assert.That(ApplyRoom(model, 1, 5, 17, true), Is.True);
            Assert.That(ApplyRoom(model, 1, (ulong)revision, 17, false), Is.EqualTo(accepted));
        }

        /// <summary>验证同一房间的附着版本受检查，而新房间独立比较。</summary>
        [Test]
        public void AttachChecksRevisionWithinEachRoom()
        {
            var model = Create("Game.Client.RoomModel");
            Assert.That(ApplyRoom(model, 1, 5, 17, true), Is.True);
            Assert.That(ApplyRoom(model, 1, 4, 17, true), Is.False);
            Assert.That(ApplyRoom(model, 1, 5, 17, true), Is.False);
            Assert.That(ApplyRoom(model, 2, 1, 17, true), Is.True);
            var current = Property(model, "Current");
            Assert.That(current.GetType().GetField("Id").GetValue(current), Is.EqualTo(2L));
        }

        /// <summary>验证离房后的迟到推送不能恢复已解除的房间。</summary>
        [Test]
        public void DetachRejectsLatePush()
        {
            var model = Create("Game.Client.RoomModel");
            Assert.That(ApplyRoom(model, 1, 5, 17, true), Is.True);
            Call(model, "Detach");
            Assert.That(ApplyRoom(model, 1, 6, 17, false), Is.False);
            Assert.That(model.GetType().GetProperty("Current", Instance).GetValue(model), Is.Null);
        }

        /// <summary>验证关闭结算时保留更新版本的房间，并拒绝重复结算。</summary>
        [Test]
        public void ClosingSettlementKeepsNewerRoomSnapshotAndRejectsDuplicate()
        {
            var model = Create("Game.Client.RoomModel");
            Assert.That(ApplyRoom(model, 1, 5, 17, true), Is.True);
            var result = Create("Game.Network.SettlementData");
            result.GetType().GetField("RoomId").SetValue(result, 1L);
            result.GetType().GetField("MatchId").SetValue(result, 17L);

            Assert.That(Call(model, "TryAcceptSettlement", result, 17L, 0L, false), Is.False);
            Assert.That(Call(model, "TryAcceptSettlement", result, 17L, 17L, false), Is.True);
            var closeSnapshot = Property(model, "Current");
            Assert.That(ApplyRoom(model, 1, 6, 17, false), Is.True);
            var latestSnapshot = Property(model, "Current");

            Call(model, "CompleteSettlement", 17L, closeSnapshot, 17L);

            Assert.That(Property(model, "Current"), Is.SameAs(latestSnapshot));
            Assert.That(Property(model, "CurrentSettlement"), Is.Null);
            Assert.That(Call(model, "TryAcceptSettlement", result, 17L, 17L, false), Is.False);
        }

        /// <summary>验证战斗快照只接受同局、同地图的后续帧。</summary>
        [TestCase(1, 9, "DemoArena", false)]
        [TestCase(1, 10, "DemoArena", false)]
        [TestCase(2, 11, "DemoArena", false)]
        [TestCase(1, 11, "Other", false)]
        [TestCase(1, 15, "DemoArena", true)]
        public void BattleSnapshotAcceptsNewerFrameFromMatchingMatchAndScene(
            int match, int frame, string scene, bool accepted)
        {
            var state = State(1, 10, "DemoArena", "Playing");
            Assert.That(Call(state, "CanAdvanceTo", State(match, frame, scene, "Playing")), Is.EqualTo(accepted));
        }

        /// <summary>验证收到终局帧后停止推进战斗快照。</summary>
        [Test]
        public void FinalFrameFreezesSnapshot()
        {
            var state = State(1, 10, "DemoArena", "Playing");
            var finished = State(1, 11, "DemoArena", "Finished");
            Assert.That(Call(state, "CanAdvanceTo", finished), Is.True);
            Assert.That(Call(finished, "CanAdvanceTo", State(1, 12, "DemoArena", "Playing")), Is.False);
        }

        /// <summary>验证开局确认与首帧需要同时具备，且不依赖到达顺序。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void AdmissionRequiresFrameAndStartConfirmation(bool frameFirst)
        {
            using var session = (IDisposable)Create("Game.Network.ClientSession");
            var battle = Create("Game.Client.BattleSession", session);
            Call(battle, "SetRoom", 11L, 0L, 0);
            int admissions = 0;
            Subscribe(battle, "AdmissionReady", _ => admissions++);

            if (frameFirst)
                DispatchFrame(battle, 17, 0, 1);
            else
                Call(battle, "ConfirmStartMatch", 17L);

            Assert.That(admissions, Is.Zero);
            if (frameFirst)
                Call(battle, "ConfirmStartMatch", 17L);
            else
                DispatchFrame(battle, 17, 0, 1);

            Assert.That(admissions, Is.EqualTo(1));
            var first = Property(battle, "CurrentFrame");
            DispatchFrame(battle, 17, 1, 1.1);
            var latest = Property(battle, "CurrentFrame");
            Assert.That(latest, Is.Not.SameAs(first));
            DispatchFrame(battle, 17, 0, 1.2);
            Assert.That(Property(battle, "CurrentFrame"), Is.SameAs(latest));
            Assert.That(admissions, Is.EqualTo(1));
        }

        /// <summary>验证同步停滞和等待离房时会关闭输入。</summary>
        [Test]
        public void InputPausesDuringStallAndLeave()
        {
            using var session = (IDisposable)Create("Game.Network.ClientSession");
            var battle = Create("Game.Client.BattleSession", session);
            Call(battle, "SetRoom", 11L, 17L, 0);
            DispatchFrame(battle, 17, 0, 1);
            Call(battle, "BindLoadedMap", 1d);
            Call(battle, "Tick", 1.1d, 1L);
            Assert.That(Property(battle, "InputEnabled"), Is.True);
            Call(battle, "Tick", 2.1d, 1L);
            Assert.That(Property(battle, "InputEnabled"), Is.False);
            DispatchFrame(battle, 17, 1, 2.2);
            Call(battle, "Tick", 2.2d, 1L);
            Assert.That(Property(battle, "InputEnabled"), Is.True);
            Call(battle, "BeginLeave", true);
            Assert.That(Property(battle, "InputEnabled"), Is.False);
            Assert.That(Property(battle, "InputDue"), Is.False);
        }

        /// <summary>构造测试房间快照并选择附着或更新入口。</summary>
        private static bool ApplyRoom(object model, long id, ulong revision, long member, bool attach)
        {
            var members = Array.CreateInstance(GameType("Game.Client.MemberData"), 1);
            members.SetValue(Create("Game.Client.MemberData", member, 0L, "Player", 0, false), 0);
            var waiting = Enum.Parse(GameType("Game.Network.RoomPhase"), "Waiting");
            var room = Create("Game.Client.RoomData", id, member, 0L, 123, revision, waiting, new long[6], members);
            return (bool)Call(model, attach ? "TryAttach" : "TryUpdate", room, 17L);
        }

        /// <summary>构造进行中的服务端帧并投递给战斗会话。</summary>
        private static void DispatchFrame(object battle, long match, int frame, double now)
        {
            Call(battle, "OnFrame", Frame(State(match, frame, "DemoArena", "Playing")), now);
        }

        /// <summary>将测试快照与空表现事件数组组装为帧消息。</summary>
        private static object Frame(object state) =>
            Create("Game.Network.BattleFrameUpdate", state, Array.CreateInstance(GameType("Game.Network.BattleEvent"), 0));

        /// <summary>构造拥有有效本地玩家的测试战斗快照。</summary>
        private static object State(long match, int frame, string scene, string phase)
        {
            var state = Create("Game.Client.BattleState");
            var type = state.GetType();
            type.GetField("MatchId").SetValue(state, match);
            type.GetField("CompletedFrame").SetValue(state, frame);
            type.GetField("SceneKey").SetValue(state, scene);
            type.GetField("EndAtMs").SetValue(state, 5000L);
            type.GetField("Phase").SetValue(state, Enum.Parse(GameType("Game.Network.BattlePhase"), phase));
            type.GetField("RosterMask").SetValue(state, (byte)1);
            var players = (Array)type.GetField("Players").GetValue(state);
            var player = players.GetValue(0);
            player.GetType().GetField("Health").SetValue(player, (ushort)10);
            players.SetValue(player, 0);
            return state;
        }

        /// <summary>通过反射将测试回调绑定到客户端事件。</summary>
        private static void Subscribe(object target, string eventName, Action<object> callback)
        {
            var evt = target.GetType().GetEvent(eventName, Instance);
            var handler = Delegate.CreateDelegate(evt.EventHandlerType, callback.Target, callback.Method);
            evt.GetAddMethod(true).Invoke(target, new object[] { handler });
        }

        /// <summary>在客户端程序集内查找指定类型。</summary>
        private static Type GameType(string name) => Type.GetType(name + ", Assembly-CSharp", throwOnError: true);

        /// <summary>通过反射调用测试目标类型的构造函数。</summary>
        private static object Create(string name, params object[] args) =>
            Activator.CreateInstance(GameType(name), Instance, null, args, null);

        /// <summary>读取测试目标实例上的指定属性。</summary>
        private static object Property(object target, string property) =>
            target.GetType().GetProperty(property, Instance).GetValue(target);

        /// <summary>通过反射调用测试目标实例上的指定方法。</summary>
        private static object Call(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, Instance).Invoke(target, args);
    }
}
