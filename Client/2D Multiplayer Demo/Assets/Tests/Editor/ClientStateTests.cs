using System;
using System.Reflection;
using NUnit.Framework;

namespace Game.Tests
{
    public sealed class ClientStateTests
    {
        // The game uses Unity's predefined assembly, which asmdef-based tests cannot reference directly.
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [Test]
        public void RoomSnapshotRequiresMembershipAndExplicitAttachment()
        {
            var model = Create("Game.Client.RoomModel");
            Assert.That(ApplyRoom(model, 1, 5, 17, false), Is.False);
            Assert.That(ApplyRoom(model, 1, 5, 18, true), Is.False);
            Assert.That(ApplyRoom(model, 1, 5, 17, true), Is.True);
            Assert.That(ApplyRoom(model, 2, 6, 17, false), Is.False);
        }

        [TestCase(4, false)]
        [TestCase(5, false)]
        [TestCase(6, true)]
        public void RoomSnapshotUsesStrictlyIncreasingRevision(int revision, bool accepted)
        {
            var model = Create("Game.Client.RoomModel");
            Assert.That(ApplyRoom(model, 1, 5, 17, true), Is.True);
            Assert.That(ApplyRoom(model, 1, (ulong)revision, 17, false), Is.EqualTo(accepted));
        }

        [Test]
        public void DetachRejectsLatePush()
        {
            var model = Create("Game.Client.RoomModel");
            Assert.That(ApplyRoom(model, 1, 5, 17, true), Is.True);
            Call(model, "Detach");
            Assert.That(ApplyRoom(model, 1, 6, 17, false), Is.False);
            Assert.That(model.GetType().GetProperty("Current", Instance).GetValue(model), Is.Null);
        }

        [TestCase(1, 9, "DemoArena", false)]
        [TestCase(1, 10, "DemoArena", false)]
        [TestCase(2, 11, "DemoArena", false)]
        [TestCase(1, 11, "Other", false)]
        [TestCase(1, 15, "DemoArena", true)]
        public void BattleSnapshotAcceptsNewerFrameFromMatchingMatchAndScene(
            int match, int frame, string scene, bool accepted)
        {
            var state = Create("Game.Client.BattleState", State(1, 10, "DemoArena", "Playing"));
            Assert.That(Call(state, "Apply", Frame(State(match, frame, scene, "Playing"))), Is.EqualTo(accepted));
        }

        [Test]
        public void FinalFrameFreezesSnapshot()
        {
            var state = Create("Game.Client.BattleState", State(1, 10, "DemoArena", "Playing"));
            Assert.That(Call(state, "Apply", Frame(State(1, 11, "DemoArena", "Finished"))), Is.True);
            Assert.That(Call(state, "Apply", Frame(State(1, 12, "DemoArena", "Playing"))), Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AdmissionRequiresFrameAndStartConfirmation(bool frameFirst)
        {
            using var network = (IDisposable)Create("Game.Network.GameConnection", false);
            var battle = Create("Game.Client.BattleSession", network);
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
            DispatchFrame(battle, 17, 1, 1.1);
            Assert.That(admissions, Is.EqualTo(1));
        }

        [Test]
        public void InputPausesDuringStallAndLeave()
        {
            using var network = (IDisposable)Create("Game.Network.GameConnection", false);
            var battle = Create("Game.Client.BattleSession", network);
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

        private static bool ApplyRoom(object model, long id, ulong revision, long member, bool attach)
        {
            var members = Array.CreateInstance(GameType("Game.Network.MemberData"), 1);
            members.SetValue(Create("Game.Network.MemberData", member, 0L, "Player", 0, false), 0);
            var waiting = Enum.Parse(GameType("Game.Network.RoomPhase"), "Waiting");
            var room = Create("Game.Network.RoomData", id, member, 0L, 123, revision, waiting, new long[6], members);
            return (bool)Call(model, "TryApply", room, 17L, attach);
        }

        private static void DispatchFrame(object battle, long match, int frame, double now)
        {
            var kind = Enum.Parse(GameType("Game.Network.NetEventKind"), "Frame");
            var item = Create("Game.Network.ClientNetEvent", 0UL, kind, Frame(State(match, frame, "DemoArena", "Playing")));
            Call(battle, "OnBattleEvent", item, now);
        }

        private static object Frame(object state) =>
            Create("Game.Network.BattleFrameUpdate", state, Array.CreateInstance(GameType("Game.Network.BattleEvent"), 0));

        private static object State(long match, int frame, string scene, string phase)
        {
            var state = Create("Game.Network.BattleSyncState");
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

        private static void Subscribe(object target, string eventName, Action<object> callback)
        {
            var evt = target.GetType().GetEvent(eventName, Instance);
            var handler = Delegate.CreateDelegate(evt.EventHandlerType, callback.Target, callback.Method);
            evt.GetAddMethod(true).Invoke(target, new object[] { handler });
        }

        private static Type GameType(string name) => Type.GetType(name + ", Assembly-CSharp", throwOnError: true);

        private static object Create(string name, params object[] args) =>
            Activator.CreateInstance(GameType(name), Instance, null, args, null);

        private static object Property(object target, string property) =>
            target.GetType().GetProperty(property, Instance).GetValue(target);

        private static object Call(object target, string method, params object[] args) =>
            target.GetType().GetMethod(method, Instance).Invoke(target, args);
    }
}
