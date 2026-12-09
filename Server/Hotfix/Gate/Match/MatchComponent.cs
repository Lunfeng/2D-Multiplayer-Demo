using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using Fantasy.Entitas;
using Fantasy.Platform.Net;
using Game.Battle.Core;
using Game.Network;
using Game.Server.Battle;
using Game.Server.Gate;
using System.Security.Cryptography;
using Game.Server.Hotfix.Gate.Database;

namespace Game.Server.Hotfix.Gate;

/// <summary>开局业务结果，记录对局、房间版本与协议阶段。</summary>
public readonly record struct StartMatchResult(GameError Error, long MatchId = 0, ulong Revision = 0, uint Status = 0);

/// <summary>管理 Gate 单局登记及开局、回场、退场和结算业务。</summary>
public sealed class MatchComponent : Entity
{
    private readonly Dictionary<long, GateMatch> _matches = new();

    private static long BattleRoot => SceneConfigData.Instance.Get(1002).Address;

    /// <summary>校验开局并冻结参赛名单，取得 ID 后登记对局。</summary>
    public async FTask<StartMatchResult> StartAsync(Session session, long roomId, ulong revision)
    {
        var accounts = Scene.GetComponent<GateAccountComponent>();
        if (!accounts.TryGetCurrent(session, out var onlinePlayer))
            return new StartMatchResult(GameError.NotAuthenticated);

        var scene = Scene;
        var rooms = scene.GetComponent<GateRoomComponent>();
        var error = rooms.CanStartMatch(onlinePlayer.PlayerId, roomId, revision, out var room);
        if (error != GameError.None)
            return new StartMatchResult(error);
        uint seed = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
        var roster = room.Members.OrderBy(member => member.Seat).Select(member =>
            new FrozenSeat(member.PlayerId, (byte)member.Seat, member.Seat < 3 ? Team.Blue : Team.Red)).ToArray();
        long id;
        try { id = await scene.GetComponent<GatePersistenceComponent>().Database.NextId("matchId"); }
        catch (GateDatabaseException) { return new StartMatchResult(GameError.DatabaseUnavailable); }

        var match = new GateMatch
        {
            Id = id, RoomId = room.Id, Seed = seed == 0 ? 1u : seed, Roster = roster
        };
        _matches.Add(match.Id, match);
        rooms.BeginMatch(room, match);
        OpenMatchAsync(rooms, match).Coroutine();
        return ReadStartResult(match);
    }

    /// <summary>按当前对局阶段生成开局响应。</summary>
    private static StartMatchResult ReadStartResult(GateMatch match)
    {
        uint status = match.Status is MatchStatus.Active or MatchStatus.Finished ? 2u : 1u;
        var error = match.Status == MatchStatus.Failed ? GameError.MatchUnavailable : GameError.None;
        return new StartMatchResult(error, match.Id, match.Revision, status);
    }

    /// <summary>尝试创建和激活一次，收到明确结果后更新房间。</summary>
    private async FTask OpenMatchAsync(GateRoomComponent rooms, GateMatch match)
    {
        var scene = Scene;
        try
        {
            var status = await CreateAndActivate(match);
            if (status is MatchStatus.Active or MatchStatus.Finished or MatchStatus.Failed)
                ApplyStatus(scene, rooms, match, status);
        }
        catch (Exception error)
        {
            Log.Warning($"Opening match {match.Id}: {error.Message}");
        }
    }

    /// <summary>创建 Battle SubScene，安装输入路由并激活逻辑帧。</summary>
    private async FTask<MatchStatus> CreateAndActivate(GateMatch match)
    {
        var scene = Scene;
        var create = new G2B_CreateMatchRequest
        {
            MatchId = match.Id,
            RoomId = match.RoomId,
            GateAddress = scene.Address,
            RandomSeed = match.Seed
        };
        foreach (var seat in match.Roster)
        {
            create.Roster.Add(new CreateMatchSeat
            {
                PlayerId = seat.PlayerId,
                Seat = seat.Seat,
                Team = (uint)seat.Team
            });
        }
        using var result = await scene.Call(BattleRoot, create) as B2G_CreateMatchResponse;
        if (result == null || result.ErrorCode != 0)
        {
            return result?.ErrorCode == (uint)GameError.MatchConflict
                ? MatchStatus.Failed
                : MatchStatus.Unknown;
        }
        var status = (MatchStatus)result.Status;
        match.BattleAddress = result.BattleAddress;
        if (status != MatchStatus.Created)
        {
            return status;
        }

        foreach (var playerId in match.LeftPlayers)
        {
            SendLeaveAsync(match, playerId).Coroutine();
        }
        var activation = new G2B_ActivateMatchRequest { MatchId = match.Id };
        var accounts = scene.GetComponent<GateAccountComponent>();
        foreach (var input in result.Bindings)
        {
            if (!accounts.TryGetOnlinePlayer(input.PlayerId, out var onlinePlayer) ||
                onlinePlayer.Session is not { IsDisposed: false })
                continue;

            GateBattleRoute.Install(onlinePlayer, match.Id, input.InputAddress);
            activation.Receivers.Add(new StartReceiver
            {
                PlayerId = input.PlayerId,
                GateSessionAddress = onlinePlayer.SessionAddress
            });
        }

        using var active = await scene.Call(match.BattleAddress, activation) as B2G_ActivateMatchResponse;
        return active?.ErrorCode == 0
            ? (MatchStatus)active.Status
            : MatchStatus.Unknown;
    }

