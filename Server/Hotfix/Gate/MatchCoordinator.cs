using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Network.Interface;
using Fantasy.Platform.Net;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Gate;
using MongoDB.Driver;
using System.Security.Cryptography;

namespace Game.Server.Hotfix.Gate;

public static class MatchCoordinator
{
    private static string _dropStartReply = Environment.GetEnvironmentVariable("DEMO_QA_DROP_START_REPLY");
    private static long BattleRoot => SceneConfigData.Instance.Get(1002).Address;

    public static async FTask<GameError> Start(Session session, long roomId, ulong requestId,
        ulong revision, G2C_StartMatchResponse response)
    {
        if (!GateAccountSystem.TryCurrent(session, out var binding))
            return GameError.NotAuthenticated;
        if (requestId == 0)
            return GameError.InvalidRequest;

        var scene = session.Scene;
        var rooms = scene.GetComponent<GateRoomComponent>();
        var matches = scene.GetComponent<GateMatchesComponent>();
        var key = new RoomRequestKey(binding.Stamp.PlayerId, RoomOperation.Start, requestId);
        var parameters = new RoomRequest(roomId, Revision: revision);
        if (matches.Starts.TryGetValue(key, out var previous))
            return Respond(previous, parameters, response);

        var error = CanStart(rooms, key.PlayerId, roomId, revision, out var room);
        if (error != GameError.None)
            return error;
        long id;
        try { id = await scene.GetComponent<GatePersistence>().Store.NextId("matchId"); }
        catch (Exception failure) when (failure is MongoException or TimeoutException) { return GameError.DatabaseUnavailable; }

        // 取对局 ID 期间房间或会话可能变化，冻结参赛名单前需要重新核验。
        if (!GateAccountSystem.TryCurrent(session, out var current) || current.Stamp != binding.Stamp)
            return GameError.SessionReplaced;
        if (matches.Starts.TryGetValue(key, out previous))
            return Respond(previous, parameters, response);
        error = CanStart(rooms, key.PlayerId, roomId, revision, out room);
        if (error != GameError.None)
            return error;

        var accounts = scene.GetComponent<GateAccountComponent>();
        var config = BattleRelease.Load(out _);
        uint seed = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
        var roster = room.Members.Values.OrderBy(member => member.Seat).Select(member =>
            new FrozenSeat(member.PlayerId, (byte)member.Seat, member.Seat < 3 ? Team.Upper : Team.Lower,
                accounts.Current.TryGetValue(member.PlayerId, out var active) ? active.Stamp.Version : 0)).ToArray();
        var match = new GateMatch
        {
            Id = id, RoomId = room.Id, Key = config.Key, Seed = seed == 0 ? 1u : seed, Roster = roster,
            JoinOrders = room.Members.ToDictionary(pair => pair.Key, pair => pair.Value.JoinOrder),
            RequestKey = key, StartRequest = parameters
        };
        // 发起跨场景 RPC 前先登记请求和对局，开局重试才能沿用同一个 MatchId。
        matches.Starts.Add(key, match);
        matches.Matches.Add(match.Id, match);
        room.ActiveMatchId = match.Id;
        room.Phase = RoomPhase.Starting;
        RoomSystem.Commit(scene, room);
        match.Revision = room.Revision;
        Coordinate(scene, rooms, match).Coroutine();
        return Respond(match, parameters, response);
    }

    private static GameError CanStart(GateRoomComponent rooms, long player, long id, ulong revision, out Room room)
    {
        if (!rooms.Rooms.TryGetValue(id, out room) || !room.Members.ContainsKey(player))
            return GameError.RoomContextChanged;
        if (room.Host != player)
            return GameError.NotRoomHost;
        if (room.Phase != RoomPhase.Waiting)
            return GameError.RoomUnavailable;
        if (room.Revision != revision)
            return GameError.StaleRoomRevision;
        if (room.Members.Values.Any(member => member.PendingSettlementMatchId != 0))
            return GameError.SettlementPending;
        if (!room.Seats.Take(3).Any(seat => seat != 0) || !room.Seats.Skip(3).Any(seat => seat != 0) ||
            room.Members.Values.Any(member => member.Seat < 0 || member.PlayerId != player && !member.Ready))
            return GameError.StartConditions;
        return GameError.None;
    }

