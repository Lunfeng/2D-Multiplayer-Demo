using Fantasy.Async;
using Fantasy.Database;
using Game.Server.Battle;
using Game.Server.Gate;
using Game.Server.Hotfix.Gate;

namespace Game.Server.Hotfix.Gate.Database;

/// <summary>记录一笔已发放的结算奖励及该次发放后的余额。</summary>
internal sealed record Reward(long Player, int Coins, uint Outcome, long Balance);
internal sealed class SettlementConflict : Exception { }

public sealed class DatabaseService
{
    private const int IdBlockSize = 128;
    private readonly MongoAccess _mongo;
    private readonly Dictionary<string, IdBlock> _blocks = new();

    /// <summary>用当前 World 的数据库创建 Gate 持久化服务。</summary>
    public DatabaseService(IDatabase database) => _mongo = new MongoAccess(database);

    /// <summary>初始化数据库索引，并预留玩家、房间和对局的首批 ID。</summary>
    public async FTask Initialize()
    {
        await _mongo.Initialize();
        foreach (string name in new[] { "playerId", "roomId", "matchId" })
            _blocks[name] = await ReserveRange(name);
    }

    /// <summary>按账号名读取或创建玩家，并在并发插入冲突时读取已创建的记录。</summary>
    public async FTask<long> FindOrCreateAccount(string name)
    {
        long playerId = await _mongo.FindPlayerId(name);
        if (playerId != 0)
            return playerId;

        var account = new AccountDocument { PlayerId = await NextId("playerId"), AccountName = name };
        if (await _mongo.TryInsertAccount(account))
            return account.PlayerId;

        playerId = await _mongo.FindPlayerId(name);
        return playerId != 0
            ? playerId
            : throw new GateDatabaseException($"Could not create account '{name}'.");
    }

    /// <summary>读取已存在玩家的余额，账号缺失时报告数据库错误。</summary>
    public async FTask<long> ReadBalance(long playerId)
        => await _mongo.ReadBalance(playerId)
            ?? throw new GateDatabaseException($"Account {playerId} does not exist.");

    /// <summary>核对已有终局记录，缺失时写入待结算结果。</summary>
    internal async FTask RecordMatchResult(MatchResult match)
    {
        if (await _mongo.FindMatch(match) == StoredMatchState.Missing)
            await _mongo.InsertMatch(match);
    }

    /// <summary>在奖励处理完成后将持久化对局标记为已结算。</summary>
    internal FTask CompleteMatch(long matchId) => _mongo.CompleteMatch(matchId);

    /// <summary>核对并复用已有奖励回执，首次结算时更新余额后写入回执。</summary>
    internal async FTask<(Reward Receipt, long CurrentBalance)> ApplyReward(MatchResult match, FrozenSeat player)
    {
        var (coins, outcome) = Award(match, player);
        var receipt = await _mongo.FindReward(match.MatchId, player.PlayerId);
        if (receipt != null)
        {
            if (receipt.Coins != coins || receipt.Outcome != outcome || receipt.Balance < coins)
                throw new SettlementConflict();

            return (receipt, await ReadBalance(player.PlayerId));
        }

        long balance = await _mongo.IncrementBalance(player.PlayerId, coins)
            ?? throw new InvalidDataException($"Invalid reward account {player.PlayerId}.");
        receipt = new Reward(player.PlayerId, coins, outcome, balance);
        await _mongo.InsertReward(match.MatchId, receipt);
        return (receipt, balance);
    }

    /// <summary>从本地号段发出下一个 ID，号段用尽时让并发调用共享本次申请。</summary>
    public async FTask<long> NextId(string name)
    {
        var block = _blocks[name];
        while (block.Next > block.End)
        {
            block.Pending ??= ReserveRange(name);
            var pending = block.Pending;
            try
            {
                var replacement = await pending;
                if (ReferenceEquals(_blocks[name], block))
                    _blocks[name] = replacement;
            }
            catch
            {
                if (ReferenceEquals(block.Pending, pending))
                    block.Pending = null;
                throw;
            }

            block = _blocks[name];
        }
        return block.Next++;
    }

    /// <summary>从数据库预留固定大小的号段，并换算成本地可分配的起止 ID。</summary>
    private async Task<IdBlock> ReserveRange(string name)
    {
        long end = await _mongo.ReserveIds(name, IdBlockSize);
        return new IdBlock { Next = end - IdBlockSize + 1, End = end };
    }

    private sealed class IdBlock
    {
        internal long Next, End;
        internal Task<IdBlock> Pending;
    }

    /// <summary>依据终局胜负和平局为指定参赛者计算金币和结果码。</summary>
    private static (int Coins, uint Outcome) Award(MatchResult match, FrozenSeat entry)
    {
        if (match.Outcome == Game.Battle.Core.BattleOutcome.Draw)
            return (5, 3);
        return (byte)match.Outcome == (byte)entry.Team ? (10, 1u) : (2, 2u);
    }
}
