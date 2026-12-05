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
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Game.Tests
{
    public sealed class BattleIntegrationTests
    {
        [UnityTest]
        public IEnumerator TwoSessionsReceiveSnapshotBeforeFramesAndVerifyHashes()
        {
            var task = Run();
            double stop = Time.realtimeSinceStartupAsDouble + 30;
            while (!task.IsCompleted && Time.realtimeSinceStartupAsDouble < stop)
                yield return null;
            Assert.That(task.IsCompleted, Is.True, "Battle integration timed out.");
            task.GetAwaiter().GetResult();
        }

        private static async Task Run()
        {
            Debug.Log("Battle run connecting.");
            using var host = new GameConnection();
            using var guest = new GameConnection();
            Assert.That(await host.Connect("127.0.0.1:20000"), Is.True);
            Assert.That(await guest.Connect("127.0.0.1:20000"), Is.True);
            Debug.Log("Battle run connected.");
            string tag = "fight-" + Guid.NewGuid().ToString("N").Substring(0, 9);
            var hostLogin = await host.Login(tag + "a");
            var guestLogin = await guest.Login(tag + "b");
            Assert.That(hostLogin.Error, Is.EqualTo(GameError.None));
            Assert.That(guestLogin.Error, Is.EqualTo(GameError.None));
            long hostId = hostLogin.Value.PlayerId, guestId = guestLogin.Value.PlayerId;
            var room = (await host.Create(1)).Value;
            Assert.That(room, Is.Not.Null);
            room = (await guest.Join(room.Number, 1)).Value;
            Assert.That(room, Is.Not.Null);
            room = (await host.Seat(room, room.Find(hostId).JoinOrder, 0, 2)).Value;
            Assert.That(room, Is.Not.Null);
            room = (await guest.Seat(room, room.Find(guestId).JoinOrder, 3, 2)).Value;
            Assert.That(room, Is.Not.Null);
            room = (await guest.Ready(room, room.Find(guestId).JoinOrder, true, 3)).Value;
            Assert.That(room, Is.Not.Null);
            Debug.Log($"Battle run starting room={room.Id}.");
            var start = await host.StartMatch(room, 3);
            Assert.That(start.Error, Is.EqualTo(GameError.None));
            Assert.That(start.Value.Match, Is.GreaterThan(0));
            var duplicate = await host.StartMatch(room, 3);
            Assert.That(duplicate.Error, Is.EqualTo(GameError.None));
            Assert.That(duplicate.Value.Match, Is.EqualTo(start.Value.Match));

            var loading = SceneManager.LoadSceneAsync("DemoArena", LoadSceneMode.Additive);
            while (!loading.isDone)
                await Task.Yield();
            var arena = SceneManager.GetSceneByName("DemoArena");
            try
            {
                var view = arena.GetRootGameObjects().Select(root => root.GetComponentInChildren<BattleSceneView>())
                    .First(component => component != null);
                if (UnityEngine.Object.FindObjectOfType<AudioListener>() == null)
                    view.Camera.gameObject.AddComponent<AudioListener>();
                var captured = await Task.WhenAll(Observe(host, start.Value.Match, 0, view),
                    Observe(guest, start.Value.Match, 3));
                for (int frame = 0; frame <= 112; frame++)
                    Assert.That(captured[0][frame], Is.EqualTo(captured[1][frame]), $"Frame {frame}");
                Debug.Log($"Two KCP sessions matched 0..112 match={start.Value.Match} hash0={captured[0][0]:x16} hash1={captured[0][1]:x16} hash90={captured[0][90]:x16}");
            }
            finally
            {
                var unloading = SceneManager.UnloadSceneAsync(arena);
                while (!unloading.isDone)
                    await Task.Yield();
            }
        }

        private static async Task<Dictionary<int, ulong>> Observe(GameConnection client, long matchId, byte seat,
            BattleSceneView view = null)
        {
            var config = BattleRelease.Load(out _);
            var runner = new BattleFrameRunner(config, seat);
            var hashes = new Dictionary<int, ulong>();
            var accepted = new HashSet<int>();
            bool corrected = false;
            bool sawUse = false;
            bool sent = false;
            var shot = new FrameInput(1, 0, 32767, 0, FireButtons.Pressed, false);
            SpriteRenderer rejectedPreview = null;
            SpriteRenderer acceptedPreview = null;
            Vector3 previewPosition = default;
            int effectsBefore = 0;
            int effectsWithRemote = 0;
            var bullets = ReadSprites<(byte Seat, int Frame)>(view, "_bullets");
            double deadline = Time.realtimeSinceStartupAsDouble + 12;
            while (hashes.Count < 113 && Time.realtimeSinceStartupAsDouble < deadline)
            {
                while (client.TryDequeue(out var item))
                {
                    if (item.Kind == NetEventKind.Snapshot && item.Payload is BattleSnapshot snapshot && snapshot.MatchId == matchId)
                    {
                        Assert.That(hashes, Is.Empty);
                        Assert.That(snapshot.Purpose, Is.EqualTo(SnapshotPurpose.Start));
                        Assert.That(snapshot.CompletedFrame, Is.Zero);
                        Assert.That(snapshot.LocalSeat, Is.EqualTo(seat));
                        Assert.That(runner.Restore(snapshot, out var error), Is.True, error.ToString());
                        hashes.Add(0, snapshot.StateHash);
                    }
                    else if (item.Kind == NetEventKind.Frame && item.Payload is ConfirmedFrame frame && frame.MatchId == matchId)
                    {
                        Assert.That(runner.Verified, Is.Not.Null, "Frame arrived before snapshot.");
                        int current = frame.Commands.Frame;
                        Assert.That(runner.Confirm(frame), Is.EqualTo(ConfirmResult.Applied), $"Frame {current}");
                        hashes.Add(current, frame.StateHash);
                        if (current <= 90)
                            Assert.That(runner.Verified.Phase, Is.EqualTo(BattlePhase.Prepare));
                        if (current == 100 && seat == 0)
                            Assert.That(runner.Predicted.GetPlayer(seat).Position.XRaw, Is.GreaterThan(runner.Verified.GetPlayer(seat).Position.XRaw));
                        if (current == 101 && seat == 0)
                        {
                            corrected = runner.Corrections > 0 && frame.Commands.Inputs[seat].Fire == FireButtons.None;
                            Assert.That(client.SendInput(matchId, 101, 1, shot), Is.True);
                            runner.Predict(101);
                            view.Render(runner, seat, runner.Events);
                            Assert.That(bullets.ContainsKey((seat, 101)), Is.False);
                        }
                        if (frame.Commands.Inputs[seat].MoveX != 0)
                            accepted.Add(current);
                        sawUse |= current == 108 && frame.Commands.Inputs[seat].UsePickupPressed;
                        if (current == 98 && seat == 0)
                        {
                            runner.Record(101, shot);
                            runner.Predict(101);
                            Assert.That(runner.FutureEvents.Any(entry => entry.Frame == 101), Is.True);
                            view.Render(runner, seat, Array.Empty<BattleEvent>());
                            Assert.That(bullets.TryGetValue((seat, 101), out rejectedPreview), Is.True);
                            Assert.That(view.FireEffectsPlayed, Is.EqualTo(1));
                        }
                        if (current == 105)
                        {
                            var input = new FrameInput(1, 0, 32767, 0, FireButtons.Pressed, true);
                            sent = client.SendInput(matchId, 108, 2, input);
                            Assert.That(sent, Is.True);
                            runner.Record(108, input);
                            runner.Predict(110);
                            if (view != null)
                            {
                                Assert.That(rejectedPreview == null, Is.True, "Rolled-back sprite was not destroyed.");
                                view.Render(runner, seat, Array.Empty<BattleEvent>());
                                Assert.That(bullets.TryGetValue((seat, 108), out acceptedPreview), Is.True);
                                previewPosition = acceptedPreview.transform.position;
                                effectsBefore = view.FireEffectsPlayed;
                                Assert.That(effectsBefore, Is.EqualTo(2));
                                runner.Predict(107);
                                view.Render(runner, seat, Array.Empty<BattleEvent>());
                                Assert.That(bullets[(seat, 108)], Is.SameAs(acceptedPreview));
                                Assert.That(acceptedPreview.transform.position, Is.EqualTo(previewPosition));
                            }
                            await Task.Yield();
                        }
                        if (current == 108 && view != null)
                        {
                            Assert.That(runner.Events.Count(entry => entry.Kind == BattleEventKind.BulletFired), Is.EqualTo(2));
                            runner.Predict(current);
                            view.Render(runner, seat, runner.Events);
                            effectsWithRemote = view.FireEffectsPlayed;
                            Assert.That(bullets[(seat, 108)], Is.SameAs(acceptedPreview));
                            Assert.That(acceptedPreview.transform.position, Is.EqualTo(previewPosition), "Confirmation rewound the local shot.");
                            Assert.That(effectsWithRemote, Is.EqualTo(effectsBefore + 1), "Only the remote shot should add audio.");
                            view.Render(runner, seat, runner.Events);
                            Assert.That(view.FireEffectsPlayed, Is.EqualTo(effectsWithRemote));
                        }
                    }
                }
                await Task.Delay(10);
            }
            Assert.That(hashes.Count, Is.GreaterThanOrEqualTo(113));
            Assert.That(accepted, Does.Contain(108));
            Assert.That(sawUse, Is.True);
            if (seat == 0)
            {
                Assert.That(corrected, Is.True);
                Debug.Log($"RECOVER-05 match={matchId} late=101 spriteDestroyed={rejectedPreview == null} timely=108 sameSprite={acceptedPreview != null} audioAtPrediction={effectsBefore} audioAfterBothConfirmed={effectsWithRemote} hash={hashes[112]:x16}");
            }
            Debug.Log($"match={matchId} seat={seat} hash={hashes[112]:x16} F+3=108 use={sawUse} corrected={corrected}");
            return hashes;
        }

        private static Dictionary<TKey, SpriteRenderer> ReadSprites<TKey>(BattleSceneView view, string field)
            => view == null ? null : (Dictionary<TKey, SpriteRenderer>)typeof(BattleSceneView)
                .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(view);
    }
}
