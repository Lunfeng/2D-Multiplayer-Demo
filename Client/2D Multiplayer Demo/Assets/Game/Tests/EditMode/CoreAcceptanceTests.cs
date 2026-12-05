using System;
using System.Collections.Generic;
using System.IO;
using Fantasy;
using Game.Battle.Core;
using NUnit.Framework;

namespace Game.Tests
{
    public sealed class CoreAcceptanceTests
    {
        private BattleConfig _config;
        private BattleReleaseManifest _manifest;
        private const long S = FixedMath.One;

        [SetUp]
        public void LoadConfig()
        {
#if UNITY_EDITOR
            _config = Game.Client.BattleRelease.Load(out _manifest);
#else
            _config = Game.Server.BattleRelease.Load(out _manifest);
#endif
        }

        [TestCase("use-then-collect", 0xafd097b6a7fc6792UL, 0x61d858de5422b978UL)]
        [TestCase("pickup-tie", 0xfed7ef9f6913c244UL, 0x9dac1e00ccd16f27UL)]
        [TestCase("range-endpoint", 0xd84047110d9b7090UL, 0xd4ea2503afe140e0UL)]
        [TestCase("simultaneous-zero", 0x2d4ee2f31d4185f5UL, 0xe82487ab79bbec9cUL)]
        public void GoldenShortReplay(string name, ulong initialHash, ulong finalHash)
        {
            var state = ReadFixture(name, 240, initialHash);
            var events = new List<BattleEvent>();
            FrameInputs inputs = name == "use-then-collect"
                ? new FrameInputs(new FrameInput(0, 0, 0, 0, FireButtons.None, true), default, default, default, default, default)
                : default;
            BattleSimulation.Step(state, _config, new FrameCommands(241, inputs, 0), events);
            ulong actual = BattleStateCodec.ComputeHash(state);
            TestContext.Out.WriteLine($"{name}: 240={initialHash:x16} 241={actual:x16} events={string.Join(" | ", events.ConvertAll(Describe))}");
            Assert.That(actual, Is.EqualTo(finalHash));

            switch (name)
            {
                case "use-then-collect":
                    Assert.That(state.GetPlayer(0).Health, Is.EqualTo(9));
                    Assert.That(state.GetPlayer(0).HeldPickup, Is.EqualTo(PickupKind.Score));
                    AssertEvents(events,
                        new BattleEvent(BattleEventKind.PickupUsed, 241, 0, pickup: PickupKind.Health, amount: 3),
                        Collected(0, PickupKind.Score));
                    break;
                case "pickup-tie":
                    Assert.That(state.GetPlayer(0).HeldPickup, Is.EqualTo(PickupKind.Health));
                    Assert.That(state.GetPlayer(1).HeldPickup, Is.EqualTo(PickupKind.None));
                    AssertEvents(events, Collected(0, PickupKind.Health));
                    break;
                case "range-endpoint":
                    Assert.That(state.GetPlayer(3).Health, Is.EqualTo(9));
                    Assert.That(state.LowerScore, Is.EqualTo(299));
                    Assert.That(state.BulletCount, Is.Zero);
                    AssertEvents(events, new BattleEvent(BattleEventKind.BulletHit, 241, 0, 3, 1, amount: 1, health: 9));
                    break;
                case "simultaneous-zero":
                    Assert.That(state.GetPlayer(0).RespawnFrame, Is.EqualTo(541));
                    Assert.That(state.GetPlayer(3).RespawnFrame, Is.EqualTo(541));
                    Assert.That(state.Outcome, Is.EqualTo(BattleOutcome.Draw));
                    AssertEvents(events,
                        new BattleEvent(BattleEventKind.BulletHit, 241, 0, 3, 1, amount: 20),
                        new BattleEvent(BattleEventKind.PlayerDied, 241, 3, 0, 1),
                        new BattleEvent(BattleEventKind.BulletHit, 241, 3, 0, 2, amount: 20),
                        new BattleEvent(BattleEventKind.PlayerDied, 241, 0, 3, 2),
                        new BattleEvent(BattleEventKind.MatchEnded, 241, outcome: BattleOutcome.Draw));
                    Assert.Throws<InvalidOperationException>(() =>
                        BattleSimulation.Step(state, _config, new FrameCommands(242, default, 0), events));
                    break;
            }

            var terminal = BattleStateCodec.Encode(state);
            Assert.That(BattleStateCodec.TryRestore(new BattleSnapshot(1, 241, actual, SnapshotPurpose.Resync,
                1, 0, terminal), _config, out var restored, out var error), Is.True, error.ToString());
            CollectionAssert.AreEqual(terminal, BattleStateCodec.Encode(restored));
        }

