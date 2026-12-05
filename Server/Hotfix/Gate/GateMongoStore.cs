using Fantasy.Async;
using MongoDB.Driver;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

public sealed class GateMongoStore
{
    private const int IdBlockSize = 128;
    private static readonly Collation AccountCollation = new("simple");
    private readonly Dictionary<string, IdBlock> _blocks = new();
    private readonly IMongoCollection<AccountDocument> _accounts;
    private readonly IMongoCollection<IdCounter> _counters;
    public IMongoDatabase Database { get; }

    public GateMongoStore(IMongoDatabase database)
    {
        Database = database;
        _accounts = database.GetCollection<AccountDocument>("accounts").WithWriteConcern(WriteConcern.WMajority);
        _counters = database.GetCollection<IdCounter>("id_counters").WithWriteConcern(WriteConcern.WMajority);
    }

    public async FTask Initialize()
    {
        var index = new CreateIndexModel<AccountDocument>(
            Builders<AccountDocument>.IndexKeys.Ascending(account => account.AccountName),
            new CreateIndexOptions { Unique = true, Collation = AccountCollation, Name = "account_name_unique" });
        await _accounts.Indexes.CreateOneAsync(index);
        foreach (string name in new[] { "playerId", "roomId", "matchId" })
            _blocks[name] = await Reserve(name);
    }

    public async FTask<AccountDocument> FindOrCreate(string name)
    {
        var existing = await Find(name);
        if (existing != null)
            return existing;
        var candidate = new AccountDocument { PlayerId = await NextId("playerId"), AccountName = name };
        try
        {
            await _accounts.InsertOneAsync(candidate);
            return candidate;
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            existing = await Find(name);
            if (existing != null)
                return existing;
            throw;
        }
    }

    private Task<AccountDocument> Find(string name)
        => _accounts.Find(account => account.AccountName == name, new FindOptions { Collation = AccountCollation })
            .FirstOrDefaultAsync();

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

    private async FTask<IdBlock> Reserve(string name) => await ReserveRange(name);

    private async Task<IdBlock> ReserveRange(string name)
    {
        var row = await _counters.FindOneAndUpdateAsync(counter => counter.Name == name,
            Builders<IdCounter>.Update.Inc(counter => counter.HighWatermark, IdBlockSize),
            new FindOneAndUpdateOptions<IdCounter> { IsUpsert = true, ReturnDocument = ReturnDocument.After });
        return new IdBlock { Next = row.HighWatermark - IdBlockSize + 1, End = row.HighWatermark };
    }

    private sealed class IdBlock
    {
        internal long Next, End;
        internal Task<IdBlock> Pending;
    }
}
