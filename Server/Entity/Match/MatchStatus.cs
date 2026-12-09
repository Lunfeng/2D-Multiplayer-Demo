namespace Game.Server.Battle;

/// <summary>Battle 与 Gate 使用的对局阶段。</summary>
public enum MatchStatus : uint { Unknown, Creating, Created, Active, Finished, Failed }
