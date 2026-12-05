using MongoDB.Bson.Serialization.Attributes;

namespace Game.Server.Gate;

public sealed class AccountDocument
{
    [BsonId] public long PlayerId { get; set; }
    [BsonElement("accountName")] public string AccountName { get; set; }
    [BsonElement("balance")] public long Balance { get; set; }
    [BsonElement("balanceVersion")] public long BalanceVersion { get; set; }
}

public sealed class IdCounter
{
    [BsonId] public string Name { get; set; }
    [BsonElement("highWatermark")] public long HighWatermark { get; set; }
}
