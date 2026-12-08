using System.Buffers.Binary;
using Fantasy.Async;
using Fantasy.Database;
using Game.Server.Battle;
using Game.Server.Gate;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Game.Server.Hotfix.Gate;

internal sealed class GateDatabaseException(string message, Exception inner = null) : Exception(message, inner);

internal enum StoredMatchState { Missing, Pending, Complete }

internal sealed class MongoAccess
{
    private static readonly Collation AccountCollation = new("simple");
    private readonly IMongoCollection<AccountDocument> _accounts;
    private readonly IMongoCollection<IdCounter> _counters;
    private readonly IMongoCollection<BsonDocument> _matches;
    private readonly IMongoCollection<BsonDocument> _rewards;

    public MongoAccess(IDatabase database)
    {
        var mongo = (IMongoDatabase)database.GetDatabaseInstance;
        _accounts = Collection<AccountDocument>(mongo, "accounts");
        _counters = Collection<IdCounter>(mongo, "id_counters");
        _matches = Collection<BsonDocument>(mongo, "match_results");
        _rewards = Collection<BsonDocument>(mongo, "match_rewards");
    }

    private static IMongoCollection<T> Collection<T>(IMongoDatabase database, string name)
        => database.GetCollection<T>(name)
            .WithReadPreference(ReadPreference.Primary)
            .WithWriteConcern(WriteConcern.WMajority);

    public FTask Initialize() => Run(async () =>
    {
        await _accounts.Indexes.CreateOneAsync(new CreateIndexModel<AccountDocument>(
            Builders<AccountDocument>.IndexKeys.Ascending(account => account.AccountName),
            new CreateIndexOptions { Unique = true, Collation = AccountCollation, Name = "account_name_unique" }));
        await _rewards.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
            Builders<BsonDocument>.IndexKeys.Ascending("matchId").Ascending("playerId"),
            new CreateIndexOptions { Unique = true, Name = "match_player_unique" }));
    });

    public FTask<long> FindPlayerId(string name)
        => Run(() => _accounts.Find(account => account.AccountName == name, new FindOptions { Collation = AccountCollation })
            .Project(account => account.PlayerId).FirstOrDefaultAsync());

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

    public FTask<long?> ReadBalance(long playerId)
        => Run(() => _accounts.Find(account => account.PlayerId == playerId)
            .Project(account => (long?)account.Balance).FirstOrDefaultAsync());

    public FTask<long?> IncrementBalance(long playerId, int coins) => Run(async () =>
    {
        var account = await _accounts.FindOneAndUpdateAsync(
            row => row.PlayerId == playerId && row.Balance >= 0 && row.Balance <= long.MaxValue - coins,
            Builders<AccountDocument>.Update.Inc(row => row.Balance, coins),
            new FindOneAndUpdateOptions<AccountDocument> { ReturnDocument = ReturnDocument.After });
        return account?.Balance;
    });

    public FTask<long> ReserveIds(string name, int count) => Run(async () =>
    {
        var row = await _counters.FindOneAndUpdateAsync(
            counter => counter.Name == name,
            Builders<IdCounter>.Update.Inc(counter => counter.HighWatermark, count),
            new FindOneAndUpdateOptions<IdCounter> { IsUpsert = true, ReturnDocument = ReturnDocument.After });
        return row.HighWatermark;
    });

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

    public FTask InsertMatch(MatchResult match)
    {
        var row = Encode(match);
        row.Add("settlementComplete", false);
        return Run(() => _matches.InsertOneAsync(row));
    }

    public async FTask CompleteMatch(long matchId)
    {
        await Run(() => _matches.UpdateOneAsync(Id(matchId),
            Builders<BsonDocument>.Update.Set("settlementComplete", true)));
    }

    public FTask<Reward> FindReward(long matchId, long playerId) => Run(async () =>
    {
        var filter = new BsonDocument { { "matchId", matchId }, { "playerId", playerId } };
        var row = await _rewards.Find(filter).FirstOrDefaultAsync();
        return row == null
            ? null
            : new Reward(playerId, row["coins"].AsInt32, (uint)row["outcome"].AsInt32, row["balanceAfter"].AsInt64);
    });

    public FTask InsertReward(long matchId, Reward reward)
        => Run(() => _rewards.InsertOneAsync(new BsonDocument
        {
            { "matchId", matchId }, { "playerId", reward.Player }, { "coins", reward.Coins },
            { "outcome", (int)reward.Outcome }, { "balanceAfter", reward.Balance }
        }));

    private static async FTask Run(Func<Task> operation)
    {
        await Run(async () =>
        {
            await operation();
            return true;
        });
    }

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

    private static BsonDocument Id(long id) => new("_id", id);

    /// <summary>生成冻结终局 BSON，哈希固定用小端八字节存储。</summary>
    private static BsonDocument Encode(MatchResult match)
    {
        var hash = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(hash, match.Hash);
        return new BsonDocument
        {
            { "_id", match.MatchId }, { "roomId", match.RoomId }, { "simulationVersion", (long)match.Config.SimulationVersion },
            { "mapId", (long)match.Config.MapId }, { "mapVersion", (long)match.Config.MapVersion },
            { "rulesVersion", (long)match.Config.RulesVersion }, { "finalFrame", match.FinalFrame },
            { "upperScore", (int)match.UpperScore }, { "lowerScore", (int)match.LowerScore }, { "outcome", (int)match.Outcome },
            { "finalHash", hash }, { "roster", new BsonArray(match.Roster.Select(entry => new BsonDocument
                { { "playerId", entry.PlayerId }, { "seat", (int)entry.Seat }, { "team", (int)entry.Team } })) },
            { "committedAt", DateTime.UtcNow }
        };
    }

    /// <summary>核对各冻结字段，提交时间不参与幂等比较。</summary>
    private static void Verify(BsonDocument actual, BsonDocument expected)
    {
        foreach (var field in expected)
            if (field.Name != "committedAt" && (!actual.TryGetValue(field.Name, out var value) || value != field.Value))
                throw new SettlementConflict();
    }

}
