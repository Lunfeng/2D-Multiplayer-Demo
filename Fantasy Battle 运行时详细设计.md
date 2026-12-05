# Fantasy Battle 运行时详细设计

**详细设计 · 2026-12-04**

Battle Root 管理对局登记、单调时钟调度和资源回收。每局 Battle SubScene 持有权威 `BattleState`、会话绑定、输入缓冲和接收列表。开局沿用 `CreateMatch → ActivateMatch → 第 0 帧快照 → 第 1 帧确认`，控制消息继续用 Inner Address RPC，战斗数据继续用已确认的 Outer Custom Route。 [v1.0 框架](<Unity 2D 联机对战框架（v1.0 已确认）.md>) · [主设计](<Unity 2D 联机对战代码详细设计（评审稿）.md>) · [Gate 与结算设计](<Fantasy Gate 与结算详细设计.md>) · [Unity 客户端设计](<Unity 客户端代码详细设计.md>)

## 1. 场景、程序集与状态归属

| 位置 | 职责与唯一写入边界 |
| --- | --- |
| `Main` | `Fantasy.config` 在同一进程配置 Gate Root、Battle Root，各自采用 `MultiThread`。Battle Root 使用静态配置地址接收创建、查询和中止。 |
| `Entity/Battle` | 对局登记、每局组件、输入绑定实体、六座输入槽、控制命令及确认为业务数据。 |
| `Hotfix/Battle` | Root 注册、创建和关闭、调度、输入接收、会话控制、快照/帧发送与结算。所有运行态写入发生在 Battle Root 场景线程。 |
| `Battle.Core` | 使用冻结版本的地图和规则按帧计算，包含 `BattleSimulation.Step`、`BattleStateCodec`、`FrameCommands` 与 `ConfirmedFrame`。 |
| Gate Session | Gate 线程安装客户端的 `BattleInputRoute → BattleInputBinding.Address`，并负责向 KCP 投递 Battle 已提交的消息。 |

