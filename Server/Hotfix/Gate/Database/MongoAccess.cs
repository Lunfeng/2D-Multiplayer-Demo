using Fantasy.Async;
using Fantasy.Database;
using Game.Server.Battle;
using Game.Server.Gate;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Game.Server.Hotfix.Gate.Database;

/// <summary>封装 Gate 持久化失败，并保留底层数据库异常供排查。</summary>
internal sealed class GateDatabaseException(string message, Exception inner = null) : Exception(message, inner);

internal enum StoredMatchState { Missing, Pending, Complete }

internal sealed class MongoAccess
{
    private static readonly Collation AccountCollation = new("simple");
    private readonly IMongoCollection<AccountDocument> _accounts;
    private readonly IMongoCollection<IdCounter> _counters;
    private readonly IMongoCollection<BsonDocument> _matches;
    private readonly IMongoCollection<BsonDocument> _rewards;

    /// <summary>从 Fantasy 数据库实例取得账号、计数器、赛果和奖励集合。</summary>
    public MongoAccess(IDatabase database)
    {
        var mongo = (IMongoDatabase)database.GetDatabaseInstance;
        _accounts = Collection<AccountDocument>(mongo, "accounts");
        _counters = Collection<IdCounter>(mongo, "id_counters");
        _matches = Collection<BsonDocument>(mongo, "match_results");
        _rewards = Collection<BsonDocument>(mongo, "match_rewards");
    }

    /// <summary>获取指定集合，并统一使用主节点读取和多数确认写入。</summary>
    private static IMongoCollection<T> Collection<T>(IMongoDatabase database, string name)
        => database.GetCollection<T>(name)
            .WithReadPreference(ReadPreference.Primary)
            .WithWriteConcern(WriteConcern.WMajority);

