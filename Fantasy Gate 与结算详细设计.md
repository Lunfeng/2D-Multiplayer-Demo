# Fantasy Gate 与结算详细设计

**详细设计 · 2026-12-04**

Gate 负责账号、KCP 会话、房间与座位、开局协调、对局路由和金币结算。本设计沿用同进程的 Gate Root 与 Battle Root，以及主设计第 8 节已采纳的规则。现有 `Room`、`RoomMember`、`SessionBinding`、`RoomView`、`SettlementView` 与 Outer/Inner 方向继续适用。第 6 节列出供联调对齐的协议补充。 [v1.0 框架](<Unity 2D 联机对战框架（v1.0 已确认）.md>) · [主设计](<Unity 2D 联机对战代码详细设计（评审稿）.md>) · [客户端设计](<Unity 客户端代码详细设计.md>)

## 1. 工程组织和写入边界

| 工程 | 建议文件与职责 |
| --- | --- |
| `Main` | `Program.cs`、`AssemblyHelper.cs`、`Fantasy.config`。启动并注册 Main / Entity / Hotfix，配置 Gate Root 的 KCP、MongoDB 和静态 Battle Root 地址。 |
| `Entity/Gate` | `Account/GateAccountComponent.cs`、`Account/GateSessionTag.cs`、`Room/GateRoomComponent.cs`、`Room/Room.cs`、`Match/GateMatchComponent.cs`、`Match/GateMatchRecord.cs`、`Persistence/SettlementDocuments.cs`。 |
| `Entity/Generate/NetworkProtocol` | 从 `Protocol/Outer` 与 `Protocol/Inner` 生成。业务键从生成对象复制为值，供异步流程使用。 |
| `Hotfix/Gate` | `OnCreateScene_InitGate.cs`、`GateAccountComponentSystem.cs`、`GateSessionTagDestroySystem.cs`、`RoomComponentSystem.cs`、`MatchCoordinator.cs`、`SettlementService.cs`、`GateMongoStore.cs`、各 Outer RPC Handler，以及 `SubmitMatchResultHandler.cs`。 |

