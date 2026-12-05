using Fantasy.Async;
using MongoDB.Driver;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

/// <summary>为 Gate 查建账号并预留 ID 号段，使用多数派写入确认。</summary>
public sealed class GateMongoStore
{
    private const int IdBlockSize = 128;
    private static readonly Collation AccountCollation = new("simple");
    private readonly Dictionary<string, IdBlock> _blocks = new();
    private readonly IMongoCollection<AccountDocument> _accounts;
    private readonly IMongoCollection<IdCounter> _counters;
    public IMongoDatabase Database { get; }

    /// <summary>绑定 Gate World 的数据库和账号、计数器集合。</summary>
    public GateMongoStore(IMongoDatabase database)
    {
        Database = database;
        _accounts = database.GetCollection<AccountDocument>("accounts").WithWriteConcern(WriteConcern.WMajority);
        _counters = database.GetCollection<IdCounter>("id_counters").WithWriteConcern(WriteConcern.WMajority);
    }

    /// <summary>建立区分大小写的账号名唯一索引，并预留三类业务 ID 的首个号段。</summary>
    public async FTask Initialize()
    {
        var index = new CreateIndexModel<AccountDocument>(
            Builders<AccountDocument>.IndexKeys.Ascending(account => account.AccountName),
            new CreateIndexOptions { Unique = true, Collation = AccountCollation, Name = "account_name_unique" });
        await _accounts.Indexes.CreateOneAsync(index);
        foreach (string name in new[] { "playerId", "roomId", "matchId" })
            _blocks[name] = await Reserve(name);
    }

    /// <summary>读取已有账号或持久化新账号。同名并发插入冲突时读取获胜记录，共用同一个玩家 ID。</summary>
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

    /// <summary>按与唯一索引一致的排序规则精确查询账号名。</summary>
    private Task<AccountDocument> Find(string name)
        => _accounts.Find(account => account.AccountName == name, new FindOptions { Collation = AccountCollation })
            .FirstOrDefaultAsync();

    /// <summary>在 Gate 消费号段。多个请求耗尽同一段时共用预留任务，并只安装一份新号段。</summary>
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

    /// <summary>等待 MongoDB 驱动的预留任务，将结果接回 Fantasy 异步流程。</summary>
    private async FTask<IdBlock> Reserve(string name) => await ReserveRange(name);

    /// <summary>原子推进持久化上界，返回本次独占的闭区间。</summary>
    private async Task<IdBlock> ReserveRange(string name)
    {
        var row = await _counters.FindOneAndUpdateAsync(counter => counter.Name == name,
            Builders<IdCounter>.Update.Inc(counter => counter.HighWatermark, IdBlockSize),
            new FindOneAndUpdateOptions<IdCounter> { IsUpsert = true, ReturnDocument = ReturnDocument.After });
        return new IdBlock { Next = row.HighWatermark - IdBlockSize + 1, End = row.HighWatermark };
    }

    /// <summary>Gate 内存中的当前号段、下一个可用 ID 及耗尽时共享的预留任务。</summary>
    private sealed class IdBlock
    {
        internal long Next, End;
        internal Task<IdBlock> Pending;
    }
}