    private static GameError Respond(GateMatch match, RoomRequest parameters, G2C_StartMatchResponse response)
    {
        if (parameters != match.StartRequest)
            return GameError.RequestConflict;
        response.MatchId = match.Id;
        response.RoomRevision = match.Revision;
        response.StartStatus = match.Status is MatchStatus.Active or MatchStatus.Finished ? 2u : 1u;
        return match.Status is MatchStatus.Aborted or MatchStatus.Failed ? GameError.MatchUnavailable : GameError.None;
    }

    private static async FTask Coordinate(Scene scene, GateRoomComponent rooms, GateMatch match)
    {
        match.CoordinationInFlight = true;
        // 回包超时后先查询 Battle 对同一个 MatchId 已经做到哪一步，再决定继续还是中止。
        bool resolveFirst = false;
        int attempts = 0;
        try
        {
            while (!scene.IsDisposed)
            {
                MatchStatus observed = MatchStatus.Unknown;
                try
                {
                    if (attempts >= 4)
                    {
                        using var canceled = await scene.Call(BattleRoot, new G2B_AbortMatchStartRequest { MatchId = match.Id }) as B2G_AbortMatchStartResponse;
                        if (canceled?.ErrorCode == 0)
                            observed = (MatchStatus)canceled.Status;
                    }
                    else if (resolveFirst)
                    {
                        using var status = await scene.Call(BattleRoot, new G2B_QueryMatchStatusRequest { MatchId = match.Id }) as B2G_QueryMatchStatusResponse;
                        if (status?.ErrorCode == 0)
                        {
                            observed = (MatchStatus)status.Status;
                            Log.Info($"Start reconciliation match={match.Id} status={observed}.");
                        }
                    }

                    if (attempts < 4 && observed is (MatchStatus.Unknown or MatchStatus.Creating or MatchStatus.Created))
                        observed = await CreateAndActivate(scene, match);
                }
                catch (Exception error)
                {
                    Log.Warning($"Opening match {match.Id}: {error.Message}");
                }

                if (observed is MatchStatus.Active or MatchStatus.Finished or MatchStatus.Failed or MatchStatus.Aborted)
                {
                    ApplyStatus(scene, rooms, match, observed);
                    return;
                }
                resolveFirst = true;
                attempts++;
                await scene.TimerComponent.Net.WaitAsync(120);
            }
        }
        finally
        {
            match.CoordinationInFlight = false;
        }
    }