        [Test]
        public void ShortReplayVariants()
        {
            var events = new List<BattleEvent>();
            var full = ReadFixture("pickup-full", 240);
            BattleSimulation.Step(full, _config, new FrameCommands(241, default, 0), events);
            Assert.That(full.GetPlayer(0).HeldPickup, Is.EqualTo(PickupKind.Score));
            Assert.That(full.GetPlayer(1).HeldPickup, Is.EqualTo(PickupKind.Health));
            AssertEvents(events, Collected(1, PickupKind.Health));

            var outside = ReadFixture("range-outside", 240);
            BattleSimulation.Step(outside, _config, new FrameCommands(241, default, 0), events);
            Assert.That(outside.BulletCount, Is.Zero);
            Assert.That(outside.GetPlayer(3).Health, Is.EqualTo(10));
            Assert.That(outside.LowerScore, Is.EqualTo(300));
            Assert.That(events, Is.Empty);

            var retire = ReadFixture("retire-before-respawn", 240);
            var respawn = BattleSimulation.Clone(retire);
            var shoot = new FrameInputs(new FrameInput(1, 0, 0, 0, FireButtons.Pressed, false),
                default, default, default, default, default);
            BattleSimulation.Step(respawn, _config, new FrameCommands(241, shoot, 0), events);
            Assert.That(respawn.GetPlayer(0).HeldPickup, Is.EqualTo(PickupKind.Health));
            Assert.That(respawn.GetPlayer(0).Health, Is.EqualTo(10));
            AssertEvents(events, new BattleEvent(BattleEventKind.PlayerRespawned, 241, 0, health: 10),
                new BattleEvent(BattleEventKind.BulletFired, 241, 0, objectId: 1));
            BattleSimulation.Step(retire, _config, new FrameCommands(241, shoot, 1), events);
            Assert.That(retire.GetPlayer(0).HeldPickup, Is.EqualTo(PickupKind.None));
            Assert.That(retire.GetPlayer(0).RespawnFrame, Is.Zero);
            Assert.That(retire.GetPlayer(0).Health, Is.Zero);
            AssertEvents(events, new BattleEvent(BattleEventKind.PlayerRetired, 241, 0));

            var occupied = ReadFixture("all-points-full", 389);
            BattleSimulation.Step(occupied, _config, new FrameCommands(390, default, 0), events);
            Assert.That(occupied.RandomState, Is.EqualTo(1u));
            Assert.That(occupied.NextObjectId, Is.EqualTo(2u));
            Assert.That(occupied.NextPickupFrame, Is.EqualTo(540));
            Assert.That(occupied.PickupCount, Is.EqualTo(1));
            Assert.That(events, Is.Empty);
            TestContext.Out.WriteLine("Variants: full slot, endpoint + 1 raw, respawn and same-frame retirement, fully occupied spawn points.");
        }