Root 使用一只重复定时器唤醒调度。SubScene 复用父场景的线程上下文、定时器和网络组件。跨 Root 以地址交接，Battle 运行态存放下发地址及版本。提交控制、取帧输入、执行模拟、计算哈希和提交网络下发都在 Battle 线程同步完成。创建、关闭和向 Gate 提交结算允许等待，继续执行时复核登记和对象身份。 [Fantasy 创建 SubScene](Fantasy.Packages/Fantasy.Net/Runtime/Core/Scene/Scene.cs#L743) · [SubScene 初始化](Fantasy.Packages/Fantasy.Net/Runtime/Core/Scene/SubScene.cs#L42)

## 2. 对局登记与 SubScene 数据

### 2.1 业务类型与运行态

`MatchStatus` 复用主设计已分配的数值。`BattleCleanupPhase` 记录本地资源回收进度。冻结创建参数沿用 `CreateMatchCommand`，最终结算采用 `MatchResultData`。表中的声明与主设计的 `BattleInputBinding` 配合使用。

```csharp
using System.Collections.Generic;
using Fantasy;
using FantasyEntity = Fantasy.Entitas.Entity;
using Game.Battle.Core;

namespace Game.Server.Entity
{
    public enum MatchStatus : byte
    {
        Unknown = 0, Creating = 1, Created = 2, Active = 3,
        Finished = 4, Failed = 5, Aborted = 6
    }

    public enum BattleCleanupPhase : byte
    {
        None, AwaitingSettlement, Closing, Closed
    }

    public readonly record struct BattleRosterSeat(
        long PlayerId, byte Seat, Team Team, ulong InitialSessionVersion);

    public readonly record struct BufferedBattleInput(
        int TargetFrame, uint Sequence, ulong SessionVersion, FrameInput Input);

    public readonly record struct BattleReceiver(
        long GateSessionAddress, ulong SessionVersion, int SendFromFrame);

    public sealed class BattleSeatRuntime
    {
        public ulong HighestAcceptedVersion;
        public BattleInputBinding? CurrentBinding;
        public BattleReceiver? Receiver;
        public readonly HashSet<ulong> RevokedVersions = new();
        public readonly BufferedBattleInput[] Inputs = new BufferedBattleInput[12];
    }

    public sealed class BattleMatchRegistration
    {
        public long MatchId;
        public long RoomId;
        public long GateAddress;
        public long BattleAddress;
        public MatchStatus Status;
        public BattleCleanupPhase Cleanup;
        public SubScene? LiveScene;
        public long ActivatedAtTicks;
        public long NextSettlementAttemptTicks;
        public bool SettlementInFlight;
    }

    public sealed class BattleMatchRegistryComponent : FantasyEntity
    {
        public long WakeTimerId;
        public readonly Dictionary<long, BattleMatchRegistration> ByMatchId = new();
        public readonly HashSet<long> ActiveMatchIds = new();
        public readonly HashSet<long> AwaitingSettlementIds = new();
    }

    public sealed class BattleMatchComponent : FantasyEntity
    {
        public long MatchId;
        public BattleState State = null!;
        public readonly BattleRosterSeat?[] RosterBySeat = new BattleRosterSeat?[6];
        public readonly BattleSeatRuntime[] Seats = {
            new(), new(), new(), new(), new(), new()
        };
        public byte LeaveAcceptedMask;
        public byte PendingRetireMask;
        public ulong CompletedStateHash;
    }
}
```

| 数据 | 约束 |
| --- | --- |
| `BattleMatchRegistration` | Root 同进程唯一 `MatchId` 项。创建时保存冻结的原请求值，按座位排序后做字段级比较。还保存创建结果、等待同次创建的 RPC、不可变最终结算结果及关闭进度。`BattleAddress = 0` 表示无已发布地址。 |
| `BattleMatchComponent` | SubScene 持有冻结配置、六槽名单以及权威状态。`RosterBySeat` 是身份来源。`LeaveAcceptedMask` 记录本局永久失去资格的座位，`PendingRetireMask` 记录下一帧尚未应用的退场。`BattleState.RetiredMask` 由共享模拟在帧内更新。 |
| `BattleSeatRuntime` | 当前绑定、历史版本约束、12 槽缓冲和下发接收者使用同一个座位索引。未入场或已撤销时接收槽为空。首次创建可生成尚未启用的绑定。 |
| `BattleReceiver` | 下发列表由六个可空接收槽组成，保存 Gate `Session.Address` 和对应版本。快照提交后，在同一次控制提交中写接收槽和绑定上的 `SendFromFrame = N + 1`。撤销时一起清理。发送以接收槽为准，并复核当前绑定版本和地址。 |
| 帧间控制队列 | Root 用单个 FIFO 接收 `ActivateMatch`、`AbortMatchStart`、`ResumeBattle`、`RevokeBattleBinding`、`LeaveBattle` 和快照请求。命令项持有复制后的参数和该请求的完成回调。队列可同时处理 `Created` 与 `Active` 对局。 |

只有 `BattleState` 的标准帧末数据进入快照和状态哈希。绑定、接收地址、缓存输入、控制队列和调度时钟都属于 Battle 运行态。`LeaveAcceptedMask` 保证服务端退场去重，应用后的退场由 `BattleState.RetiredMask` 体现。

### 2.2 Handler 与调用接口

```text
// Battle Root 地址
FTask<CreateMatchResult> BattleRegistryComponentSystem.CreateMatchAsync(CreateMatchCommand command)
MatchStatus BattleRegistryComponentSystem.GetStatus(long matchId)
FTask<MatchStatus> BattleRegistryComponentSystem.AbortStartAsync(long matchId)
void BattleTickComponentSystem.Wake(long nowTicks)

// Battle SubScene 地址，RPC 等待本次边界命令裁决
FTask<ActivateResult> BattleMatchComponentSystem.ActivateAsync(ActivateMatchCommand command)
FTask<ResumeBindingResult> BattleMatchComponentSystem.ResumeAsync(ResumeBindingCommand command)
FTask<SnapshotResult> BattleMatchComponentSystem.PushSnapshotAsync(SnapshotCommand command)
FTask<RevokeBindingResult> BattleMatchComponentSystem.RevokeAsync(RevokeBindingCommand command)
FTask<LeaveBattleResult> BattleMatchComponentSystem.LeaveAsync(LeaveBattleCommand command)
ConfirmedFrame BattleMatchComponentSystem.AdvanceOneFrame()

// BattleInputBinding 实体地址
InputDisposition BattleMatchComponentSystem.TryAcceptInput(BattleInputBinding binding,
    long matchId, int targetFrame, uint inputSequence, in FrameInput input)
```

`QueryMatchStatus` 与 `AbortMatchStart` 的响应继续带 `MatchId`、状态和已知地址。控制 Handler 继承 `AddressRPC<Scene, TRequest, TResponse>`，输入 Handler 继承 `Address<BattleInputBinding, C2B_BattleInput>`。后者同步校验并复制 `FrameInput`，在返回前结束对实体和池化消息的使用。Root 的创建及查询 Handler 直接读取登记。SubScene 的控制 Handler 检查目标、复制字段并入队。边界动作提交后再完成各自的 RPC，避免内联继续执行打断边界或帧提交。 [Fantasy Address Handler](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Message/Dispatcher/Interface/IAddressMessageHandler.cs#L37)

## 3. 创建、激活与中止

| 已提交状态 | 创建、激活和中止的处理 |
| --- | --- |
| `Unknown` | 首份合法创建请求先登记 `Creating` 再调用 `Scene.CreateSubScene`。早到的中止可直接登记 `Aborted`，阻挡迟到的创建。 |
| `Creating` | 同 `MatchId`、同冻结参数的请求等待同一次创建，各自取得回包。不同冻结参数返回 `MatchConflict`。中止获胜时立即写 `Aborted`，创建返回后由原创建流程关闭其新建实例。 |
| `Created` | 配置和第 0 帧已准备好，已返回候选输入地址。`ActivateMatch` 与 `AbortMatchStart` 交给同一 Root 帧间 FIFO。先提交的操作取得状态转换。 |
| `Active` | 重复激活返回当前状态。以后以快照恢复或重连接续。中止返回 `Active`，由对局自身推进至结束。 |
| `Finished` | 结算中、关闭中与关闭后的公开状态统一为 `Finished`。仍有地址时也只处理终态查询和幂等清理。 |
| `Failed` / `Aborted` | 保留轻量终态登记。迟到创建、激活和中止返回既有终态，不重建相同 `MatchId`。 |

1. 创建时验证非零 `MatchId`、`RoomId`、Gate 地址、种子和配置键，检查冻结名单为 2 至 6 人、座位和账号不重复、双方各至少一人、阵营与座位一致。按冻结配置初始化权威状态、帧末哈希及初始在线版本的输入实体，版本 `0` 的座位等待主动重连。输入实体初始为未启用。
2. `CreateSubScene` 返回后切回 Root 线程，核对登记仍是本次 `Creating`。匹配才提交 `Created`、`BattleAddress` 和输入地址回执。已中止时回收刚创建的实例。明确创建失败时记录 `Failed` 并释放已分配资源。两个异步请求各自持有返回回执，共用一次创建结果。
3. 首次激活在第 0 帧边界核对 Gate 提交的接收者、参赛身份和候选会话版本，跳过已撤销或退场的接收者。先冻结并向这些地址提交第 0 帧 `Start` 快照，然后启用对应输入绑定、填写接收槽，最后将对局加入活动调度集合。调度基准取这次 `Active` 提交的单调时间。接受一个空接收列表仍可推进已创建的有效对局，例如所有玩家在开局途中断线或退房。
4. 中止先提交时统一发布 `Aborted`，剔除该局后续激活资格并异步关闭已建 SubScene。激活先提交时中止读到 `Active`，Gate 按同一 `MatchId` 补齐状态。迟到的激活若打到已关闭地址，由 Gate 查询 Battle Root 的终态来处理。
5. 同一对局的正常开局快照只由第一次激活提交。对每个接收者，`Start` 快照使用 `RequestId = 0`，`LocalSeat` 由本局座位填写。发送只确认提交到 Fantasy，连接仍可能在途中关闭，掉线后按同一局的手动重连规则接续。

`Creating`、`Created` 和终态登记响应的是已提交状态。调用方遇到超时仍用同一 `MatchId` 查 Root 或重试。控制队列尚未裁决的操作由其 RPC 继续等待。可保留终态和精简的创建参数供本进程内重试核对，创建回包中的地址随实例有效期使用。


## 4. 30 Hz 调度与输入选取

### 4.1 单次调度

单调时间以 `Stopwatch.GetTimestamp()` 的 tick 表示。Fantasy 的重复定时器只负责唤醒，首版采用 **10 ms** 唤醒间隔。每局以激活时的 `ActivatedAtTicks` 为起点，计算截至本次唤醒应该完成的帧数。每局每次唤醒最多连续推进 4 帧，已到期的其余帧由下一次唤醒继续处理。记录剩余积压帧数及持续时长。

```text
Wake(nowTicks):
    # 本批控制命令处理完再取首帧输入
    commands = TakeQueuedControlsInArrivalOrder()
    results = []
    for command in commands:
        results.Add(ApplyControlAtBoundary(command, nowTicks))
    PostControlRepliesAfterCommit(results)

    # 拷贝活动 ID，允许单帧结束时移出活动索引
    for matchId in SnapshotOfActiveMatchIds():
        entry = FindRegistration(matchId)
        if entry.Status != Active:
            continue

        elapsed = max(0, nowTicks - entry.ActivatedAtTicks)
        wholeSeconds, remainderTicks = divmod(elapsed, Stopwatch.Frequency)
        due = min(9090, wholeSeconds * 30 + floor(remainderTicks * 30 / Stopwatch.Frequency))
        remaining = max(0, due - entry.State.CompletedFrame)

        for i in 1..min(remaining, 4):
            if entry.Status != Active:
                break
            AdvanceOneFrame(entry)

        if entry.Status == Active:
            RecordBacklog(entry, max(0, due - entry.State.CompletedFrame))

    StartDueSettlementAttemptsAndCloses()  # 发起后让出，结果回到 Battle 线程处理
```

`entry.State` 代表对局登记关联的 `BattleMatchComponent.State`。按激活起点重新推算应完成帧数，33/34 ms 间隔的余量和积压都保留。90 帧、9090 帧分别为准备结束和战斗截止，逻辑推进始终连续。创建完成后尚未激活的局也可在唤醒中收到控制命令。帧或整批补跑期间到达的网络回调由同线程在后续边界处理，一帧开始后已取定的输入不再变更。Root 销毁时移除定时器。 [Fantasy 场景调度循环](Fantasy.Packages/Fantasy.Net/Runtime/Core/Scene/Scheduler/MultiThreadScheduler.cs#L95) · [Fantasy 定时器 API](Fantasy.Packages/Fantasy.Net/Runtime/Core/FTask/FTask.Extension/FTask.Tools.cs#L114)

### 4.2 输入入口和环形缓冲

1. `C2B_BattleInput` 先经 Gate 的 Session 路由找到输入实体。Battle 校验实体仍存活且启用、消息 `MatchId` 一致、对局 `Active`、该实体及其版本仍是座位的当前绑定，座位未接受退场。角色身份来自实体和冻结名单。
2. 仅接受 `CompletedFrame+1..CompletedFrame+12` 范围内的目标帧。先验证 DTO 数值范围，再缩窄为 `FrameInput`。移动每轴 `-1..1`，瞄准每轴 `-32767..32767`，开火位和 `UsePickupPressed` 用协议约定。输入实体未激活或已撤销时，直接丢弃。
3. 用 `slot = TargetFrame % 12` 定位座位缓冲，再用完整的目标帧号和版本校验。第一份合法输入占该帧槽。后来的重复输入保留首份，`InputSequence` 供对账。取走该帧或清空绑定时释放对应槽，默认 `TargetFrame = 0` 表示空。清理某个旧版本时不会覆盖已经换绑的新版本输入。
4. 取输入时再核对当前绑定、版本和退场状态。无输入的席位、空座、掉线和已退场席位统一填六座输入中的无操作项。准备阶段与角色死亡时是否实际执行操作由 `Battle.Core` 按目标帧状态裁决。

### 4.3 单帧推进及下发顺序

```text
AdvanceOneFrame(entry):
    assert entry.Status == Active
    match = entry.LiveScene.BattleMatchComponent
    frameNo = match.State.CompletedFrame + 1
    retiredThisFrame = match.PendingRetireMask
    match.PendingRetireMask = 0

    for seat in 0..5:
        inputs[seat] = TakeValidInputOrNone(match.Seats[seat], frameNo, retiredThisFrame)
        ClearSlotForFrame(match.Seats[seat], frameNo)

    commands = FrameCommands(frameNo, SixSeatInputs(inputs), retiredThisFrame)
    BattleSimulation.Step(match.State, match.FrozenConfig, commands, reusableEvents)
    match.CompletedStateHash = BattleStateCodec.ComputeHash(match.State)
    frame = ConfirmedFrame(entry.MatchId, commands, match.CompletedStateHash)
    SubmitFrameToCurrentReceivers(frame)  # 检查当前版本且 frameNo >= SendFromFrame

    if match.State.Phase == Finished:
        FreezeSettlementResult(entry, match.State, match.RosterBySeat)
        entry.Status = Finished
        entry.Cleanup = AwaitingSettlement
        RemoveFromActiveMatches(entry)
        StopReceivingInputAndDetachReceivers(match)
        ScheduleFirstSettlementAttempt(entry)

    return frame
```

快照在控制边界从当前完成帧 `N` 制作。先提交快照再设置接收槽的 `SendFromFrame = N + 1`，随后本次唤醒才推进新帧。激活共用第 0 帧状态字节，重连和在线恢复共用当前帧末状态编码。每个接收者的快照封套分别填写 `Purpose`、`RequestId`、`LocalSeat`。按 `Session.Address` 逐个构造并提交消息，发送后的池化消息遵循 Fantasy 的所有权，逻辑层保留独立的状态与帧值。确认帧进入 Fantasy 后，由 Gate 会话所在的线程执行实际发送。 [Fantasy Custom Route 转发](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Message/Scheduler/OuterMessageScheduler.cs#L190) · [Fantasy 同进程 Session 下发](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Session/ProcessSession/ProcessScheduler.cs#L253)

## 5. 帧间控制与四类竞态

### 5.1 换绑、撤销、退场和在线恢复

| 控制操作 | 生效条件与顺序 |
| --- | --- |
| `ResumeBattle` | 仅 `Active` 可建立或复用绑定。校验 `MatchId`、参赛身份、未退场、会话版本和非零 Gate 地址。更高且未撤销的版本使旧绑定失效，移除旧接收槽、清空旧输入并新建实体。相同版本重试核对地址并复用有效实体，刷新快照时保留同版本缓冲。首先提交最新 `Resume` 快照，然后启用接收槽并返回输入地址。 |
| `RevokeBattleBinding` | 把精确的 `SessionVersion` 记为已撤销。若它与当前绑定版本相同，立即停收、移除接收槽、清空待用输入并释放输入实体。早到的撤销可以阻止稍后同版本的重连。迟到的撤销只处理其目标版本。 |
| `LeaveBattle` | 第一次接受时给该座位设置 `LeaveAcceptedMask`，立即移除绑定和接收槽，清空所有未执行输入。随后在 `PendingRetireMask` 加入该座位。由下一次开始取输入的帧广播一次退场。结束后返回已结束，仍处于活动期的重复调用确认原退场动作。 |
| `GetBattleSnapshot` | 仅当前有效绑定可请求。校验座位、版本和下发地址，且请求的 `LastVerifiedFrame` 不超出当前已完成帧。从当前第 `N` 帧提交 `Resync` 快照，再恢复此接收者的 `N+1` 下发，复用该会话的输入地址和缓冲。成功响应回该次提交的完成帧。 |

`HighestAcceptedVersion` 只在接受或预留绑定时推进，单独撤销某个版本时更新 `RevokedVersions`。申请新建绑定需满足 `SessionVersion > HighestAcceptedVersion`，并且该版本未被撤销。相同版本允许复用已存在的有效实体。`Created` 时保留的候选实体可由第一次激活启用。若候选未进入激活列表、仍存在且未撤销，活动期收到同版本的显式重连可为其登记地址并启用。已替换的低版本由最高已接受版本挡住，可从撤销集合移除。尚未办理的更高版本撤销记录保留至被更高版本覆盖或本局结束。

### 5.2 已经排队的旧会话输入

- Gate 移除路由后，新收到的原连接输入失去转发目标。已经投递给 Battle 的消息可能在撤销前到达，入口暂时把它放入旧版本缓冲。
- Battle 提交撤销、较新版本换绑或退场后，在下一次取输入前清掉该版本的待用输入。晚到的已排队消息若还命中旧实体，入口的实体与版本核对会拒绝它。若运行时地址已释放，由 Fantasy 丢弃找不到实体的消息。
- 输入已经在更早的逻辑帧被取用时，该帧保有原确认结果。精确撤销 `V1` 即使排在 `V2` 换绑之后，也只记录旧版本。新绑定、接收槽和已接收的 `V2` 输入继续使用。

### 5.3 重连期间结束

```mermaid
sequenceDiagram
    participant U as Unity
    participant G as Gate Root
    participant B as Battle SubScene
    U->>G: ReconnectBattle 原 MatchId
    G->>B: ResumeBattle 会话版本与地址
    alt 结束帧先提交
        B-->>G: Finished，返回对局已结束
        B->>G: SubmitMatchResult
        G-->>U: 结算提交后下发 MatchFinished
    else 换绑先提交
        B-->>U: 第 N 帧 Resume 快照经 Gate Session
        B-->>G: 返回当前版本的输入地址
        B-->>U: 下发 N+1 起确认帧及结束帧
        B->>G: SubmitMatchResult
        G->>G: 重查原会话、成员和对局阶段
        G-->>U: 结算提交后下发 MatchFinished
    end
```

`Created` 阶段的 `ResumeBattle` 返回可重试的开局中结果，完成激活后可沿原操作再次请求。最后一帧先提交时，Battle 拒绝重连并返回结束态，Gate 按现态提示等待结算或交付已生成的结果。换绑先成功时，快照和恢复 RPC 仍按既有约定分别到达。若 Gate 复核时已退房、顶号或对局已结束，Gate 禁止安装该地址，按原版本补撤销。若恢复成功已返回，客户端收到当前局的 `MatchFinished` 后也会取消等待或加载，转到结算。

同一唤醒中发生「先换绑、再撤销或退场」时，回复前复核本批控制已提交的状态。失效的恢复请求返回对应错误，先前已提交的快照由客户端按请求匹配和终止事件处理。补撤销命中已结束或已关闭的对局时，以终态结束该清理请求。

### 5.4 开局中止与激活竞争

两条处理路径都读写 Root 的同一 `BattleMatchRegistration`，以帧间 FIFO 提交顺序为准。中止先进入 `Aborted` 时，后续激活不会发第 0 帧快照或登记时钟。激活先进入 `Active` 时，中止返回当前状态。异步创建完成后的检查也使用原登记对象和 `Creating` 状态。生命周期 RPC 超时由 Gate 复用原 `MatchId` 查状态，即使旧 SubScene 地址已不能访问，也能确定原对局的结果。

## 6. 结算提交与资源回收

结束帧生成后，Battle 先向当时的有效接收者提交最终确认帧。随后冻结 `MatchId`、`RoomId`、版本键、最终帧、比分、胜负、最终哈希和开局名单，进入 `Finished / AwaitingSettlement`。本局移出 30 Hz 活动集合，角色或战斗进度保持在结束帧。清掉输入和接收列表，已加入 Fantasy 队列的末帧仍可以送达。结算提交及 SubScene 生命周期由 Root 的登记继续管理。

1. 单局同一时刻最多一个 `SubmitMatchResult` RPC。每次提交用同一份冻结结果。超时、回包丢失和 Gate 的暂时错误按单调时钟安排后续重试，间隔采用递增退避且有上限。
2. 异步回包检查 `MatchId`、本次登记及当前回收阶段，收到 Gate 的已持久化标记才交给关闭流程。Gate 以持久结果复用结算回执。明确的 `MatchConflict` 保留冻结结果和错误诊断，停止正常自动重试，供定位两侧数据差异。
3. Root 先提交 `Closing`，再从待结算集合移除。重复成功回包复用该关闭进度。在 Battle 线程按场景生命周期调用 `SubScene.Close()`，同一实例只保留一次进行中的关闭。完成后清空运行时地址和场景引用，保存 `Finished / Closed` 的轻量登记。若关闭返回异常，先核对实例是否已被框架销毁。若仍存活则保留 `Closing` 状态并记录，后续单独重试关闭。
4. Gate 接管后清除该局路由。此时再收到按原地址发出的控制 RPC，Gate 可用 `QueryMatchStatus` 得知 `Finished`。下一局使用另一 `MatchId` 和新地址。只有某次已创建但未激活的中止流程可以直接回收 SubScene。正式结束的对局等待 Gate 持久化确认。 [Fantasy SubScene.Close](Fantasy.Packages/Fantasy.Net/Runtime/Core/Scene/SubScene.cs#L71) · [Gate 结算处理](<Fantasy Gate 与结算详细设计.md>)

## 7. 文件清单和验收条件

| 工程位置 | 主要文件 |
| --- | --- |
| `Main` | `Fantasy.config` 中的 Battle Root 定义，以及与 Gate 的地址配置、程序集注册。 |
| `Entity/Battle` | `BattleMatchRegistryComponent.cs`、`BattleMatchRegistration.cs`、`BattleMatchComponent.cs`、`BattleInputBinding.cs`、`BattleSeatRuntime.cs`、`BattleControlCommands.cs`。 |
| `Hotfix/Battle` | `OnCreateScene_InitBattleRoot.cs`、`BattleRegistryComponentSystem.cs`、`BattleTickComponentSystem.cs`、`BattleMatchComponentSystem.cs`、`BattleSettlementSystem.cs`、`Handler/` 下的创建、查询、中止、激活、换绑、撤销、退场、快照和输入 Handler。 |
| `Protocol` | 使用主设计中的 Inner 对局控制和 Outer 战斗消息，生成内容放在 `Entity/Generate/NetworkProtocol`。 |

| 用例 | 操作与通过条件 |
| --- | --- |
| 创建重复与参数冲突 | 并发发送同 `MatchId` 同参数创建，仅调用一次 `CreateSubScene`，回复相同地址。不同冻结参数返回冲突。 |
| 激活与中止竞态 | 分别让中止先于创建完成、先于激活以及晚于激活。中止胜出时第 0 帧下发次数和推进帧数均为 0。激活胜出时每位接收者只收到一次开局快照、其后从第 1 帧接续。 |
| 调度上限与帧连续 | 以假单调时钟把同一时刻到期帧推进到 10，连续三次唤醒的补帧量为 4、4、2。两个对局分别计时，各自帧无跳号。对局激活前无帧可执行。 |
| 输入窗口 | 在同一个 `CompletedFrame` 下验证 `+1` 到 `+12` 可入槽，旧帧和 `+13` 被丢弃。重复输入采用第一份，模 12 回绕后绝对帧号仍匹配。准备期和死亡期处理与 Core 重放一致。 |
| 已排队的旧版本输入 | 分别把旧消息延迟至撤销前后。撤销帧边界起旧输入不可用，已完成帧保持原结果。较新版本绑定后再到的旧撤销不会清掉新输入。撤销先于同版本重连到达时，该版本无法重新绑定。 |
| 退场去重 | 同座位连续重试退场，并在下个尚未开始的帧只产生一次退场位。验证掉线仅撤销会话，不会将角色从后续模拟移除。 |
| 重连与结束竞争 | 分别让结束帧、重连换绑先提交。前者不建立新绑定。后者从第 `N` 帧快照接续，Gate 复核已结束时不安装地址，Unity 收到结算后不保留旧场景。 |
| 在线快照 | 验证先提交快照再提交 `N+1`，同版本仍有效的输入保留。旧版本发起的快照请求不能替换当前会话的接收槽。 |
| 结算与回收 | 丢弃首次 Gate 成功回包。结束帧后无新确认帧，重试内容逐字段一致，SubScene 在取得 Gate 已持久化回执前可查询。收到回执后只发起一次正常关闭，旧地址释放，Root 仍可查 `Finished`，下一局可用新 ID 创建。 |