    /// <summary>建立按账号名以及按对局和玩家组合键去重的唯一索引。</summary>
    public FTask Initialize() => Run(async () =>
    {
        await _accounts.Indexes.CreateOneAsync(new CreateIndexModel<AccountDocument>(
            Builders<AccountDocument>.IndexKeys.Ascending(account => account.AccountName),
            new CreateIndexOptions { Unique = true, Collation = AccountCollation, Name = "account_name_unique" }));
        await _rewards.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
            Builders<BsonDocument>.IndexKeys.Ascending("matchId").Ascending("playerId"),
            new CreateIndexOptions { Unique = true, Name = "match_player_unique" }));
    });

    /// <summary>按账号名查找玩家 ID，未找到时返回零。</summary>
    public FTask<long> FindPlayerId(string name)
        => Run(() => _accounts.Find(account => account.AccountName == name, new FindOptions { Collation = AccountCollation })
            .Project(account => account.PlayerId).FirstOrDefaultAsync());

    /// <summary>尝试插入新账号，遇到唯一键冲突时返回失败供调用方重新查询。</summary>
    public FTask<bool> TryInsertAccount(AccountDocument account) => Run(async () =>
    {
        try
        {
            await _accounts.InsertOneAsync(account);
            return true;
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    });

    /// <summary>查询玩家余额，账号缺失时返回空值。</summary>
    public FTask<long?> ReadBalance(long playerId)
        => Run(() => _accounts.Find(account => account.PlayerId == playerId)
            .Project(account => (long?)account.Balance).FirstOrDefaultAsync());

    /// <summary>原子增加余额并读取写入结果，同时限制负余额和整数溢出。</summary>
    public FTask<long?> IncrementBalance(long playerId, int coins) => Run(async () =>
    {
        var account = await _accounts.FindOneAndUpdateAsync(
            row => row.PlayerId == playerId && row.Balance >= 0 && row.Balance <= long.MaxValue - coins,
            Builders<AccountDocument>.Update.Inc(row => row.Balance, coins),
            new FindOneAndUpdateOptions<AccountDocument> { ReturnDocument = ReturnDocument.After });
        return account?.Balance;
    });

    /// <summary>原子递增指定计数器以预留一段 ID，返回新号段的上界。</summary>
    public FTask<long> ReserveIds(string name, int count) => Run(async () =>
    {
        var row = await _counters.FindOneAndUpdateAsync(
            counter => counter.Name == name,
            Builders<IdCounter>.Update.Inc(counter => counter.HighWatermark, count),
            new FindOneAndUpdateOptions<IdCounter> { IsUpsert = true, ReturnDocument = ReturnDocument.After });
        return row.HighWatermark;
    });

    /// <summary>核对指定对局的已存结果和结算状态，兼容早期没有完成标记的记录。</summary>
    public FTask<StoredMatchState> FindMatch(MatchResult match) => Run(async () =>
    {
        var row = await _matches.Find(Id(match.MatchId)).FirstOrDefaultAsync();
        if (row == null)
            return StoredMatchState.Missing;

        Verify(row, Encode(match));
        // The previous transaction stored a result only when the entire match was paid.
        return row.GetValue("settlementComplete", BsonBoolean.True).AsBoolean
            ? StoredMatchState.Complete
            : StoredMatchState.Pending;
    });

    /// <summary>以未完成结算的状态插入对局结果。</summary>
    public FTask InsertMatch(MatchResult match)
    {
        var row = Encode(match);
        row.Add("settlementComplete", false);
        return Run(() => _matches.InsertOneAsync(row));
    }

    /// <summary>将指定对局记录的结算完成标记设为真。</summary>
    public async FTask CompleteMatch(long matchId)
    {
        await Run(() => _matches.UpdateOneAsync(Id(matchId),
            Builders<BsonDocument>.Update.Set("settlementComplete", true)));
    }

    /// <summary>按对局和玩家读取奖励回执，记录缺失时返回空。</summary>
    public FTask<Reward> FindReward(long matchId, long playerId) => Run(async () =>
    {
        var filter = new BsonDocument { { "matchId", matchId }, { "playerId", playerId } };
        var row = await _rewards.Find(filter).FirstOrDefaultAsync();
        return row == null
            ? null
            : new Reward(playerId, row["coins"].AsInt32, (uint)row["outcome"].AsInt32, row["balanceAfter"].AsInt64);
    });

    /// <summary>按对局和玩家写入奖励回执，记录本次奖励和写入后的余额。</summary>
    public FTask InsertReward(long matchId, Reward reward)
        => Run(() => _rewards.InsertOneAsync(new BsonDocument
        {
            { "matchId", matchId }, { "playerId", reward.Player }, { "coins", reward.Coins },
            { "outcome", (int)reward.Outcome }, { "balanceAfter", reward.Balance }
        }));

    /// <summary>通过统一的数据库执行入口等待无返回值操作。</summary>
    private static async FTask Run(Func<Task> operation)
    {
        await Run(async () =>
        {
            await operation();
            return true;
        });
    }

    /// <summary>执行数据库操作，将 MongoDB 和超时异常转换为 Gate 持久化异常。</summary>
    private static async FTask<T> Run<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception error) when (error is MongoException or TimeoutException)
        {
            throw new GateDatabaseException(error.Message, error);
        }
    }

    /// <summary>构造按 BSON 主键查找记录的过滤条件。</summary>
    private static BsonDocument Id(long id) => new("_id", id);

    /// <summary>生成用于结算和比较的终局数据。</summary>
    private static BsonDocument Encode(MatchResult match)
    {
        return new BsonDocument
        {
            { "_id", match.MatchId }, { "roomId", match.RoomId },
            { "upperScore", match.Blue }, { "lowerScore", match.Red }, { "outcome", (int)match.Outcome },
            { "roster", new BsonArray(match.Roster.Select(entry => new BsonDocument
                { { "playerId", entry.PlayerId }, { "seat", entry.Seat }, { "team", (int)entry.Team } })) }
        };
    }

    /// <summary>核对持久化的结果字段，兼容旧文档中的额外字段。</summary>
    private static void Verify(BsonDocument actual, BsonDocument expected)
    {
        foreach (var field in expected)
            if (!actual.TryGetValue(field.Name, out var value) || value != field.Value)
                throw new SettlementConflict();
    }

}