        [Test]
        public void PreparationMovementAndRandomRules()
        {
            Assert.That(FixedMath.MulRaw(-1, S / 2), Is.Zero);
            Assert.That(FixedMath.DivRaw(-1, 2 * S), Is.Zero);
            var diag = FixedMath.Normalize(new FixVec2(1, -1));
            Assert.That(diag.XRaw, Is.EqualTo(3037000499L));
            Assert.That(diag.YRaw, Is.EqualTo(-diag.XRaw));
            uint random = 1;
            Assert.That(BattleRandom.Next(ref random), Is.EqualTo(270369u));
            Assert.That(BattleRandom.Next(ref random), Is.EqualTo(67634689u));
            Assert.That(BattleRandom.Next(ref random), Is.EqualTo(2647435461u));
            random = 1;
            Assert.That(BattleRandom.NextBelow(ref random, 1), Is.Zero);
            Assert.That(random, Is.EqualTo(270369u));
            random = 0x5e6cfce7;
            uint first = BattleRandom.Next(ref random);
            Assert.That(first, Is.GreaterThan(2147483648u));
            uint rejected = 0x5e6cfce7;
            uint expected;
            do { expected = BattleRandom.Next(ref random); } while (expected > 2147483648u);
            Assert.That(BattleRandom.NextBelow(ref rejected, 2147483648), Is.EqualTo(expected - 1));
            Assert.That(rejected, Is.EqualTo(random));

            var state = BattleSimulation.CreateInitial(2, _config, 9, 1);
            var commands = new FrameInputs(new FrameInput(1, 1, 1, 0, FireButtons.Pressed, false),
                default, default, default, default, default);
            var events = new List<BattleEvent>();
            for (int frame = 1; frame <= 90; frame++)
                BattleSimulation.Step(state, _config, new FrameCommands(frame, commands, 0), events);
            Assert.That(state.Phase, Is.EqualTo(BattlePhase.Prepare));
            Assert.That(state.GetPlayer(0).Position.XRaw, Is.Zero);
            Assert.That(events, Is.Empty);
            BattleSimulation.Step(state, _config, new FrameCommands(91, commands, 0), events);
            Assert.That(state.Phase, Is.EqualTo(BattlePhase.Playing));
            Assert.That(state.GetPlayer(0).Position.XRaw, Is.EqualTo(506166749L));
            AssertEvents(events, new BattleEvent(BattleEventKind.BulletFired, 91, 0, objectId: 1));
        }

        [Test]
        public void ReleaseAndSnapshotRejectCorruptOrMismatchedBytes()
        {
            TestContext.Out.WriteLine(_manifest.ToString());
            Assert.That(_config.Key, Is.EqualTo(new BattleConfigKey(1, 1, 1, 1)));
#if UNITY_EDITOR
            byte[] map = Game.Client.BattleRelease.ReadBytes(_manifest.MapFile);
            byte[] rules = Game.Client.BattleRelease.ReadBytes(_manifest.RulesFile);
#else
            string directory = Path.Combine(AppContext.BaseDirectory, "BattleConfig");
            byte[] map = File.ReadAllBytes(Path.Combine(directory, _manifest.MapFile));
            byte[] rules = File.ReadAllBytes(Path.Combine(directory, _manifest.RulesFile));
#endif
            map[map.Length - 1] ^= 1;
            Assert.That(BattleConfigCodec.TryLoad(_manifest.Key, map, rules, _manifest.Digests, out _, out var configError), Is.False);
            Assert.That(configError, Is.EqualTo(ConfigError.DigestMismatch));
            map[map.Length - 1] ^= 1;
            Assert.That(BattleConfigCodec.TryLoad(new BattleConfigKey(1, 1, 2, 1), map, rules, _manifest.Digests,
                out _, out configError), Is.False);
            Assert.That(configError, Is.EqualTo(ConfigError.VersionMismatch));

            var bytes = FixtureBytes("use-then-collect");
            ulong hash = BattleStateCodec.ComputeHash(bytes);
            bytes[45] ^= 1;
            RejectSnapshot(bytes, hash, SnapshotError.HashMismatch);
            bytes[45] ^= 1;
            bytes[0] ^= 1;
            RejectSnapshot(bytes, hash, SnapshotError.VersionMismatch);
            bytes[0] ^= 1;
            Array.Resize(ref bytes, bytes.Length + 1);
            RejectSnapshot(bytes, hash, SnapshotError.MalformedPayload);
        }

#if UNITY_EDITOR
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator GeneratedProtocolRoundTripsInEditor()
        {
            var test = InitializeAndRoundTrip();
            while (!test.IsCompleted)
                yield return null;
            test.GetAwaiter().GetResult();
        }

