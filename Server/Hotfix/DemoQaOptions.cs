namespace Game.Server.Hotfix;

/// <summary>读取仅供联调使用的环境开关，各流程自己记录已经触发的一次性故障。</summary>
internal static class DemoQaOptions
{
    internal static readonly string DropStartReply = Environment.GetEnvironmentVariable("DEMO_QA_DROP_START_REPLY");
    internal static readonly bool RevokeRace = IsEnabled("DEMO_QA_REVOKE_RACE");
    internal static readonly bool AbortSettlement = IsEnabled("DEMO_QA_ABORT_SETTLEMENT");
    internal static readonly bool UnknownSettlement = IsEnabled("DEMO_QA_UNKNOWN_SETTLEMENT");
    internal static readonly bool LoseSettlementAck = IsEnabled("DEMO_QA_LOSE_SETTLEMENT_ACK");
    internal static readonly bool ParallelSettlement = IsEnabled("DEMO_QA_PARALLEL_SETTLEMENT");
    internal static readonly int BattleClockMultiplier = IsEnabled("DEMO_QA_BATTLE_FAST_CLOCK") ? 120 : 1;

    /// <summary>读取约定为 1 时开启的联调选项。</summary>
    private static bool IsEnabled(string name) => Environment.GetEnvironmentVariable(name) == "1";
}
