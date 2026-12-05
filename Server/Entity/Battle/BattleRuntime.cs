using Fantasy;
using Fantasy.Entitas;
using Game.Battle.Core;

namespace Game.Server.Battle;

/// <summary>对局登记生命周期。含可查询的创建中、活动和回收后的终态。</summary>
public enum MatchStatus : uint { Unknown, Creating, Created, Active, Finished, Failed, Aborted }
/// <summary>服务端接收操作帧输入的结果，用于验证窗口、版本与重复行为。</summary>
public enum InputDisposition : byte { Accepted, AlreadyReceived, BindingInactive, MatchMismatch, OutOfWindow, InvalidInput }

/// <summary>开局冻结的玩家、座位和初始会话版本。版本为 0 表示当时无登记会话。</summary>
public readonly record struct FrozenSeat(long PlayerId, byte Seat, Team Team, ulong SessionVersion);
/// <summary>输入环形缓冲中的一项，带目标逻辑帧和会话版本，避免槽重用或换绑误用旧输入。</summary>
public readonly record struct InputSlot(int Frame, uint Sequence, ulong Version, FrameInput Input);
/// <summary>当前确认帧接收者，校验会话版本并从快照帧的下一帧起发包。</summary>
public readonly record struct BattleReceiver(long Address, ulong Version, int SendFromFrame);
/// <summary>最后一帧广播后的一次冻结结果。结算重试重用其配置、名单、分数和哈希。</summary>
public readonly record struct MatchResult(long MatchId, long RoomId, BattleConfigKey Config, int FinalFrame,
    ushort UpperScore, ushort LowerScore, BattleOutcome Outcome, ulong Hash, FrozenSeat[] Roster);

/// <summary>Battle 单局内单个座位的版本、接收方和未来输入缓冲。</summary>
public sealed class BattleSeat
{
    /// <summary>最高已安装版本，低于该版本的迟到恢复请求无效。</summary>
    public ulong HighestVersion;
    public readonly HashSet<ulong> RevokedVersions = new();
    public BattleInputBindingComponent Binding;
    public BattleReceiver Receiver;
    /// <summary>槽数决定未来 12 帧接收窗口。</summary>
    public readonly InputSlot[] Inputs = new InputSlot[12];
}

/// <summary>通过 Fantasy 地址路由接收单个座位的专属会话输入，换绑或离线后销毁。</summary>
public sealed class BattleInputBindingComponent : Entity
{
    public BattleMatch Match;
    public byte Seat;
    public ulong Version;
    public bool Enabled;
}

/// <summary>Battle Root 的对局、调度定时器及控制队列，子场景共用其帧调度。</summary>
public sealed class BattleRegistryComponent : Entity
{
    public long TimerId;
    public readonly Dictionary<long, BattleMatch> Matches = new();
    public readonly HashSet<long> Active = new();
    /// <summary>保留帧边界控制命令，参数为本轮调度的 Stopwatch 时钟刻度。</summary>
    public readonly Queue<Action<long>> Controls = new();
}

/// <summary>Battle 的单局模拟数据及结算重试状态。Root 保留终态，活动实体挂于单局 SubScene。</summary>
public sealed class BattleMatch
{
    public long MatchId, RoomId, GateAddress, ActivatedAt;
    public uint Seed;
    public MatchStatus Status;
    public SubScene Scene;
    public BattleRegistryComponent Registry;
    public BattleConfig Config;
    public BattleState State;
    public ulong Hash;
    public FrozenSeat[] Roster = Array.Empty<FrozenSeat>();
    public readonly BattleSeat[] Seats = { new(), new(), new(), new(), new(), new() };
    public readonly List<BattleEvent> Events = new();
    public readonly TaskCompletionSource<bool> Creation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public byte LeftMask, PendingRetireMask;
    public readonly int[] RetireFrames = new int[6];
    /// <summary>完成帧发出后冻结，后续提交借此保持幂等。</summary>
    public MatchResult? Final;
    /// <summary>下一次结算重试的单调时钟刻度，单位与 Stopwatch 一致。</summary>
    public long NextSettlement;
    public int SettlementAttempts;
    public bool SettlementInFlight, SettleConflict;
}

/// <summary>挂在 Battle SubScene 上，把跨场景请求解析到对应的单局状态。</summary>
public sealed class BattleMatchLinkComponent : Entity
{
    public BattleMatch Match;
}