        private async System.Threading.Tasks.Task InitializeAndRoundTrip()
        {
            Log.Initialize(new UnityLog());
            Fantasy.Generated.Game_Network_AssemblyInitializer.Initialize();
            await Fantasy.Serialize.SerializerManager.Initialize();
            GeneratedProtocolRoundTrips();
        }
#else
        [Test]
#endif
        public void GeneratedProtocolRoundTrips()
        {
            var start = new C2G_StartMatchRequest { RoomId = 103, RequestId = 23, ExpectedRevision = 3 };
            var resume = new C2G_ResumeBattleRequest { MatchId = 92, RequestId = 45 };
            var snapshot = new B2C_BattleSnapshot {
                MatchId = 92, CompletedFrame = 240, StateHash = 123, Purpose = 2, RequestId = 45,
                LocalSeat = 3, StateBytes = FixtureBytes("use-then-collect")
            };
            var frame = new B2C_BattleFrame { MatchId = 92, Frame = 241, RetiredThisFrameMask = 1, StateHash = 88 };
            for (int seat = 0; seat < 6; seat++)
                frame.Inputs.Add(new BattleFrameInput { MoveX = seat == 3 ? -1 : 0, UsePickupPressed = seat == 3 });
            Assert.That(RoundTrip(start).ExpectedRevision, Is.EqualTo(3ul));
            Assert.That(RoundTrip(resume).RequestId, Is.EqualTo(45ul));
            CollectionAssert.AreEqual(snapshot.StateBytes, RoundTrip(snapshot).StateBytes);
            var decoded = RoundTrip(frame);
            Assert.That(decoded.Inputs.Count, Is.EqualTo(6));
            Assert.That(decoded.Inputs[3].UsePickupPressed, Is.True);
            Assert.That(decoded.Inputs[3].MoveX, Is.EqualTo(-1));
            TestContext.Out.WriteLine($"StartMatch={start.OpCode()} ResumeBattle={resume.OpCode()} Snapshot={snapshot.OpCode()} Frame={frame.OpCode()}");
        }

        private static T RoundTrip<T>(T value) where T : LightProto.IProtoParser<T>
        {
            var serializer = new Fantasy.Serialize.ProtoBufHelper();
            var buffer = new System.Buffers.ArrayBufferWriter<byte>();
            serializer.Serialize(value, buffer);
            return serializer.Deserialize<T>(buffer.WrittenSpan.ToArray(), 0, buffer.WrittenCount);
        }

        private BattleState ReadFixture(string name, int frame, ulong? golden = null)
        {
            var bytes = FixtureBytes(name);
            var actual = BattleStateCodec.ComputeHash(bytes);
            if (golden.HasValue)
                Assert.That(actual, Is.EqualTo(golden.Value), "Initial fixture");
            var snapshot = new BattleSnapshot(1, frame, actual, SnapshotPurpose.Resync, 1, 0, bytes);
            Assert.That(BattleStateCodec.TryRestore(snapshot, _config, out var state, out var error),
                Is.True, error.ToString());
            CollectionAssert.AreEqual(bytes, BattleStateCodec.Encode(state));
            return state;
        }

        private void RejectSnapshot(byte[] bytes, ulong hash, SnapshotError expected)
        {
            var snapshot = new BattleSnapshot(1, 240, hash, SnapshotPurpose.Resync, 1, 0, bytes);
            Assert.That(BattleStateCodec.TryRestore(snapshot, _config, out _, out var error), Is.False);
            Assert.That(error, Is.EqualTo(expected));
        }

        private static byte[] FixtureBytes(string name)
        {
#if UNITY_EDITOR
            var root = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "../../.."));
            return File.ReadAllBytes(Path.Combine(root, "Tests", "Replay", "Short", name + ".bin"));
#else
            return File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Short", name + ".bin"));
#endif
        }

        private static BattleEvent Collected(byte seat, PickupKind kind)
            => new BattleEvent(BattleEventKind.PickupCollected, 241, seat, objectId: 1, pointId: 10, pickup: kind);

        private static string Describe(BattleEvent e)
            => $"{e.Kind}({e.Frame},{e.Seat},{e.TargetSeat},{e.ObjectId},{e.PointId},{e.Pickup},{e.Amount},{e.Health},{e.UpperScore},{e.LowerScore},{e.Outcome})";

        private static void AssertEvents(List<BattleEvent> actual, params BattleEvent[] expected)
            => CollectionAssert.AreEqual(Array.ConvertAll(expected, Describe), actual.ConvertAll(Describe));
    }
}