    /// <summary>处理 Battle 的开局终态。失败时撤路由，房间阶段交由房间组件提交。</summary>
    private static void ApplyStatus(Scene scene, GateRoomComponent rooms, GateMatch match, MatchStatus status)
    {
        match.Status = status;
        bool success = status is MatchStatus.Active or MatchStatus.Finished;
        if (!success)
        {
            var accounts = scene.GetComponent<GateAccountComponent>();
            foreach (var player in match.Roster)
                if (accounts.TryGetOnlinePlayer(player.PlayerId, out var onlinePlayer))
                    GateBattleRoute.Remove(onlinePlayer, match.Id);
        }

        if (success)
            rooms.ConfirmMatchStarted(match);
        else
            rooms.RollbackMatchStart(match);
    }

    /// <summary>断开旧会话的战斗输入，保留玩家的回场资格。</summary>
    public void RevokeSession(Session session, long playerId, long sessionAddress, long routedMatchId)
    {
        GateBattleRoute.Clear(session);
        if (!_matches.TryGetValue(routedMatchId, out var match) || match.BattleAddress == 0 || match.Settled)
            return;

        SendRevokeAsync(match, playerId, sessionAddress).Coroutine();
    }

    /// <summary>取消回场资格，并在 Battle 实例可用时通知退场。</summary>
    public void LeaveMatch(GatePlayer player, long id)
    {
        if (!_matches.TryGetValue(id, out var match) || !match.LeftPlayers.Add(player.PlayerId))
            return;

        GateBattleRoute.Remove(player, id);
        if (match.BattleAddress != 0)
            SendLeaveAsync(match, player.PlayerId).Coroutine();
    }

    /// <summary>向所属 Battle 场景发出撤销请求，并携带旧会话地址以限定撤销范围。</summary>
    private async FTask SendRevokeAsync(GateMatch match, long playerId, long sessionAddress)
    {
        using var response = await Scene.Call(match.BattleAddress, new G2B_RevokeBattleBindingRequest
        {
            MatchId = match.Id, PlayerId = playerId, GateSessionAddress = sessionAddress
        });
    }

    /// <summary>通知所属 Battle 场景将指定参赛者设为退场。</summary>
    private async FTask SendLeaveAsync(GateMatch match, long playerId)
    {
        using var response = await Scene.Call(match.BattleAddress, new G2B_LeaveBattleRequest
        {
            MatchId = match.Id, PlayerId = playerId
        });
    }

    /// <summary>认证恢复请求并核对原房成员和活动对局，保持错误码的判定顺序。</summary>
    private GameError ResolveRequest(Session session, long matchId, ulong requestId,
        out GatePlayer player, out GateMatch match)
    {
        var accounts = Scene.GetComponent<GateAccountComponent>();
        match = null;
        if (!accounts.TryGetCurrent(session, out player))
            return GameError.NotAuthenticated;
        if (requestId == 0)
            return GameError.InvalidRequest;

        if (!_matches.TryGetValue(matchId, out match) ||
            !Eligible(match, player))
            return GameError.MatchUnavailable;
        if (match.Status == MatchStatus.Creating)
            return GameError.RoomUnavailable;
        if (match.Status != MatchStatus.Active || match.BattleAddress == 0)
            return GameError.MatchUnavailable;

        return GameError.None;
    }

    /// <summary>换绑 Battle 会话，收到成功回包后安装输入路由。</summary>
    public async FTask<GameError> ResumeBattleAsync(Session session, long matchId, ulong requestId)
    {
        var error = ResolveRequest(session, matchId, requestId, out var player, out var match);
        if (error != GameError.None)
            return error;

        using var result = await Scene.Call(match.BattleAddress, new G2B_ResumeBattleRequest
        {
            MatchId = matchId, PlayerId = player.PlayerId,
            GateSessionAddress = player.SessionAddress, RequestId = requestId
        }) as B2G_ResumeBattleResponse;
        if (result == null || result.ErrorCode != 0 || result.InputAddress == 0 ||
            player.Session is not { IsDisposed: false })
            return GameError.MatchUnavailable;

        GateBattleRoute.Install(player, matchId, result.InputAddress);
        return GameError.None;
    }