    private static async FTask<MatchStatus> CreateAndActivate(Scene scene, GateMatch match)
    {
        var create = new G2B_CreateMatchRequest
        {
            MatchId = match.Id, RoomId = match.RoomId, GateAddress = scene.Address, RandomSeed = match.Seed,
            SimulationVersion = match.Key.SimulationVersion, MapId = match.Key.MapId,
            MapVersion = match.Key.MapVersion, RulesVersion = match.Key.RulesVersion
        };
        foreach (var seat in match.Roster)
            create.Roster.Add(new CreateMatchSeat { PlayerId = seat.PlayerId, Seat = seat.Seat, Team = (uint)seat.Team,
                InitialSessionVersion = seat.SessionVersion });
        using var result = await scene.Call(BattleRoot, create) as B2G_CreateMatchResponse;
        if (result == null || result.ErrorCode != 0)
            return result?.ErrorCode == (uint)GameError.MatchConflict ? MatchStatus.Failed : MatchStatus.Unknown;
        var status = (MatchStatus)result.Status;
        if (_dropStartReply == "Create")
        {
            _dropStartReply = null;
            Log.Info($"QA discarded first CreateMatch reply for match={match.Id} after commit.");
            return MatchStatus.Unknown;
        }
        match.BattleAddress = result.BattleAddress;
        if (status != MatchStatus.Created)
            return status;

        await MatchRecovery.Flush(scene, match);
        var activation = new G2B_ActivateMatchRequest { MatchId = match.Id };
        var accounts = scene.GetComponent<GateAccountComponent>();
        var rooms = scene.GetComponent<GateRoomComponent>();
        // 创建回复中的地址只可发给仍符合开局成员身份和会话版本的玩家。
        foreach (var input in result.Bindings)
        {
            if (!accounts.Current.TryGetValue(input.PlayerId, out var binding) || binding.Session.IsDisposed ||
                binding.Stamp.Version != input.SessionVersion || match.LeftPlayers.Contains(input.PlayerId) ||
                !RoomSystem.TryMember(rooms, input.PlayerId, match.RoomId, match.JoinOrders[input.PlayerId], out var room, out _) ||
                room.ActiveMatchId != match.Id)
                continue;
            InstallRoute(binding, match.Id, input.InputAddress);
            activation.Receivers.Add(new StartReceiver
            {
                PlayerId = input.PlayerId, SessionVersion = input.SessionVersion, GateSessionAddress = binding.Stamp.Address
            });
        }

        using var active = await scene.Call(match.BattleAddress, activation) as B2G_ActivateMatchResponse;
        if (_dropStartReply == "Activate" && active?.ErrorCode == 0)
        {
            _dropStartReply = null;
            Log.Info($"QA discarded first ActivateMatch reply for match={match.Id} after commit.");
            return MatchStatus.Unknown;
        }
        return active?.ErrorCode == 0 ? (MatchStatus)active.Status : MatchStatus.Unknown;
    }

    public static void InstallRoute(SessionBinding binding, long id, long address)
    {
        if (binding.RoutedMatchId == id && binding.InputAddress == address)
            return;
        var route = binding.Session.GetOrAddComponent<RouteComponent>();
        route.RemoveAddress(RouteType.BattleInputRoute);
        route.AddAddress(RouteType.BattleInputRoute, address);
        binding.RoutedMatchId = id;
        binding.InputAddress = address;
    }

    public static void RemoveRoute(SessionBinding binding, long matchId)
    {
        // 迟到的清理请求只删除自己所属对局的路由，避免切断玩家新开的对局。
        if (binding.RoutedMatchId != matchId)
            return;
        if (!binding.Session.IsDisposed)
            binding.Session.GetComponent<RouteComponent>()?.RemoveAddress(RouteType.BattleInputRoute);
        binding.RoutedMatchId = 0;
        binding.InputAddress = 0;
    }

    private static void ApplyStatus(Scene scene, GateRoomComponent rooms, GateMatch match, MatchStatus status)
    {
        if (match.Settled)
            return;
        match.Status = status;
        bool success = status is MatchStatus.Active or MatchStatus.Finished;
        if (!success)
        {
            var accounts = scene.GetComponent<GateAccountComponent>();
            foreach (var player in match.Roster)
                if (accounts.Current.TryGetValue(player.PlayerId, out var binding))
                    RemoveRoute(binding, match.Id);
        }

        if (!rooms.Rooms.TryGetValue(match.RoomId, out var room) || room.ActiveMatchId != match.Id)
            return;
        room.Phase = success ? RoomPhase.InMatch : RoomPhase.Waiting;
        if (!success)
            room.ActiveMatchId = 0;
        RoomSystem.Commit(scene, room);
        match.Revision = room.Revision;
    }
}

public sealed class StartMatchHandler : MessageRPC<C2G_StartMatchRequest, G2C_StartMatchResponse>
{
    protected override async FTask Run(Session session, C2G_StartMatchRequest request, G2C_StartMatchResponse response, Action reply)
    {
        response.ErrorCode = (uint)await MatchCoordinator.Start(session, request.RoomId, request.RequestId, request.ExpectedRevision, response);
    }
}
