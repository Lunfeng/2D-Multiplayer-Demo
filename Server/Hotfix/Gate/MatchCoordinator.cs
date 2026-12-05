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

/// <summary>开局业务结果，记录重试可查询的对局、房间版本与协议阶段。</summary>
public readonly record struct StartMatchResult(GameError Error, long MatchId = 0, ulong Revision = 0, uint Status = 0);

/// <summary>编排 Gate 到 Battle 的开局请求，协调会话资格、开局回执和跨场景状态。</summary>
public static class MatchCoordinator
{
    private static string _dropStartReply = DemoQaOptions.DropStartReply;
    private static long BattleRoot => SceneConfigData.Instance.Get(1002).Address;

    /// <summary>校验开局、冻结参赛名单并登记对局。取得 ID 后须复核，登记与房间提交之间保持同步。</summary>
    public static async FTask<StartMatchResult> StartAsync(Session session, long roomId, ulong requestId, ulong revision)
    {
        var accounts = session.Scene?.GetComponent<GateAccountComponent>();
        if (!accounts.TryGetCurrent(session, out var binding))
            return new StartMatchResult(GameError.NotAuthenticated);
        if (requestId == 0)
            return new StartMatchResult(GameError.InvalidRequest);

        var scene = session.Scene;
        var rooms = scene.GetComponent<GateRoomComponent>();
        var matches = scene.GetComponent<GateMatchesComponent>();
        var key = new RoomRequestKey(binding.Stamp.PlayerId, RoomOperation.Start, requestId);
        var parameters = new RoomRequest(roomId, Revision: revision);
        if (matches.Starts.TryGetValue(key, out var previous))
            return ReadStartResult(previous, parameters);

        var error = rooms.CanStartMatch(key.PlayerId, roomId, revision, out var room);
        if (error != GameError.None)
            return new StartMatchResult(error);
        long id;
        try { id = await scene.GetComponent<GatePersistenceComponent>().Store.NextId("matchId"); }
        catch (Exception failure) when (failure is MongoException or TimeoutException) { return new StartMatchResult(GameError.DatabaseUnavailable); }

        // 取对局 ID 期间房间或会话可能变化，冻结参赛名单前需要重新核验。
        if (!accounts.TryGetCurrent(session, out var current) || current.Stamp != binding.Stamp)
            return new StartMatchResult(GameError.SessionReplaced);
        if (matches.Starts.TryGetValue(key, out previous))
            return ReadStartResult(previous, parameters);
        error = rooms.CanStartMatch(key.PlayerId, roomId, revision, out room);
        if (error != GameError.None)
            return new StartMatchResult(error);

        var config = BattleRelease.Load(out _);
        uint seed = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
        var roster = room.Members.Values.OrderBy(member => member.Seat).Select(member =>
            new FrozenSeat(member.PlayerId, (byte)member.Seat, member.Seat < 3 ? Team.Upper : Team.Lower,
                accounts.TryGetBinding(member.PlayerId, out var active) ? active.Stamp.Version : 0)).ToArray();
        var match = new GateMatch
        {
            Id = id, RoomId = room.Id, Key = config.Key, Seed = seed == 0 ? 1u : seed, Roster = roster,
            JoinOrders = room.Members.ToDictionary(pair => pair.Key, pair => pair.Value.JoinOrder),
            RequestKey = key, StartRequest = parameters
        };
        // 发起跨场景 RPC 前先登记请求和对局，开局重试才能沿用同一个 MatchId。
        matches.RegisterStart(key, match);
        rooms.BeginMatch(room, match);
        Coordinate(scene, rooms, match).Coroutine();
        return ReadStartResult(match, parameters);
    }

    /// <summary>按当前对局阶段投影开局回执，重发必须匹配原参数。</summary>
    private static StartMatchResult ReadStartResult(GateMatch match, RoomRequest parameters)
    {
        if (parameters != match.StartRequest)
            return new StartMatchResult(GameError.RequestConflict);

        uint status = match.Status is MatchStatus.Active or MatchStatus.Finished ? 2u : 1u;
        var error = match.Status is MatchStatus.Aborted or MatchStatus.Failed ? GameError.MatchUnavailable : GameError.None;
        return new StartMatchResult(error, match.Id, match.Revision, status);
    }

    /// <summary>在同一对局 ID 上协调创建和激活。超时后先对账，再重试或请求中止。</summary>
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

    /// <summary>创建 Battle SubScene，先处理撤销并为仍有效的会话安装路由，再激活逻辑帧。</summary>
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
            if (!accounts.TryGetBinding(input.PlayerId, out var binding) || binding.Session.IsDisposed ||
                binding.Stamp.Version != input.SessionVersion || match.LeftPlayers.Contains(input.PlayerId) ||
                !rooms.TryMember(input.PlayerId, match.RoomId, match.JoinOrders[input.PlayerId], out var room, out _) ||
                room.ActiveMatchId != match.Id)
                continue;
            GateBattleRoute.Install(binding, match.Id, input.InputAddress);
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

    /// <summary>处理 Battle 的开局终态。失败时撤路由，房间阶段交由房间组件提交。</summary>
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
                if (accounts.TryGetBinding(player.PlayerId, out var binding))
                    GateBattleRoute.Remove(binding, match.Id);
        }

        if (success)
            rooms.ConfirmMatchStarted(match);
        else
            rooms.RollbackMatchStart(match);
    }
}

/// <summary>接收房主的开局 RPC 并填充协调结果。</summary>
public sealed class StartMatchHandler : MessageRPC<C2G_StartMatchRequest, G2C_StartMatchResponse>
{
    /// <summary>映射请求的房间版本和请求号，并填写开局回执。</summary>
    protected override async FTask Run(Session session, C2G_StartMatchRequest request, G2C_StartMatchResponse response, Action reply)
    {
        var result = await MatchCoordinator.StartAsync(session, request.RoomId, request.RequestId, request.ExpectedRevision);
        response.ErrorCode = (uint)result.Error;
        response.MatchId = result.MatchId;
        response.RoomRevision = result.Revision;
        response.StartStatus = result.Status;
    }
}
