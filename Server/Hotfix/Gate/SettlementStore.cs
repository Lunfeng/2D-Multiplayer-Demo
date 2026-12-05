using System.Buffers.Binary;
using Fantasy;
using Game.Server.Battle;
using Game.Server.Gate;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Game.Server.Hotfix.Gate;

public sealed record Reward(long Player, int Coins, uint Outcome, long Balance, long Version);
public sealed record SettlementReceipt(Reward[] Rewards);
public sealed class SettlementConflict : Exception { }

public sealed class SettlementStore
{
    private readonly IMongoDatabase _database;
    private readonly IMongoCollection<AccountDocument> _accounts;
    private readonly IMongoCollection<BsonDocument> _results, _rewards;
    private bool _abortOnce = Environment.GetEnvironmentVariable("DEMO_QA_ABORT_SETTLEMENT") == "1";
    private bool _unknownOnce = Environment.GetEnvironmentVariable("DEMO_QA_UNKNOWN_SETTLEMENT") == "1";

    public SettlementStore(IMongoDatabase database)
    {
        _database = database;
        _accounts = database.GetCollection<AccountDocument>("accounts");
        _results = database.GetCollection<BsonDocument>("match_results");
        _rewards = database.GetCollection<BsonDocument>("match_rewards");
    }

    public async Task Initialize()
    {
        await _rewards.Indexes.CreateOneAsync(new CreateIndexModel<BsonDocument>(
            Builders<BsonDocument>.IndexKeys.Ascending("matchId").Ascending("playerId"),
            new CreateIndexOptions { Unique = true, Name = "match_player_unique" }));
    }

    public async Task<SettlementReceipt> Commit(MatchResult match, bool existingOnly)
    {
        var document = Encode(match);
        if (existingOnly)
            return await ReadCommitted(match, document);
        var before = _abortOnce ? await ReadRollbackState(match) : null;
        bool injectedAbort = false;
        try
        {
            using var session = await _database.Client.StartSessionAsync();
            var options = new TransactionOptions(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority);
            // 比赛结果、个人奖励流水和账号增量一起提交。事务内先查询已有结果，避免重试时再次发奖。
            var result = await session.WithTransactionAsync(async (transaction, cancellation) =>
            {
                var existing = await _results.Find(transaction, Id(match.MatchId)).FirstOrDefaultAsync(cancellation);
                if (existing != null)
                {
                    Verify(existing, document);
                    var rows = await _rewards.Find(transaction, new BsonDocument("matchId", match.MatchId))
                        .ToListAsync(cancellation);
                    return Decode(match, rows);
                }

                await _results.InsertOneAsync(transaction, document, cancellationToken: cancellation);
                var rewards = new List<Reward>();
                // 按 PlayerId 的固定顺序更新账号，使并发结算以一致的次序写入重叠账号。
                foreach (var player in match.Roster.OrderBy(entry => entry.PlayerId))
                {
                    (int coins, uint outcome) = Award(match, player);
                    var account = await _accounts.FindOneAndUpdateAsync<AccountDocument>(transaction,
                        Builders<AccountDocument>.Filter.Where(row => row.PlayerId == player.PlayerId && row.Balance >= 0 &&
                            row.Balance <= long.MaxValue - coins && row.BalanceVersion >= 0 && row.BalanceVersion < long.MaxValue),
                        Builders<AccountDocument>.Update.Inc(row => row.Balance, coins).Inc(row => row.BalanceVersion, 1),
                        new FindOneAndUpdateOptions<AccountDocument> { ReturnDocument = ReturnDocument.After }, cancellation);
                    if (account == null)
                        throw new InvalidDataException($"Invalid reward account {player.PlayerId}.");
                    if (_abortOnce)
                    {
                        _abortOnce = false;
                        injectedAbort = true;
                        throw new TimeoutException("QA aborted after the first account update.");
                    }
                    var reward = new Reward(player.PlayerId, coins, outcome, account.Balance, account.BalanceVersion);
                    await _rewards.InsertOneAsync(transaction, new BsonDocument
                    {
                        { "matchId", match.MatchId }, { "playerId", reward.Player }, { "coins", coins },
                        { "outcome", (int)outcome }, { "balanceAfter", reward.Balance }, { "balanceVersion", reward.Version }
                    }, cancellationToken: cancellation);
                    rewards.Add(reward);
                }
                return new SettlementReceipt(rewards.ToArray());
            }, options);
            if (_unknownOnce)
            {
                _unknownOnce = false;
                throw new TimeoutException("QA made the completed transaction outcome unavailable to its caller.");
            }
            return result;
        }
        catch (Exception error) when (error is MongoException or TimeoutException)
        {
            if (injectedAbort)
            {
                var after = await ReadRollbackState(match);
                Log.Info($"QA rollback majority reads match={match.MatchId} before={before} after={after} identical={before == after}");
                if (before != after)
                    throw new InvalidDataException($"Settlement rollback changed data for {match.MatchId}.");
            }
            // 事务超时也可能已经提交成功。先用多数派读核对结果和流水，再决定是否需要重试。
            var committed = await ReadCommitted(match, document);
            if (committed == null)
            {
                Log.Warning($"Settlement rolled back or pending match={match.MatchId}: {error.Message}");
                throw;
            }
            Log.Info($"Settlement majority read confirmed match={match.MatchId}: {error.Message}");
            return committed;
        }
    }

