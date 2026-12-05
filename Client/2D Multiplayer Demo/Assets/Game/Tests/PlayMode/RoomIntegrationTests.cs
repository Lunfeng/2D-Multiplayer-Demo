using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fantasy;
using Game.Network;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests
{
    public sealed class RoomIntegrationTests
    {
        private const string Endpoint = "127.0.0.1:20000";
        private readonly List<GameConnection> _connections = new();
        private ulong _request = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0) | 1;

        [UnityTest]
        public IEnumerator ConcurrentLoginCapacityContentionAndLateRequests()
        {
            var task = Run();
            float start = Time.realtimeSinceStartup;
            while (!task.IsCompleted && Time.realtimeSinceStartup - start < 55)
                yield return null;
            Assert.That(task.IsCompleted, Is.True, "Room run exceeded 55 seconds.");
            task.GetAwaiter().GetResult();
        }

        [TearDown]
        public void DisposeConnections()
        {
            foreach (var connection in _connections)
                connection.Dispose();
            _connections.Clear();
        }

        private async Task Run()
        {
            var clients = Enumerable.Range(0, 8).Select(_ => NewConnection()).ToArray();
            Assert.That((await Task.WhenAll(clients.Select(client => client.Connect(Endpoint)))).All(success => success), Is.True);
            string seed = "room-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            var duplicates = await Task.WhenAll(clients[0].Login(seed), clients[1].Login(seed));
            Assert.That(duplicates.Any(reply => reply.Error == GameError.None), Is.True);
            Assert.That(duplicates.Where(reply => reply.Error == GameError.None).Select(reply => reply.Value.PlayerId)
                .Distinct().Count(), Is.EqualTo(1));
            long owner = duplicates.First(reply => reply.Error == GameError.None).Value.PlayerId;
            var ownerClient = clients[1];
            await Until(async () =>
            {
                var repeated = await ownerClient.Login(seed);
                return repeated.Error == GameError.None && repeated.Value.PlayerId == owner;
            });
            var accounts = new long[7];
            accounts[0] = owner;
            for (int i = 1; i < accounts.Length; i++)
            {
                var loggedIn = await clients[i + 1].Login($"{seed}-{i}");
                Assert.That(loggedIn.Error, Is.EqualTo(GameError.None));
                accounts[i] = loggedIn.Value.PlayerId;
            }

            var players = clients.Skip(1).ToArray();
            ulong createId = NextRequest();
            var created = await players[0].Create(createId);
            var first = Require(created);
            var joined = Require(await players[1].Join(first.Number, NextRequest()));
            var repeatedCreate = Require(await players[0].Create(createId));
            Assert.That(first.Host, Is.EqualTo(owner));
            Assert.That(first.Revision, Is.EqualTo(1));
            Assert.That(repeatedCreate.Id, Is.EqualTo(first.Id));
            Assert.That(joined.Find(accounts[1]).Seat, Is.EqualTo(-1));
            var oldBinding = await clients[0].Create(NextRequest());
            Assert.That(oldBinding.Error, Is.EqualTo(GameError.NotAuthenticated).Or.EqualTo(GameError.ConnectionLost));
            TestContext.Out.WriteLine($"ROOM-01 account={seed} playerId={owner} roomId={first.Id} roomNo={first.Number} revision={joined.Revision}");
            Debug.Log($"ROOM-01 account={seed} playerId={owner} roomId={first.Id} roomNo={first.Number} revision={joined.Revision}");

            RoomData room = joined;
            for (int i = 2; i < 6; i++)
                room = Require(await players[i].Join(first.Number, NextRequest()));
            Assert.That(room.Members.Length, Is.EqualTo(6));
            Assert.That(room.Seats.All(seat => seat == 0), Is.True);
            await WaitForProjection(players.Take(6).ToArray(), room);
            ulong before = room.Revision;
            var race = await Task.WhenAll(Enumerable.Range(0, 6).Select(index =>
                players[index].Seat(room, room.Find(accounts[index]).JoinOrder, 0, NextRequest())));
            Assert.That(race.Count(result => result.Error == GameError.None), Is.EqualTo(1));
            Assert.That(race.Count(result => result.Error == GameError.SeatOccupied), Is.EqualTo(5));
            room = race.Single(result => result.Error == GameError.None).Value;
            Assert.That(room.Revision, Is.EqualTo(before + 1));
            var full = await players[6].Join(room.Number, NextRequest());
            Assert.That(full.Error, Is.EqualTo(GameError.RoomFull));
            await WaitForProjection(players.Take(6).ToArray(), room);

            var champion = room.Seats[0];
            for (int seat = 1, i = 0; i < 6; i++)
            {
                if (accounts[i] == champion)
                    continue;
                room = Require(await players[i].Seat(room, room.Find(accounts[i]).JoinOrder, seat++, NextRequest()));
            }

            await WaitForProjection(players.Take(6).ToArray(), room);
            Assert.That(room.Seats, Is.EquivalentTo(accounts.Take(6)));
            Debug.Log($"ROOM-02 revision={before}->{before + 1} winner={champion} occupied=5 capacity=RoomFull seats={string.Join(",", room.Seats)}");

            long rejoining = accounts[1];
            var oldView = room;
            var oldMember = room.Find(rejoining);
            int vacantSeat = oldMember.Seat;
            Assert.That((await players[1].Leave(room, oldMember.JoinOrder, NextRequest())).Error, Is.EqualTo(GameError.None));
            room = Require(await players[1].Join(room.Number, NextRequest()));
            uint newOrder = room.Find(rejoining).JoinOrder;
            Assert.That(newOrder, Is.GreaterThan(oldMember.JoinOrder));
            ulong beforeRejection = room.Revision;
            Assert.That((await players[1].Seat(oldView, oldMember.JoinOrder, vacantSeat, NextRequest())).Error,
                Is.EqualTo(GameError.RoomContextChanged));
            var stale = await players[1].Seat(oldView, newOrder, vacantSeat, NextRequest());
            Assert.That(stale.Error, Is.EqualTo(GameError.StaleRoomRevision));
            Assert.That(stale.Value.Revision, Is.EqualTo(beforeRejection));
            Assert.That(stale.Value.Seats[vacantSeat], Is.Zero);
            room = Require(await players[1].Seat(room, newOrder, vacantSeat, NextRequest()));
            room = Require(await players[1].Ready(room, newOrder, true, NextRequest()));
            Assert.That(room.Find(rejoining).Ready, Is.True);

            int hostSeat = room.Find(owner).Seat;
            long successor = Enumerable.Range(1, 6).Select(offset => room.Seats[(hostSeat + offset) % 6])
                .First(id => id != 0 && id != owner);
            Assert.That((await players[0].Leave(room, room.Find(owner).JoinOrder, NextRequest())).Error, Is.EqualTo(GameError.None));
            room = await ReadRevision(players[Array.IndexOf(accounts, successor)], room.Id, room.Revision + 1);
            Assert.That(room.Host, Is.EqualTo(successor));
            Assert.That(room.Seats[hostSeat], Is.Zero);

            for (int i = 1; i < 6; i++)
            {
                Assert.That((await players[i].Leave(room, room.Find(accounts[i]).JoinOrder, NextRequest())).Error,
                    Is.EqualTo(GameError.None));
                if (i < 5)
                    room = await ReadRevision(players[i + 1], room.Id, room.Revision + 1);
            }
            Assert.That((await players[6].Join(room.Number, NextRequest())).Error, Is.EqualTo(GameError.RoomNotFound));
            Debug.Log($"ROOM-03 account={seed} oldJoinOrder={oldMember.JoinOrder} newJoinOrder={newOrder} staleRevision={beforeRejection} successor={successor} closedRoomNo={room.Number}");
        }

        private GameConnection NewConnection()
        {
            var connection = new GameConnection();
            _connections.Add(connection);
            return connection;
        }

        private ulong NextRequest() => _request++;

        private static RoomData Require(Reply<RoomData> data)
        {
            Assert.That(data.Error, Is.EqualTo(GameError.None));
            Assert.That(data.Value, Is.Not.Null);
            return data.Value;
        }

        private static async Task WaitForProjection(GameConnection[] clients, RoomData room)
        {
            var projections = await Task.WhenAll(clients.Select(client => ReadRevision(client, room.Id, room.Revision)));
            foreach (var projection in projections)
            {
                CollectionAssert.AreEqual(room.Seats, projection.Seats);
                Assert.That(projection.Host, Is.EqualTo(room.Host));
            }
        }

        private static async Task<RoomData> ReadRevision(GameConnection connection, long room, ulong revision)
        {
            for (int attempt = 0; attempt < 100; attempt++)
            {
                while (connection.TryDequeue(out var item))
                    if (item.Kind == NetEventKind.Room && item.Payload is RoomData view && view.Id == room && view.Revision == revision)
                        return view;
                await Task.Delay(25);
            }
            Assert.Fail($"Missing room {room} revision {revision}");
            return null;
        }

        private static async Task Until(Func<Task<bool>> predicate)
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                if (await predicate())
                    return;
                await Task.Delay(50);
            }
            Assert.Fail("The current connection could not confirm its binding.");
        }
    }
}
