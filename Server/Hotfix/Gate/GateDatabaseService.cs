using Fantasy.Async;
using Fantasy.Database;
using Game.Server.Battle;
using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

internal sealed record Reward(long Player, int Coins, uint Outcome, long Balance);
internal sealed class SettlementConflict : Exception { }

public sealed class GateDatabaseService
{
    private const int IdBlockSize = 128;
    private readonly MongoAccess _mongo;
    private readonly Dictionary<string, IdBlock> _blocks = new();

    public GateDatabaseService(IDatabase database) => _mongo = new MongoAccess(database);

    public async FTask Initialize()
    {
        await _mongo.Initialize();
        foreach (string name in new[] { "playerId", "roomId", "matchId" })
            _blocks[name] = await ReserveRange(name);
    }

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

    public async FTask<long> ReadBalance(long playerId)
        => await _mongo.ReadBalance(playerId)
            ?? throw new GateDatabaseException($"Account {playerId} does not exist.");

    internal async FTask RecordMatchResult(MatchResult match)
    {
        if (await _mongo.FindMatch(match) == StoredMatchState.Missing)
            await _mongo.InsertMatch(match);
    }

    internal async FTask<bool> IsMatchComplete(MatchResult match)
        => await _mongo.FindMatch(match) == StoredMatchState.Complete;

    internal FTask CompleteMatch(long matchId) => _mongo.CompleteMatch(matchId);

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

    private static (int Coins, uint Outcome) Award(MatchResult match, FrozenSeat entry)
    {
        if (match.Outcome == Game.Battle.Core.BattleOutcome.Draw)
            return (5, 3);
        return (byte)match.Outcome == (byte)entry.Team ? (10, 1u) : (2, 2u);
    }
}
