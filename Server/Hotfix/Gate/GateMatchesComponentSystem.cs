using Game.Server.Gate;

namespace Game.Server.Hotfix.Gate;

/// <summary>管理 Gate 对局登记的对局 ID 与开局请求索引。</summary>
public static class GateMatchesComponentSystem
{
    /// <summary>在同一段 Gate 执行中登记对局与开局回执。调用者已复核请求号且刚取得未使用的对局 ID。</summary>
    public static void RegisterStart(this GateMatchesComponent matches, RoomRequestKey key, GateMatch match)
    {
        matches.Matches.Add(match.Id, match);
        matches.Starts.Add(key, match);
    }
}
