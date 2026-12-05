using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Game.Battle.Core;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Game.Replay
{
    public static class ReplayTool
    {
        private const int Last = 9090;

        public static void Run(string[] args, string runtime)
        {
            string sample = Arg(args, "--sample"), output = Arg(args, "--output");
            string resume = Arg(args, "--resume-trace", false);
            int from = resume == null ? 0 : int.Parse(Arg(args, "--resume-frame"), CultureInfo.InvariantCulture);
            var manifest = JObject.Parse(File.ReadAllText(Path.Combine(sample, "manifest.json")));
            var files = (JObject)manifest["files"];
            foreach (var file in files.Properties())
                Require(BattleReleaseManifest.Hex(BattleConfigCodec.Sha256(File.ReadAllBytes(Path.Combine(sample, file.Name)))) ==
                    file.Value.Value<string>(), $"Input digest differs: {file.Name}");
            Require((int)manifest["schema"] == BattleStateCodec.StateSchemaVersion, "Sample state schema differs.");
            var keyValues = manifest["key"].Values<uint>().ToArray();
            var key = new BattleConfigKey(keyValues[0], keyValues[1], keyValues[2], keyValues[3]);
            var map = File.ReadAllBytes(Path.Combine(sample, "map.bytes"));
            var rules = File.ReadAllBytes(Path.Combine(sample, "rules.bytes"));
            var digests = new BattleConfigDigests(BattleConfigCodec.Sha256(map), BattleConfigCodec.Sha256(rules));
            Require(BattleConfigCodec.TryLoad(key, map, rules, digests, out var config, out var configError), configError.ToString());

            byte[] initial = File.ReadAllBytes(Path.Combine(sample, "initial-state.bin"));
            string startHash = (string)manifest["initialHash"];
            if (resume != null)
            {
                using var source = new Trace(resume);
                var row = source.Rows.Select(JObject.Parse).Single(item => (int)item["frame"] == from);
                initial = source.State(row);
                startHash = (string)row["stateHash"];
            }
            long match = (long)manifest["matchId"];
            var snapshot = new BattleSnapshot(match, from, ulong.Parse(startHash, NumberStyles.HexNumber),
                SnapshotPurpose.Resync, 1, 0, initial);
            Require(BattleStateCodec.TryRestore(snapshot, config, out var state, out var snapshotError), snapshotError.ToString());

            Directory.CreateDirectory(output);
            var metadata = new JObject { ["runtime"] = runtime, ["sample"] = manifest["sample"], ["key"] = manifest["key"],
                ["schema"] = manifest["schema"], ["files"] = files, ["from"] = from };
            File.WriteAllText(Path.Combine(output, "metadata.json"), metadata.ToString(Formatting.Indented));
            using var rows = File.CreateText(Path.Combine(output, "trace.jsonl"));
            using var states = File.Create(Path.Combine(output, "states.bin"));
            var events = new List<BattleEvent>();
            var checkpoints = JArray.Parse(File.ReadAllText(Path.Combine(sample, "expected-checkpoints.json")))
                .ToDictionary(item => (int)item["frame"]);
            WriteFrame();
            int count = 0;
            foreach (string line in File.ReadLines(Path.Combine(sample, "confirmed-commands.jsonl")))
            {
                var command = JObject.Parse(line);
                int frame = (int)command["frame"];
                Require(frame == ++count && frame <= Last, $"Invalid input frame {frame}, expected {count}.");
                if (frame <= from)
                    continue;
                var entries = ((JArray)command["inputs"]).Select(Input).ToArray();
                Require(entries.Length == 6, $"Frame {frame}: expected six inputs.");
                var inputs = new FrameInputs(entries[0], entries[1], entries[2], entries[3], entries[4], entries[5]);
                BattleSimulation.Step(state, config, new FrameCommands(frame, inputs, (byte)command["retiredMask"]), events);
                if (checkpoints.TryGetValue(frame, out var checkpoint))
                    Check(state, events, checkpoint);
                WriteFrame();
            }
            Require(count == Last && state.CompletedFrame == Last && state.Phase == BattlePhase.Finished, "Incomplete replay.");
            try
            {
                BattleSimulation.Step(state, config, new FrameCommands(Last + 1, default, 0), events);
            }
            catch (InvalidOperationException)
            {
                return;
            }
            throw new InvalidDataException("Frame 9091 was accepted.");

            void WriteFrame()
            {
                var bytes = BattleStateCodec.Encode(state);
                var row = new JObject
                {
                    ["frame"] = state.CompletedFrame, ["stateHash"] = BattleStateCodec.ComputeHash(bytes).ToString("x16"),
                    ["events"] = new JArray(events.Select(Event)), ["stateOffset"] = states.Position, ["stateLength"] = bytes.Length
                };
                states.Write(bytes, 0, bytes.Length);
                rows.WriteLine(row.ToString(Formatting.None));
            }
        }

        private static FrameInput Input(JToken data) => new FrameInput((sbyte)data[0], (sbyte)data[1],
            (short)data[2], (short)data[3], (FireButtons)(byte)data[4], (bool)data[5]);

        private static JObject Event(BattleEvent e) => new JObject
        {
            ["kind"] = e.Kind.ToString(), ["frame"] = e.Frame, ["seat"] = e.Seat, ["targetSeat"] = e.TargetSeat,
            ["objectId"] = e.ObjectId, ["pointId"] = e.PointId, ["pickup"] = e.Pickup.ToString(),
            ["amount"] = e.Amount, ["health"] = e.Health, ["upper"] = e.UpperScore,
            ["lower"] = e.LowerScore, ["outcome"] = e.Outcome.ToString()
        };

        private static void Check(BattleState state, List<BattleEvent> events, JToken point)
        {
            bool hasPickup = (bool)point["pickup"];
            var expectedEvent = (BattleEventKind)(byte)point["event"];
            bool pickupCorrect = state.PickupCount == (hasPickup ? 1 : 0);
            if (pickupCorrect && hasPickup)
            {
                var pickup = state.GetPickup(0);
                pickupCorrect = pickup.Id == 1 && pickup.PointId == 10 && pickup.Kind == PickupKind.Score &&
                    pickup.Position.Equals(new FixVec2(-8 * FixedMath.One, 0));
            }
            Require((byte)state.Phase == (byte)point["phase"] && (byte)state.Outcome == (byte)point["outcome"] &&
                state.RandomState == (uint)point["random"] && state.NextPickupFrame == (int)point["nextPickup"] &&
                state.NextObjectId == (uint)point["nextObject"] && state.UpperScore == 300 && state.LowerScore == 300 &&
                pickupCorrect && (expectedEvent == 0 ? events.Count == 0 : events.Count == 1 && events[0].Kind == expectedEvent),
                $"Independent checkpoint failed at frame {state.CompletedFrame}.");
        }

        public static void Compare(string[] args)
        {
            using var lhs = new Trace(Arg(args, "--left"));
            using var rhs = new Trace(Arg(args, "--right"));
            string start = Arg(args, "--from-frame", false);
            int from = start == null ? 0 : int.Parse(start, CultureInfo.InvariantCulture);
            foreach (string name in new[] { "sample", "key", "schema", "files" })
                Require(JToken.DeepEquals(lhs.Metadata[name], rhs.Metadata[name]), $"Metadata differs: {name}");
            using var left = lhs.Rows.Select(JObject.Parse).Where(row => (int)row["frame"] >= from).GetEnumerator();
            using var right = rhs.Rows.Select(JObject.Parse).Where(row => (int)row["frame"] >= from).GetEnumerator();
            for (int frame = from; frame <= Last; frame++)
            {
                bool l = left.MoveNext(), r = right.MoveNext();
                Require(l && r, $"Missing frame {frame}: left={l}, right={r}.");
                var a = left.Current;
                var b = right.Current;
                Require((int)a["frame"] == frame && (int)b["frame"] == frame,
                    $"Frame sequence first differs at {frame}: left={a["frame"]}, right={b["frame"]}.");
                var ab = lhs.State(a);
                var bb = rhs.State(b);
                int difference = FirstByte(ab, bb);
                Require(JToken.DeepEquals(a["stateHash"], b["stateHash"]),
                    $"Hash first differs at frame {frame}: {a["stateHash"]} versus {b["stateHash"]}, byte={difference}.");
                if (frame != from || (int)lhs.Metadata["from"] == (int)rhs.Metadata["from"])
                {
                    var e1 = (JArray)a["events"];
                    var e2 = (JArray)b["events"];
                    for (int index = 0; index < Math.Max(e1.Count, e2.Count); index++)
                    {
                        var v1 = index < e1.Count ? e1[index] : null;
                        var v2 = index < e2.Count ? e2[index] : null;
                        Require(JToken.DeepEquals(v1, v2), $"Events first differ at frame {frame}, index {index}: {v1} versus {v2}.");
                    }
                }
                Require(difference < 0, $"State bytes first differ at frame {frame}, offset {difference}.");
            }
            Require(!left.MoveNext() && !right.MoveNext(), "Replay contains extra rows after frame 9090.");
            Console.WriteLine($"Matched {Last - from + 1} frames ({from}..{Last}); hashes, states and ordered events agree.");
        }

        private static int FirstByte(byte[] a, byte[] b)
        {
            for (int index = 0; index < Math.Min(a.Length, b.Length); index++)
                if (a[index] != b[index]) return index;
            return a.Length == b.Length ? -1 : Math.Min(a.Length, b.Length);
        }

        private static string Arg(string[] args, string name, bool required = true)
        {
            int pos = Array.IndexOf(args, name);
            if (pos >= 0 && pos + 1 < args.Length)
                return args[pos + 1];
            if (required) throw new ArgumentException($"Missing {name} argument.");
            return null;
        }

        private static void Require(bool condition, string error)
        {
            if (!condition)
                throw new InvalidDataException(error);
        }

        private sealed class Trace : IDisposable
        {
            private readonly FileStream _states;
            public IEnumerable<string> Rows { get; }
            public JObject Metadata { get; }

            public Trace(string path)
            {
                Metadata = JObject.Parse(File.ReadAllText(Path.Combine(path, "metadata.json")));
                Rows = File.ReadLines(Path.Combine(path, "trace.jsonl"));
                _states = File.OpenRead(Path.Combine(path, "states.bin"));
            }

            public byte[] State(JObject row)
            {
                _states.Position = (long)row["stateOffset"];
                var bytes = new byte[(int)row["stateLength"]];
                for (int offset = 0; offset < bytes.Length;)
                {
                    int read = _states.Read(bytes, offset, bytes.Length - offset);
                    Require(read > 0, $"Missing state bytes for frame {row["frame"]}.");
                    offset += read;
                }
                return bytes;
            }

            public void Dispose() => _states.Dispose();
        }
    }
}