    /// <summary>核对当前房间对局和座位，防止退房重进后恢复旧局。</summary>
    private bool Eligible(GateMatch match, GatePlayer player)
        => Scene is { IsDisposed: false } scene && !match.Settled && !match.LeftPlayers.Contains(player.PlayerId) &&
           scene.GetComponent<GateRoomComponent>().TryMember(player.PlayerId, match.RoomId,
               out var room, out var member) && room.ActiveMatchId == match.Id && member.Seat >= 0;

    /// <summary>核对冻结参赛名单并执行一次结算。</summary>
    public async FTask<GameError> SettleAsync(MatchResult result)
    {
        if (!_matches.TryGetValue(result.MatchId, out var match) || match.SettlementStarted)
            return GameError.MatchUnavailable;
        if (!Matches(match, result))
            return GameError.MatchConflict;

        match.SettlementStarted = true;
        return await PersistSettlementAsync(Scene, match, result);
    }

    /// <summary>为登录回房复制待展示的结算视图，保留组件内存中的原始消息。</summary>
    public bool TryGetSettlement(long matchId, long playerId, out SettlementView settlement)
    {
        settlement = null;
        if (matchId == 0 || !_matches.TryGetValue(matchId, out var match) ||
            !match.SettlementViews.TryGetValue(playerId, out var view))
            return false;

        settlement = view.DeepCopy();
        return true;
    }

    /// <summary>持久化终局和奖励，然后发布结算。</summary>
    private static async FTask<GameError> PersistSettlementAsync(Scene scene, GateMatch match, MatchResult result)
    {
        var database = scene.GetComponent<GatePersistenceComponent>().Database;
        try
        {
            await database.RecordMatchResult(result);
            var accounts = scene.GetComponent<GateAccountComponent>();
            var rewards = new List<Reward>(result.Roster.Length);
            foreach (var player in result.Roster.OrderBy(entry => entry.PlayerId))
            {
                var gatePlayer = accounts.GetOrCreatePlayer(player.PlayerId);
                var balanceLock = gatePlayer.BalanceLock;
                long balance;
                await balanceLock.WaitAsync();
                try
                {
                    var reward = await database.ApplyReward(result, player);
                    rewards.Add(reward.Receipt);
                    balance = reward.CurrentBalance;
                    gatePlayer.Balance = balance;
                }
                finally
                {
                    balanceLock.Release();
                }

                if (gatePlayer.Session is { IsDisposed: false } session)
                    session.Send(new G2C_AccountBalanceChanged { PlayerId = player.PlayerId, Balance = balance });
            }

            await database.CompleteMatch(result.MatchId);
            Publish(scene, match, result, rewards);
            return GameError.None;
        }
        catch (SettlementConflict) { return GameError.MatchConflict; }
        catch (InvalidDataException failure)
        {
            Log.Error(failure);
            return GameError.MatchConflict;
        }
        catch (GateDatabaseException failure)
        {
            Log.Warning(failure.Message);
            return GameError.DatabaseUnavailable;
        }
    }

    /// <summary>核对结算仍属于 Gate 原登记的房间和冻结名单。</summary>
    private static bool Matches(GateMatch known, MatchResult result)
        => known.RoomId == result.RoomId &&
           known.Status != MatchStatus.Failed &&
           known.Roster.Select(entry => (entry.PlayerId, entry.Seat, entry.Team))
               .SequenceEqual(result.Roster.Select(entry => (entry.PlayerId, entry.Seat, entry.Team)));

    /// <summary>同步投影已持久化结算并下发消息。先发 MatchFinished，再广播房间版本。</summary>
    private static void Publish(Scene scene, GateMatch match, MatchResult result, List<Reward> rewards)
    {
        var accounts = scene.GetComponent<GateAccountComponent>();
        var rooms = scene.GetComponent<GateRoomComponent>();
        match.Settled = true;
        match.Status = MatchStatus.Finished;
        bool hasRoom = rooms.TryApplyMatchSettlement(match, out var room);
        foreach (var reward in rewards)
        {
            long player = reward.Player;
            accounts.TryGetOnlinePlayer(player, out var onlinePlayer);
            if (onlinePlayer != null)
                GateBattleRoute.Remove(onlinePlayer, match.Id);
            // 金币按开局名单发放。结算页只交给仍保有原房间成员身份的玩家。
            if (hasRoom && room.FindMember(player)?.PendingSettlementMatchId == match.Id)
            {
                var view = new SettlementView { MatchId = match.Id, RoomId = room.Id,
                    UpperScore = result.Blue, LowerScore = result.Red, PlayerOutcome = reward.Outcome,
                    RewardCoins = reward.Coins, Balance = reward.Balance };
                match.SettlementViews[player] = view;
                if (onlinePlayer != null && !onlinePlayer.Session.IsDisposed)
                    onlinePlayer.Session.Send(new G2C_MatchFinished { Settlement = view.DeepCopy() });
            }
        }
        if (hasRoom)
            rooms.Broadcast(room);
        Log.Info($"Settlement persisted and projected match={match.Id} rewards={rewards.Count}");
    }
}