    private async Task<string> ReadRollbackState(MatchResult match)
    {
        var filter = Builders<AccountDocument>.Filter.In(row => row.PlayerId, match.Roster.Select(row => row.PlayerId));
        var accounts = await _accounts.WithReadConcern(ReadConcern.Majority).Find(filter)
            .SortBy(row => row.PlayerId).ToListAsync();
        var results = await _results.WithReadConcern(ReadConcern.Majority).CountDocumentsAsync(Id(match.MatchId));
        var rewards = await _rewards.WithReadConcern(ReadConcern.Majority)
            .CountDocumentsAsync(new BsonDocument("matchId", match.MatchId));
        return $"results:{results},rewards:{rewards},accounts:{string.Join('|', accounts.Select(row => $"{row.PlayerId}/{row.Balance}/{row.BalanceVersion}"))}";
    }

    private async Task<SettlementReceipt> ReadCommitted(MatchResult match, BsonDocument expected)
    {
        var existing = await _results.WithReadConcern(ReadConcern.Majority).Find(Id(match.MatchId)).FirstOrDefaultAsync();
        if (existing == null)
            return null;
        Verify(existing, expected);
        var rows = await _rewards.WithReadConcern(ReadConcern.Majority)
            .Find(new BsonDocument("matchId", match.MatchId)).ToListAsync();
        return Decode(match, rows);
    }

    private static BsonDocument Id(long id) => new("_id", id);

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

    private static void Verify(BsonDocument actual, BsonDocument expected)
    {
        foreach (var field in expected)
            if (field.Name != "committedAt" && (!actual.TryGetValue(field.Name, out var value) || value != field.Value))
                throw new SettlementConflict();
    }

    private static SettlementReceipt Decode(MatchResult match, List<BsonDocument> rows)
    {
        if (rows.Count != match.Roster.Length)
            throw new InvalidDataException($"Settlement {match.MatchId} has an incomplete reward ledger.");
        var byPlayer = rows.ToDictionary(row => row["playerId"].AsInt64);
        var rewards = new List<Reward>();
        foreach (var player in match.Roster)
        {
            var (coins, outcome) = Award(match, player);
            if (!byPlayer.TryGetValue(player.PlayerId, out var row) || row["coins"].AsInt32 != coins ||
                row["outcome"].AsInt32 != outcome || row["balanceAfter"].AsInt64 < coins || row["balanceVersion"].AsInt64 <= 0)
                throw new InvalidDataException($"Settlement {match.MatchId} has an invalid reward for {player.PlayerId}.");
            rewards.Add(new Reward(player.PlayerId, coins, outcome, row["balanceAfter"].AsInt64, row["balanceVersion"].AsInt64));
        }
        return new SettlementReceipt(rewards.ToArray());
    }

    private static (int Coins, uint Outcome) Award(MatchResult match, FrozenSeat entry)
    {
        if (match.Outcome == Game.Battle.Core.BattleOutcome.Draw)
            return (5, 3);
        return (byte)match.Outcome == (byte)entry.Team ? (10, 1u) : (2, 2u);
    }
}
