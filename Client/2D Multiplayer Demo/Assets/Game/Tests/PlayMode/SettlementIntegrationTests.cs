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
using UnityEngine.UI;

namespace Game.Tests
{
    public sealed class SettlementIntegrationTests
    {
        [UnityTest]
        public IEnumerator FaultedSettlementPaysFrozenRosterAndRoomStartsAgain() => Await(Run());

        [UnityTest]
        public IEnumerator WinningSettlementSupersedesLoadingAndOldMessagesCannotTouchNextMatch()
            => Await(WinningRace());

        private static IEnumerator Await(Task task)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 65;
            while (!task.IsCompleted && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            Assert.That(task.IsCompleted, Is.True);
            task.GetAwaiter().GetResult();
        }

        private static async Task WaitFor(Func<bool> condition, string step, int timeout = 5000)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + timeout / 1000d;
            while (!condition() && Time.realtimeSinceStartupAsDouble < deadline)
                await Task.Yield();
            Assert.That(condition(), Is.True, step);
        }

        private static T Field<T>(object target, string name) => (T)target.GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);

        private static void Click(string name)
        {
            var button = GameObject.Find(name).GetComponent<Button>();
            Assert.That(button.isActiveAndEnabled && button.interactable, Is.True, name);
            button.onClick.Invoke();
        }

        private static async Task WinningRace()
        {
            const string endpoint = "127.0.0.1:20000";
            using var host = new GameConnection();
            using var guest = new GameConnection();
            Assert.That(await host.Connect(endpoint), Is.True);
            Assert.That(await guest.Connect(endpoint), Is.True);
            string tag = "win-" + Guid.NewGuid().ToString("N").Substring(0, 10);
            long h = (await host.Login(tag + "a")).Value.PlayerId;
            long g = (await guest.Login(tag + "b")).Value.PlayerId;
            var room = Need(await host.Create(1));
            var roomId = room.Id;
            room = Need(await guest.Join(room.Number, 1));
            room = Need(await host.Seat(room, room.Find(h).JoinOrder, 0, 2));
            room = Need(await guest.Seat(room, room.Find(g).JoinOrder, 3, 2));
            room = Need(await guest.Ready(room, room.Find(g).JoinOrder, true, 3));
            var start = await host.StartMatch(room, 3);
            Assert.That(start.Error, Is.EqualTo(GameError.None));
            long match = start.Value.Match;
            guest.Dispose();

            var boot = SceneManager.LoadSceneAsync("Boot", LoadSceneMode.Additive);
            await WaitFor(() => boot.isDone, "Boot did not load.");
            var app = UnityEngine.Object.FindObjectOfType<AppFlowController>();
            Assert.That(app, Is.Not.Null);
            try
            {
                GameObject.Find("Account").GetComponent<InputField>().text = tag + "b";
                Click("LoginButton");
                await WaitFor(() => app.Page == ClientPage.Room && app.CurrentRoom?.MatchId == match, "Re-login did not return to the active room.");
                Assert.That(app.CurrentRoom.Find(g).Seat, Is.EqualTo(3));
                var connection = Field<GameConnection>(app, "_connection");
                var inbox = Field<Queue<ClientNetEvent>>(connection, "_events");
                var shot = new FrameInput(0, 0, 0, -32767, FireButtons.Pressed, false);
                int latestTarget = 0;
                int shots = 0;
                int frame = 0;
                ConfirmedFrame oldFrame = default;
                double deadline = Time.realtimeSinceStartupAsDouble + 31;
                while (frame < 8600 && Time.realtimeSinceStartupAsDouble < deadline)
                {
                    while (host.TryDequeue(out var item))
                    {
                        if (item.Kind != NetEventKind.Frame || item.Payload is not ConfirmedFrame packet || packet.MatchId != match)
                            continue;
                        frame = packet.Commands.Frame;
                        if (packet.Commands.Inputs[0].Fire != FireButtons.None)
                            shots++;
                        oldFrame = packet;
                    }
                    if (frame >= 91 && frame < 400 && frame + 12 > latestTarget)
                    {
                        latestTarget = frame + 12;
                        host.SendInput(match, latestTarget, (uint)latestTarget, shot);
                    }
                    await Task.Yield();
                }
                Assert.That(frame, Is.GreaterThanOrEqualTo(8600), "Requires settlement QA fast clock.");
                Assert.That(shots, Is.GreaterThan(0), "No legal shoot input was accepted.");
                app.Battle.DelayLoadUntil = 8;
                Click("RoomPrimary");
                await WaitFor(() => app.Page == ClientPage.LoadingBattle, "Resume did not start loading.");
                Assert.That(app.Battle.MapLoads, Is.EqualTo(1));
                Assert.That(app.Battle.Running, Is.False);
                int snapshot = app.Battle.Runner.Verified.CompletedFrame;
                await WaitFor(() => app.Page == ClientPage.Settlement, "Persisted settlement did not supersede map load.", 12000);
                await WaitFor(() => !SceneManager.GetSceneByName("DemoArena").isLoaded, "Late map completion left the arena loaded.");
                Assert.That(app.Battle.Runner, Is.Null);
                Assert.That(app.Battle.Loading, Is.False);
                var lost = Field<SettlementData>(app, "_settlement");
                var won = await Listen<SettlementData>(host, NetEventKind.Finished, result => result.MatchId == match);
                Assert.That(lost.Outcome, Is.EqualTo(2));
                Assert.That(lost.Reward, Is.EqualTo(2));
                Assert.That(lost.Balance, Is.EqualTo(2));
                Assert.That(lost.BalanceVersion, Is.EqualTo(1));
                Assert.That(won.Outcome, Is.EqualTo(1));
                Assert.That(won.Reward, Is.EqualTo(10));
                Assert.That(won.Balance, Is.EqualTo(10));
                Assert.That(won.BalanceVersion, Is.EqualTo(1));
                Assert.That(won.UpperScore, Is.GreaterThan(won.LowerScore));
                Assert.That(won.FinalFrame, Is.EqualTo(9090));
                Debug.Log($"RECOVER-04 persisted settlement won over delayed arena activation match={match} resumeFrame={snapshot} final={won.FinalFrame}; late arena unloaded");
                Debug.Log($"SETTLE-01 match={match} room={roomId} winners={h}/10 losers={g}/2 versions=1 score={won.UpperScore}:{won.LowerScore} adoptedShots={shots}");

                Click("CloseSettlement");
                ulong originalClose = Field<ulong>(app, "_closeRequest");
                var closeOperation = Field<Guid>(app, "_operation");
                await WaitFor(() => app.Page == ClientPage.Room, "Close did not return to the original room.");
                Assert.That(originalClose, Is.Not.Zero);
                Assert.That(app.CurrentRoom.Id, Is.EqualTo(roomId));
                Assert.That(app.CurrentRoom.Find(g).Seat, Is.EqualTo(3));
                Assert.That(app.CurrentRoom.Find(g).Ready, Is.False);
                var hostClose = await host.CloseSettlement(roomId, match, 11);
                Assert.That(hostClose.Error, Is.EqualTo(GameError.None));
                room = hostClose.Value.Room;
                Assert.That(room, Is.Not.Null);
                await WaitFor(() => app.CurrentRoom.Revision >= room.Revision, "Guest did not receive the host's close projection.");
                Click("RoomPrimary");
                room = await Listen<RoomData>(host, NetEventKind.Room, view => view.Id == roomId && view.Find(g)?.Ready == true);
                var second = await host.StartMatch(room, 12);
                Assert.That(second.Error, Is.EqualTo(GameError.None));
                long newMatch = second.Value.Match;
                Assert.That(newMatch, Is.Not.EqualTo(match));
                await WaitFor(() => app.Page == ClientPage.Battle && app.Battle.MatchId == newMatch, "Second match did not load.");
                int lastGood = app.Battle.Runner.Verified.CompletedFrame;
                var replay = await connection.CloseSettlement(roomId, match, originalClose);
                Assert.That(replay.Error, Is.EqualTo(GameError.None));
                Assert.That(replay.Value.Match, Is.EqualTo(match));
                var generation = connection.Generation;
                Assert.That(oldFrame.Commands.Frame, Is.GreaterThan(lastGood));
                inbox.Enqueue(new ClientNetEvent(generation, NetEventKind.Frame, oldFrame));
                inbox.Enqueue(new ClientNetEvent(generation, NetEventKind.Finished, lost));
                if (replay.Value.Room != null)
                    inbox.Enqueue(new ClientNetEvent(generation, NetEventKind.Room, replay.Value.Room));
                typeof(AppFlowController).GetMethod("ApplyCloseSettlementReply", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(app, new object[] { closeOperation, lost, replay });
                Assert.That((await connection.Resume(match, 440)).Error, Is.EqualTo(GameError.MatchUnavailable));
                var current = await Listen<ConfirmedFrame>(host, NetEventKind.Frame,
                    packet => packet.MatchId == newMatch && packet.Commands.Frame >= 110);
                int target = Math.Max(current.Commands.Frame, app.Battle.Runner.Verified.CompletedFrame) + 12;
                Assert.That(connection.SendInput(match, target, 441, shot), Is.True);
                var adopted = await Listen<ConfirmedFrame>(host, NetEventKind.Frame,
                    packet => packet.MatchId == newMatch && packet.Commands.Frame >= target);
                Assert.That(adopted.Commands.Frame, Is.EqualTo(target));
                Assert.That(adopted.Commands.Inputs[3].Fire, Is.EqualTo(FireButtons.None));
                await WaitFor(() => app.Battle.Runner.Verified.CompletedFrame >= target, "New match did not continue after old messages.");
                Assert.That(app.Page, Is.EqualTo(ClientPage.Battle));
                Assert.That(app.CurrentRoom.Id, Is.EqualTo(roomId));
                Assert.That(app.CurrentRoom.MatchId, Is.EqualTo(newMatch));
                Assert.That(app.Battle.Failed, Is.False);
                Assert.That(Field<SettlementData>(app, "_settlement"), Is.Null);
                Debug.Log($"SETTLE-03 room={roomId} old={match} new={newMatch} target={target} old frame, input, settlement, resume and close replay rejected by current flow");
            }
            finally
            {
                UnityEngine.Object.Destroy(app.gameObject);
                var bootScene = SceneManager.GetSceneByName("Boot");
                if (bootScene.isLoaded)
                {
                    var unload = SceneManager.UnloadSceneAsync(bootScene);
                    await WaitFor(() => unload.isDone, "Boot did not unload.");
                }
                await WaitFor(() => !SceneManager.GetSceneByName("DemoArena").isLoaded, "Arena did not unload.");
            }
        }

        private static async Task Run()
        {
            using var host = new GameConnection();
            using var guest = new GameConnection();
            using var leaver = new GameConnection();
            using var offline = new GameConnection();
            using var newGuest = new GameConnection();
            foreach (var client in new[] { host, guest, leaver, offline, newGuest })
                Assert.That(await client.Connect("127.0.0.1:20000"), Is.True);
            string tag = "pay-" + Guid.NewGuid().ToString("N").Substring(0, 10);
            var h = (await host.Login(tag + "a")).Value;
            var g = (await guest.Login(tag + "b")).Value;
            var l = (await leaver.Login(tag + "c")).Value;
            var d = (await offline.Login(tag + "d")).Value;
            var n = (await newGuest.Login(tag + "e")).Value;
            Assert.That(new[] { h, g, l, d, n }.All(row => row.PlayerId > 0 && row.Balance == 0 && row.BalanceVersion == 0), Is.True);
            var room = Need(await host.Create(1));
            long roomId = room.Id;
            room = Need(await guest.Join(room.Number, 1));
            room = Need(await leaver.Join(room.Number, 1));
            room = Need(await offline.Join(room.Number, 1));
            room = Need(await host.Seat(room, room.Find(h.PlayerId).JoinOrder, 0, 2));
            room = Need(await guest.Seat(room, room.Find(g.PlayerId).JoinOrder, 3, 2));
            room = Need(await leaver.Seat(room, room.Find(l.PlayerId).JoinOrder, 1, 2));
            room = Need(await offline.Seat(room, room.Find(d.PlayerId).JoinOrder, 4, 2));
            room = Need(await guest.Ready(room, room.Find(g.PlayerId).JoinOrder, true, 3));
            room = Need(await leaver.Ready(room, room.Find(l.PlayerId).JoinOrder, true, 3));
            room = Need(await offline.Ready(room, room.Find(d.PlayerId).JoinOrder, true, 3));
            var start = await host.StartMatch(room, 4);
            Assert.That(start.Error, Is.EqualTo(GameError.None));
            long match = start.Value.Match;
            Debug.Log($"Settlement case {tag} match={match}, roster={h.PlayerId},{g.PlayerId},{l.PlayerId},{d.PlayerId}");
            var liveRoom = await Listen<RoomData>(leaver, NetEventKind.Room, entry => entry.MatchId == match && entry.Phase == RoomPhase.InMatch);
            Assert.That((await leaver.Leave(liveRoom, liveRoom.Find(l.PlayerId).JoinOrder, 4)).Error, Is.EqualTo(GameError.None));
            offline.Dispose();

            var departed = Listen<(long Player, long Coins, long Version)>(leaver, NetEventKind.Balance, b => b.Player == l.PlayerId);
            var hResult = Listen<SettlementData>(host, NetEventKind.Finished, row => row.MatchId == match);
            var gResult = Listen<SettlementData>(guest, NetEventKind.Finished, row => row.MatchId == match);
            await Task.WhenAll(hResult, gResult, departed);
            Assert.That(hResult.Result.Reward, Is.EqualTo(5));
            Assert.That(gResult.Result.Reward, Is.EqualTo(5));
            Assert.That(hResult.Result.BalanceVersion, Is.EqualTo(1));
            Assert.That(departed.Result.Coins, Is.EqualTo(5));
            Assert.That(departed.Result.Version, Is.EqualTo(1));
            Assert.That(await offline.Connect("127.0.0.1:20000"), Is.True);
            var returning = (await offline.Login(tag + "d")).Value;
            Assert.That(returning.Balance, Is.EqualTo(5));
            Assert.That(returning.Settlement.MatchId, Is.EqualTo(match));
            Assert.That(returning.Room.Find(d.PlayerId).Seat, Is.EqualTo(4));

            room = Need(await newGuest.Join(room.Number, 1));
            Assert.That(room.MatchId, Is.Zero);
            Assert.That(room.Find(g.PlayerId).Ready, Is.False);
            Assert.That(room.Find(h.PlayerId).Seat, Is.Zero);
            Assert.That(room.Find(g.PlayerId).Seat, Is.EqualTo(3));
            Assert.That((await guest.Ready(room, room.Find(g.PlayerId).JoinOrder, true, 5)).Error, Is.EqualTo(GameError.SettlementPending));
            Assert.That((await host.StartMatch(room, 5)).Error, Is.EqualTo(GameError.SettlementPending));
            room = (await host.CloseSettlement(roomId, match, 6)).Value.Room;
            Assert.That(room, Is.Not.Null);
            room = (await guest.CloseSettlement(roomId, match, 6)).Value.Room;
            Assert.That(room, Is.Not.Null);
            room = (await offline.CloseSettlement(roomId, match, 6)).Value.Room;
            Assert.That(room, Is.Not.Null);
            Assert.That((await host.CloseSettlement(roomId, match, 6)).Error, Is.EqualTo(GameError.None));
            room = Need(await newGuest.Seat(room, room.Find(n.PlayerId).JoinOrder, 1, 2));
            room = Need(await newGuest.Ready(room, room.Find(n.PlayerId).JoinOrder, true, 3));
            room = Need(await guest.Ready(room, room.Find(g.PlayerId).JoinOrder, true, 7));
            room = Need(await offline.Ready(room, room.Find(d.PlayerId).JoinOrder, true, 7));
            var secondStart = await host.StartMatch(room, 7);
            Assert.That(secondStart.Error, Is.EqualTo(GameError.None));
            Assert.That(secondStart.Value.Match, Is.Not.EqualTo(match));
            Assert.That(room.Id, Is.EqualTo(roomId));
            Debug.Log($"SETTLE-01/02/03 first={match} second={secondStart.Value.Match} room={roomId}; left={l.PlayerId}, disconnected={d.PlayerId}, reward=5 and balance version=1.");
        }

        private static RoomData Need(Reply<RoomData> result)
        {
            Assert.That(result.Error, Is.EqualTo(GameError.None));
            Assert.That(result.Value, Is.Not.Null);
            return result.Value;
        }

        private static async Task<T> Listen<T>(GameConnection connection, NetEventKind type, Func<T, bool> matches)
        {
            double end = Time.realtimeSinceStartupAsDouble + 35;
            while (Time.realtimeSinceStartupAsDouble <= end)
            {
                while (connection.TryDequeue(out var item))
                    if (item.Kind == type && item.Payload is T candidate && matches(candidate))
                        return candidate;
                await Task.Delay(20);
            }
            throw new TimeoutException($"Missing {type}.");
        }
    }
}
