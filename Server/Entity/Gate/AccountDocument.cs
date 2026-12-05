using MongoDB.Bson.Serialization.Attributes;

namespace Game.Server.Gate;

/// <summary>MongoDB 中持久化的账号记录，按账号名唯一，余额及版本在结算事务内一起更新。</summary>
public sealed class AccountDocument
{
    [BsonId] public long PlayerId { get; set; }
    [BsonElement("accountName")] public string AccountName { get; set; }
    [BsonElement("balance")] public long Balance { get; set; }
    [BsonElement("balanceVersion")] public long BalanceVersion { get; set; }
}

/// <summary>MongoDB 中各类 ID 的分配上界，Gate 每次原子预留一段连续 ID。</summary>
public sealed class IdCounter
{
    [BsonId] public string Name { get; set; }
    [BsonElement("highWatermark")] public long HighWatermark { get; set; }
}