Gate Root 启动时挂载账号、房间和对局组件，取得数据库实例，校验集合和唯一索引并准备业务 ID。初始化期间客户端请求返回可重试的 `GateNotReady`。房间变更在 Gate 场景线程完成，集中在一次无 `await` 的内存提交里。数据库与 Battle RPC 都允许同一场景继续处理其他消息，恢复后须回到 Gate 场景并重查相应对象身份和状态。MongoDB 驱动原生 `Task` 留在存储适配器，面向 Fantasy 的业务方法返回 `FTask`。 [Fantasy MongoDatabase](Fantasy.Packages/Fantasy.Net/Runtime/Core/DataBase/MongoDatabase.cs#L44) · [Fantasy MessageRPC](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Message/Dispatcher/Interface/IMessageHandler.cs#L85)

| 状态 | 写入方 | 生命周期 |
| --- | --- | --- |
| 当前登录绑定、登录序号、在线余额投影 | `GateAccountComponentSystem` | Gate 内存，持久余额及版本在 MongoDB。 |
| 房间、座位、成员、房主、准备与待展示结算 | `RoomComponentSystem` | Gate 内存，房间关闭后移除索引，操作回执按第 4 节保留。 |
| 冻结参赛表、原始成员身份、Battle 地址、开局或结算进度、待发送控制消息 | `MatchCoordinator` | Gate 内存，按 `MatchId` 保存，房间关闭后仍可处理该局。 |
| 账号、结果、奖励记录与 ID 高水位 | `GateMongoStore` | MongoDB，单局结果与全体参赛者奖励原子提交。 |

### 1.1 关键 C# 声明

以下字段补充主设计的 `Room` 和 `SessionBinding`。`JoinOrder` 每次加入房间重新分配，与 `RoomId + PlayerId` 一起标识本次成员身份。`GateSessionTag` 附在 Fantasy Session 上，销毁回调先复制值，再交给 Gate 系统。

```csharp
using System.Collections.Generic;
using FantasyEntity = Fantasy.Entitas.Entity;

namespace Game.Server.Entity
{
    public enum GateMatchPhase : byte { Starting, InMatch, Settling, Settled, Aborted }

    public readonly record struct SessionStamp(long PlayerId, long SessionAddress, ulong SessionVersion);

    public readonly record struct RoomMembership(long RoomId, uint JoinOrder);

    public readonly record struct FrozenParticipant(
        long PlayerId, byte Seat, byte Team, uint JoinOrder, ulong InitialSessionVersion);

    public readonly record struct AccountBalance(long Coins, long Version);

    public readonly record struct RoomRequestKey(long PlayerId, RoomOperation Operation, ulong RequestId);

    public enum RoomOperation : byte { Create, Join, SelectSeat, SetReady, Start, Leave, CloseSettlement }

    public enum RequestStatus : byte { Pending, Rejected, Committed }

    public sealed class RoomRequestReceipt
    {
        public long RoomId, MatchId;
        public uint JoinOrder;
        public ulong CommittedRevision;
        public uint ErrorCode;
        public RequestStatus Status;
        public byte[] RequestPayload = System.Array.Empty<byte>();
    }

    public sealed class GateSessionTag : FantasyEntity
    {
        public long PlayerId;
        public long CapturedSessionAddress;
        public ulong SessionVersion;
    }

    public sealed class GateAccountComponent : FantasyEntity
    {
        public ulong NextSessionVersion = 1;
        public ulong NextLoginAttempt = 1;
        public readonly Dictionary<long, SessionBinding> CurrentByPlayer = new();
        public readonly Dictionary<long, SessionStamp> SessionByAddress = new();
        public readonly Dictionary<string, ulong> LastBoundLoginByName = new(System.StringComparer.Ordinal);
        public readonly Dictionary<long, AccountBalance> OnlineBalances = new();
    }

    public sealed class GateRoomComponent : FantasyEntity
    {
        public readonly Dictionary<long, Room> RoomsById = new();
        public readonly Dictionary<int, long> RoomIdByNumber = new();
        public readonly Dictionary<long, RoomMembership> MembershipByPlayer = new();
        public readonly Dictionary<RoomRequestKey, RoomRequestReceipt> Requests = new();
    }

    public sealed class GateMatchRecord
    {
        public long RoomId;
        public long MatchId;
        public long BattleAddress;
        public GateMatchPhase Phase;
        public FrozenParticipant[] Roster = System.Array.Empty<FrozenParticipant>();
        public readonly HashSet<long> LeftPlayers = new();
        public readonly HashSet<long> PendingLeaves = new();
        public readonly HashSet<(long PlayerId, ulong SessionVersion)> PendingRevokes = new();
    }

    public sealed class GateMatchComponent : FantasyEntity
    {
        public readonly Dictionary<long, GateMatchRecord> Matches = new();
    }
}
```

`GateMatchRecord` 还保存冻结的 `BattleConfigKey`、种子、原开局请求及终态回执。`FrozenParticipant.JoinOrder` 供 Gate 判定结算页交付，它与会话版本留在 Gate 运行态。持久结果保存参赛身份、座位和阵营。`LeftPlayers` 记录永久退场资格，发奖始终使用冻结的 `Roster`。操作回执的 `RequestPayload` 是按操作固定顺序编码的字段副本，用于判定同 ID 请求的参数是否一致。

## 2. 账号和会话

### 2.1 首次注册和登录

1. 从接收请求的 Session 捕获运行时地址和登录尝试序号，若同一 Session 已有在途登录，复用相同账号的结果或拒绝不同账号的请求。账号按 `Trim()` 后的原文和序号比较，区分大小写。首版建议长度为 1 至 32 个 UTF-16 单元，拒绝空串和控制字符。存储与查询使用 MongoDB `simple` collation。
2. 先按 `AccountName` 查询。不存在时分配 `PlayerId`，插入余额与余额版本均为零的账号。若插入触发账号名唯一键冲突，用相同账号名重新查询已存在的账号并沿用其 `PlayerId`。其他唯一键或数据库错误按错误来源处理。
3. 存储操作恢复后，复查 Gate 仍存活、原 Session 的运行时地址仍一致、登录尝试仍属于这条连接，以及同名账号尚未被序号更高的登录成功绑定。过时尝试返回过期结果。`LastBoundLoginByName` 在存在活跃绑定或同账号在途尝试期间保留，最后一条关联结束后可释放。
4. 在同一次 Gate 线程提交中分配新 `SessionVersion`，登记正向及反向绑定，并按余额版本合并此次账号读取结果。从当前会员索引和待展示结算构造 `Login` 回包。玩家在进行中的房间时回原房间页，由玩家主动重连。
5. 新绑定提交后，按旧绑定保存的 `MatchId + SessionVersion + InputAddress` 移除旧路由、登记撤销，向旧 Session 提交 `SessionReplaced` 并关闭它。断线回调只有完整匹配当前 `SessionStamp` 才能清除当前登录索引。旧回调对已替换的会话幂等，房间关系和准备状态由房间规则管理。

`PlayerId`、`MatchId` 由 MongoDB 的 `id_counters` 分别分配正数号段。用原子 `$inc` 获取高水位，Gate 在本地号段内同步取值，在用完前异步补充。遇到结果不明的分配时放弃可疑号段，只有明确返回的区间参与分配。`RoomId` 同样使用独立号段，便于长期结果追溯房间。`RoomNo` 在当前进程内从未占用的正整数分配。补充号段的等待发生在房间提交之前，等待结束重查原会话和本次操作。

### 2.2 会话清理和异步约束

| 异步操作 | 恢复后必须重查 |
| --- | --- |
| 账号查询或注册 | Gate 和原 Session 仍有效，登录序号未过期。重新读取当前会话、当前房间和余额版本后再换绑。 |
| 补充业务 ID | 登录态、登录代数、原操作回执与房间条件。若等待的是开局，重查房主、成员身份和 `ExpectedRevision`。 |
| `CreateMatch` / `ActivateMatch` | 同一个 `MatchId` 仍由本次开局协调器处理。安装路由前逐人检查当前 `SessionStamp`、原 `JoinOrder`、参赛资格和路由目标。等待期间新登录的会话必须走主动重连。 |
| `ResumeBattle` / `GetBattleSnapshot` | 原会话、原房间成员、活动 `MatchId`、参与资格和对局阶段。恢复完成但资格已失效时，按原会话版本登记撤销，保留其他版本的绑定。 |
| `LeaveBattle` / `RevokeBattleBinding` | 以 `MatchId`、`PlayerId` 和需要时的 `SessionVersion` 对应原待投递项。已结束的对局可以确认该项终止。 |
| 结算提交或结果对账 | 当前活动登记和冻结结果。向房间投影时重新查 `ActiveMatchId` 及各玩家的 `JoinOrder`，向 Session 推送前重新取当前绑定。 |

房间 Handler 从当前会话取玩家身份。每次同步操作在读状态前校验 `SessionStamp`。销毁回调使用事先保存的地址和版本，避免依赖销毁过程已清理的字段。`Session.Send` 和路由增删在 Gate 场景执行，业务层应在跨 `await` 后检查原 Session，再构造成功回包或调用 `reply()`。 [Fantasy Session 销毁](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Session/Session.cs#L147) · [Fantasy 路由表](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Route/RouteComponent.cs#L35)

每次开始登录时保存 `AttemptId` 与 Session 地址。已经登录的同一 Session 重发同名登录时返回当前身份及房间视图，换账号需另建会话。首次登录的账号读取会与结算并行。登录响应使用 Gate 已观察到的最高余额版本，此后提交的余额增量由 Gate 推送补齐。

## 3. 房间操作与 Revision

`Revision` 为每个房间单独的单调 `ulong`。创建成功发 `Revision=1`。之后每次可见业务提交加一，提交结束复制完整 `RoomView`，向仍在房间的当前 Session 推送，RPC 也可返回该版本的视图。普通登录、掉线、换绑、路由变化、因为重复而复用结果及失败操作维持已有版本。房间关闭时移除房间索引和公开房间号，退出者收到退房回执。

| 操作 | 校验和单次提交 |
| --- | --- |
| 建房 | 当前账号无房间，分配 `RoomId` 与 `RoomNo`。创建者成为房主，初始未入座，登记成员、房间号和玩家索引，发布版本 1。 |
| 入房 | 通过当前 `RoomNo` 定位开放房间。当前账号无其他房间，该房间处于 `Waiting` 且总成员少于六人。新成员未入座且未准备，分配新 `JoinOrder` 后提交。已在同一个房间时可返回其视图。 |
| 选座 | 当前成员、等待房间、座位在 `0..5` 区间，目标空闲或是自己的原座。换座时同一次提交更新原槽、目标槽和成员座位，并清空该成员准备状态。抢同座的两次提交只允许一次占用。点当前座位返回现态。 |
| 准备 | `SetReady` 设置目标布尔值。普通成员已入座且自己的待结算已清除才可准备。取消准备和重复设相同值按现态处理。 |
| 开局 | 当前房主已入座、无待结算、双方至少一人、全体普通成员已入座并准备。核对 `ExpectedRevision` 后为本次开局分配 `MatchId`，冻结参赛表，置 `Starting` 并提交一次。激活确认后该房间仍属本局才置 `InMatch` 并提交一次。失败已确定后仅回退对应 `MatchId`。 |
| 主动退房 | 对照当前会话、`RoomId`、`JoinOrder` 和 `MatchId`。同一次提交移除成员、释放座位、撤销当前路由、记录永久退场及待投递 `LeaveBattle`。若是房主，按下述规则移交。最后一人离开时关闭房间，`GateMatchRecord` 仍随对局结算。 |
| 结算投影 | 确认 MongoDB 已提交后，房间仍指向本局时一次性清 `ActiveMatchId`、恢复 `Waiting`、重置准备，并按冻结时的成员身份设置待结算。座位保留。该次投影提交一次。 |
| 关闭结算 | 校验当前房间成员及请求的 `MatchId`，只有相同的 `PendingSettlementMatchId` 才清零并提交，成功返回最新房间视图。已关闭的原请求按回执返回，较早结算操作保留较新的待结算记录。 |

房主退出时，先保存原座号再释放座位。原房主已入座时从下一座开始按 `0..5` 循环查找第一个已入座成员。未入座时从 `0` 开始。所有剩余成员均未入座时，按最小 `JoinOrder` 选房主。换房主和释放座位是同一次提交。掉线仍保留房主身份。

`LeaveRoom` 提交后先确认客户端，`LeaveBattle` 由对局登记重试到 Battle 确认。在创建 RPC 尚未返回地址时先积累待投递项。对局已结束时确认本局已收尾。失去参赛资格后 `ResumeBattle` 应失败，即使本局仍有旧输入已经进入消息队列。服务端按框架定义在 Battle 帧边界实际移出角色。

### 3.1 Handler 与系统接口

```text
// Hotfix/Gate。普通 Outer Handler 继承 MessageRPC<TRequest, TResponse>
FTask<LoginResult> GateAccountComponentSystem.LoginAsync(Session session, string accountName)
bool GateAccountComponentSystem.TryGetCurrent(Session session, out SessionStamp current)
void GateAccountComponentSystem.OnSessionDisposed(in SessionStamp disconnected)
void GateAccountComponentSystem.ApplyBalance(long playerId, in AccountBalance balance)

FTask<RoomResult> RoomComponentSystem.CreateAsync(Session session, ulong requestId)
RoomResult RoomComponentSystem.Join(Session session, int roomNo, ulong requestId)
RoomResult RoomComponentSystem.SelectSeat(Session session, long roomId, uint joinOrder,
    ulong expectedRevision, int seat, ulong requestId)
RoomResult RoomComponentSystem.SetReady(Session session, long roomId, uint joinOrder,
    ulong expectedRevision, bool ready, ulong requestId)
FTask<LeaveRoomResult> RoomComponentSystem.LeaveAsync(Session session, long roomId,
    long matchId, uint joinOrder, ulong requestId)
RoomResult RoomComponentSystem.CloseSettlement(Session session, long roomId, long matchId, ulong requestId)

FTask<StartMatchResult> MatchCoordinator.StartMatchAsync(Session session,
    long roomId, ulong requestId, ulong expectedRevision)
FTask<ResumeResult> MatchCoordinator.ReconnectAsync(Session session, long matchId, ulong requestId)
FTask<SnapshotResult> MatchCoordinator.RequestSnapshotAsync(Session session,
    long matchId, ulong requestId, int lastVerifiedFrame)

// SubmitMatchResultHandler 继承 AddressRPC<Scene, TRequest, TResponse>
FTask<SettlementCommitResult> SettlementService.CommitAsync(MatchResultData result)
FTask<SettlementReceipt> GateMongoStore.GetOrCommitSettlementAsync(MatchResultData result)
FTask<AccountDocument> GateMongoStore.FindOrCreateAccountAsync(string accountName)
```

`RoomResult` 包含 `ErrorCode` 和可取得的最新 `RoomView`。事务回执 `SettlementReceipt` 含最终结果、按座位关联的奖励与余额版本。成功响应、错误码和消息字段名由协议层统一映射。Handler 负责检查输入外形、提取当前会话、复制协议数据和返回结果。Room 和 Match System 负责业务校验。`StartMatch` 与 `SubmitMatchResult` 的并行重复分别复用开局协调和结算操作。

## 4. 重复请求和迟到请求

Gate 在房间组件下登记操作回执。普通写操作按 `(PlayerId, Operation, RequestId)` 索引，同时记录原始参数、关联的 `RoomId`、`JoinOrder`、`MatchId`、结果码和已提交版本。有异步阶段的操作在首次等待前登记为进行中。客户端生成非零请求 ID，同一次操作重发原 ID 与原参数。相同 ID 携带不同参数返回 `RequestConflict`。

- 先验证当前 Session，再查回执，最后校验当前房间。查到同一请求时复用其业务结果。在同一成员身份仍有效时可附带最新视图。如果原房间或成员身份已变更，返回 `RoomContextChanged` 或按该操作的既有回执返回原标识。客户端以当前动作和房间业务键决定是否接收结果。
- `StartMatch` 的进行中回执关联原 `MatchId`。确认时返回已激活，结果未定时返回 `Pending`。同一请求重试沿用原版本参数。另一次请求按当前房间状态校验。`CreateRoom` 的重复请求复用原 `RoomId`，即使该房间已关闭也只返回原操作的终态。
- `LeaveRoom` 重试返回原 `RoomId + MatchId` 的结果。即使房间已关，成功回执依然有效。上一次加入的 `JoinOrder` 无法用于本次成员身份。`CloseSettlement` 重试按原结算 ID 对账，任意更晚的待结算均保持原状态。
- `SelectSeat`、`SetReady` 对首次到达的旧操作使用 `JoinOrder + ExpectedRevision` 校验。回执命中时跳过这两项当前状态校验。占座冲突返回 `SeatOccupied`。若目标尚可用但版本已变化，返回 `StaleRoomRevision` 和最新视图，用户据此重新操作。房间号在单次 Gate 进程内单调分配，关闭后该号码停止接受入房。
- 进程内回执仅保存上述小型字段及必要结果。运行期保留已提交的业务键，确保进程内重发永远命中原操作。确定的业务失败也记入回执。连接或数据库暂时错误保留为可重试状态。进程重启后账号与结算继续以数据库为准，房间和活动会话随进程重新建立。

公开错误码按主设计的业务范围分配。典型结果包括 `NotAuthenticated`、`SessionReplaced`、`RoomNotFound`、`RoomFull`、`RoomContextChanged`、`AlreadyInRoom`、`SeatOccupied`、`StaleRoomRevision`、`SettlementPending`、`MatchAlreadyStarting`、`MatchConflict` 和可重试的 `DatabaseUnavailable`。

## 5. MongoDB 模型与结算事务

| 集合 | 字段与索引 |
| --- | --- |
| `accounts` | `_id: Int64` 为 `PlayerId`，`accountName: String` 为已规范化的登录名，`balance: Int64` 为非负金币余额，`balanceVersion: Int64` 从 0 起递增。可保存 `createdAt: Date`。在 `accountName` 上建唯一索引，使用 `simple` 排序规则。 |
| `match_results` | `_id: Int64` 为跨重启唯一的 `MatchId`，`roomId: Int64`，`simulationVersion`、`mapId`、`mapVersion`、`rulesVersion` 为可无损保存 `uint` 的 BSON `Int64`，`finalFrame: Int32`，`upperScore: Int32`、`lowerScore: Int32`、`outcome: Int32`，`finalHash: BinData` 固定 8 字节小端，`roster: Array` 由 `playerId + seat + team` 按座位升序组成，`committedAt: Date`。`_id` 由 MongoDB 唯一索引保证。 |
| `match_rewards` | `_id: ObjectId`，`matchId: Int64`、`playerId: Int64`、`coins: Int32`、`outcome: Int32`、`balanceAfter: Int64`、`balanceVersion: Int64`。建 `(matchId, playerId)` 复合唯一索引。`balanceAfter` 是本次奖励提交时的余额，用对应版本合并在线投影。 |
| `id_counters` | `_id: String` 分别取 `playerId`、`roomId`、`matchId`，`highWatermark: Int64`。按 `_id` 进行持久化原子递增，分配写使用多数派确认。 |

`GateMongoStore` 从 Gate 所属 World 的 MongoDB 配置取得原生 `IMongoDatabase` 与该实例的客户端。集合操作和事务会话使用同一 MongoDB 客户端。本地环境用开启事务的单节点副本集。启动阶段准备集合和索引。事务使用主节点读、`ReadConcern.Snapshot` 与 `WriteConcern.WMajority`。项目持久化 DTO 显式映射 BSON 字段和数字类型。 [Fantasy 原生数据库入口](Fantasy.Packages/Fantasy.Net/Runtime/Core/DataBase/MongoDatabase.cs#L44) · [MongoDB C# Driver 事务](https://www.mongodb.com/docs/drivers/csharp/current/crud/transactions/)

### 5.1 一次事务提交与一次房间投影

1. `SubmitMatchResultHandler` 取得 `MatchId`，将接收的数据复制为不可变结果值，并检查字段范围、唯一参赛座位和账号。已有活动登记时，核对房间、版本和冻结名单。激活回包丢失导致 Gate 仍处于 `Starting` 时，按原 `MatchId` 查询 Battle 状态，确认该局已结束后继续结算。最终比分、结果和最终哈希来自 Battle，Gate 根据冻结阵营和胜负分别发 `10 / 2 / 5` 金币。首次提交必须有活动登记。
2. 以 `MatchId` 合并同一局的并发提交。相同完整结果共用进行中的结算。发奖依据开局冻结名单，包括已退出和掉线的参赛者。若活动登记已经释放，按 `MatchId` 读取持久结果进行重试对账。结果内容有差异返回 `MatchConflict`。找不到登记且无持久结果时返回 `MatchNotFound`。
3. 存储适配器通过 Driver 的 `WithTransactionAsync` 执行整局写入。事务内先查 `match_results._id`。已有相同结果时读取该局奖励回执并返回。首次提交先插入结果，再按 `PlayerId` 升序更新每个 `accounts` 的 `balance += coins` 和 `balanceVersion += 1`，读取更新后的账号值并插入对应的 `match_rewards`。集合读写都显式传入同一事务会话。缺失账号、数值超界或任一写入错误终止整笔事务。`MatchResult`、全员流水与全员余额同一次提交。
4. Driver 可以重试事务体和提交。事务回调只执行数据库读写，错误交给 Driver 处理。若调用最终仍给出不确定结果，或对同一 `MatchId` 的结果插入遇到主键冲突，Gate 转到事务外，从主节点按多数派读取完整结果和流水。多数派可见且一致即可确认已提交。读取失败或还未看到记录时保留待结算，返回可重试结果。下一次处理仍使用相同 `MatchId` 和原结果。若有持久结果但奖表缺失或不一致，记录数据异常并停止自动发奖，以便排查。
5. 确认提交后回 Gate 线程，先合并带余额版本的回执，较低版本不得覆盖较高版本。若活动房间仍指向本局，交付结算页前核对参赛者当前 `JoinOrder` 与开局冻结值，按现态一次写完房间字段、待结算和 `Revision`。向符合原成员身份的当前 Session 先提交 `MatchFinished`，再广播新的房间视图。清理本局路由并将结算登记标记为已完成。后续相同提交直接复用回执。回复 Battle 已持久化，Battle 可结束重试并回收 SubScene。

`match_results` 的主键让同一个对局的两次首提交至多有一次事务能胜出。`match_rewards` 的复合唯一索引保护单人单局记录。余额增量与两项唯一写入处于同一事务，冲突事务中的余额增量随事务撤销。提交完成后的查询走已有结果分支。

房间关闭或参赛者已退房时仍更新金币。待结算页面状态随当前房间成员保存。第 6 节的余额推送覆盖已退房但仍在线的获奖者。登录读取账号并按 `balanceVersion` 合并，避免较早的查询覆盖并行结算中的新余额。结算重试也要做同样的版本比较。

### 5.2 事务提交后回包丢失

```mermaid
sequenceDiagram
    participant B as Battle SubScene
    participant G as Gate SettlementService
    participant D as MongoDB
    B->>G: SubmitMatchResult，携带原 MatchId 和冻结结果
    G->>D: 同一事务写结果、全员奖励与余额增量
    D-->>G: 多数派确认已提交，返回结算回执
    G->>G: 合并余额版本，当前房间仅投影一次
    G--xB: 结算成功回包丢失
    B->>G: 用原 MatchId 和相同结果再次提交
    G->>D: 活动回执已释放时按 MatchId 查询
    D-->>G: 返回已提交结果和奖励回执
    G->>G: 核对完整结果，复用已提交状态
    G-->>B: Committed
    B->>B: 停止结算重试并回收 SubScene
```

`Committed` 在图中表示现有 `SubmitMatchResult` 响应中的已持久化标记。回包丢失也可能发生在数据库提交阶段。Gate 读到一致的持久结果后继续尚未完成的房间投影。若该房间已进入下一局，按活动 `MatchId` 保留新局。若只剩数据库回执，仍可给相同对局补回确认。MongoDB 事务核验的重点是金币和结果，重新启动时活动房间按当前内存架构重新建立。

## 6. 协议补充与客户端约定

| 现有条款 | 本设计补充 |
| --- | --- |
| 主设计第 4.2 节 `SelectSeat` 与 `SetReady` 携带房间、请求 ID 和操作值。 | 两条请求追加 `JoinOrder:uint32` 和 `ExpectedRevision:uint64`。仅当前成员可以提交目标状态。版本冲突返回现有房间视图。同一次重试使用原请求 ID 与原参数。若用户按新视图再次操作，则分配新请求 ID。 |
| 主设计第 4.2 节通过登录及结算响应交付余额。v1.0 明确退房参赛者也发奖。 | 增加 Gate 单向 `AccountBalanceChanged`，字段 `PlayerId:int64`、`Balance:int64`、`BalanceVersion:int64`。`Login` 和 `SettlementView` 追加 `BalanceVersion`。客户端按当前连接和 `PlayerId` 接收，再按版本应用。已退房玩家可在大厅收到余额，结算页面仍按当前成员身份交付。 |
| 主设计第 4.2 节 `GetBattleSnapshot` 与 `ReconnectBattle` 的关联字段。 | 请求和回包沿用 `MatchId + RequestId`。同一会话同一进行中恢复操作可合并。重发快照遵循 Battle 的发送顺序约定。 |
| v1.0 第 6 节结算写入后重置准备并恢复加入，主设计第 8 节限定下一局开局条件。 | 房间投影同时提交开放状态、准备清零及待结算字段。`MatchFinished` 只发给仍符合原成员身份的参赛者。客户端只关闭对应 `MatchId` 的结算页。 |

新增协议字段沿用 Fantasy 导出器分配尚未使用的字段号，双端更新相同的定义。`RoomView.Revision` 与 `BalanceVersion` 分属两个状态序列，各自比较。余额版本字段和追加的房间请求字段是本设计给后续服务端、客户端联调的接口决策。

## 7. 验收用例

| 用例 | 通过条件 |
| --- | --- |
| 同名首次登录与顶号 | 并发插入后只有一个账号与 `PlayerId`。后来成功绑定的登录保有新版本，旧 Session 断开。旧销毁回调最后执行仍保留新绑定。 |
| 登录和异步结算并行 | 暂停旧余额查询并先完成结算。恢复登录后，登录及大厅显示的余额保持最高版本。 |
| 入房与抢座 | 六名成员含未入座成员，额外加入收到 `RoomFull`。同时抢空座仅一方成功，版本只增加一次。被刷新版本的客户端可重新选座。 |
| 旧成员请求 | 退房再入同房后，旧一轮的选座、准备或退房消息到达。当前席位及 `Revision` 保持正确。重发已提交退房返回原结果。 |
| 房主顺延 | 覆盖从末座循环、原房主未入座、剩余者均未入座和最后一人离开。房间每次可见提交增加一次版本。掉线保持原房主和座位。 |
| 开局等待中的成员变化 | 创建返回前顶号或退房，旧版本不装路由。确认创建或激活超时后始终用同 `MatchId` 对账，中止只回退原房间开局。 |
| 重连返回前失去资格 | Battle 已换绑时人为阻塞返回，Gate 收到退房或顶号。恢复后拒绝旧结果，只撤销该请求的旧版本。 |
| 结算回包丢失 | 先记录全部账号余额，再丢弃首次 Battle RPC 回包。重提相同结果仅获得原回执，一局只留一份结果和每人一条奖励，余额差等于一次奖额。 |
| 事务冲突与未知提交 | 并行提交同局，或在提交成功后中断数据库回包。多数派结果对账后返回成功。注入事务中途故障时整局结果、奖励和余额要么一起提交，要么一起撤销。 |
| 结算期间退房与开下一局 | 已退房或掉线参与者照常获奖。退出后在线玩家可收到大厅余额。仍在房的成员保留座位，结算提交即恢复加入。关闭各自结算后可准备并再次开局，迟到的上局回执保留新局状态。 |
