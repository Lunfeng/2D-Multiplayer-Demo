# Fantasy 服务器重构方案

适用工程为 2D Multiplayer Demo 的 `Server`。服务端按现有的 Gate Root、Battle Root 和每局一个 Battle SubScene 组织。重构目标是让调用方从方法接收者看出状态归属，让跨组件流程从具名方法中读出执行顺序。以现有 RPC 返回、回执、消息顺序和确定性回放作为行为基线。 [Gate 与结算设计](<Fantasy Gate 与结算详细设计.md>) · [Battle 运行时设计](<Fantasy Battle 运行时详细设计.md>)

## 目标职责

| 模块 | 负责的状态和操作 |
| --- | --- |
| `GateAccountComponentSystem` | 登录、当前会话认证和换绑、断线清理、在线余额版本合并。数据由 Gate Scene 的 `GateAccountComponent` 持有。 |
| `GateRoomComponentSystem` | 房间、成员、座位、准备、房间阶段、房间版本和操作回执。每次状态变更由房间组件提交。 |
| `MatchCoordinator`、`MatchRecovery` | 分别编排开局和恢复，负责跨场景 RPC 以及返回后的身份与阶段复核。 |
| `SettlementService` | 协调持久结算、账号余额投影、房间更新和消息下发。事务继续经 `SettlementStore` 执行。 |
| `BattleRegistryComponentSystem` | Battle Root 的对局登记、控制队列、调度定时器和到期工作。单局模拟由 `BattleMatch` 持有，并由 `Battle.Core` 执行。 |
| 协议 Handler | 从所属 Scene 或路由目标取组件，读取请求字段、调用业务入口、填写响应。 |

组件扩展方法定义在 `Hotfix`，接收者用 `this XxxComponent` 表明状态归属。LockstepArcade 已有 `unitManageComponent.Login(...)` 和 `roomManageComponent.SetReady(...)`。本项目在调用入口采用这种写法，组件实例从当前 Scene 获取，具体的跨场景步骤由协调器显式调用。 [参考登录扩展](<../LockstepArcade-TEngine-Fantasy-Demo-main/Server/Hotfix/Component/UnitManageComponentSystem.cs#L10>) · [参考准备入口](<../LockstepArcade-TEngine-Fantasy-Demo-main/Server/Hotfix/Handler/C2G_SetReadyRequestHandler.cs#L24>)

## 命名规范

| 类型 | 类名规则 | 示例 |
| --- | --- | --- |
| Fantasy 组件 | 作为组件挂载到 Scene、Session 或其他 Entity 的类，统一以 `Component` 结尾。 | `GateAccountComponent`、`GatePersistenceComponent`、`BattleInputBindingComponent` |
| 组件业务扩展类 | 在完整组件类名后加 `System`。生命周期系统按触发阶段命名。 | `GateAccountComponentSystem`、`BattleRegistryComponentDestroySystem` |
| 协议消息和 RPC 处理类 | 以处理的操作命名，统一以 `Handler` 结尾。 | `LoginHandler`、`SelectSeatHandler`、`BattleInputHandler` |

## 注释要求

重构时，为 `Server/Main`、`Server/Entity` 和 `Server/Hotfix` 下的手写 C# 中的**每个函数和数据结构**补齐中文注释，已有注释随实现核对。

- 函数注释覆盖公开方法、私有方法、构造函数、重写方法和具名局部函数。说明职责，并按需记录参数、返回结果、错误条件、状态变更和调用顺序。
- 数据结构注释覆盖类、结构体、记录和枚举。说明它承载的数据、状态归属和生命周期。关键字段、属性和枚举值按需注明单位、版本、取值约定或有效条件。

## 第 1 批 · 账号组件与登录

1. 将 `GateAccountSystem.cs` 整理为 `GateAccountComponentSystem.cs`。提供 `accounts.LoginAsync(session, accountName)`、`accounts.TryGetCurrent(session, out binding)`、`accounts.TryGetBinding(playerId, out binding)`、`accounts.ApplyBalance(playerId, balance)` 和 `accounts.OnSessionDisposed(stamp)`。
2. `LoginAsync` 返回 `LoginResult`，包含错误码及成功时的账号 ID、金币余额及其版本、入口页、房间视图和待结算视图。Handler 负责映射到 `G2C_LoginResponse`。账号查建由 `GateMongoStore` 执行。登录入口从 Room 和 Match 读取已有视图。
3. 登录与 `SettlementService` 共用 `ApplyBalance`。`GateSessionTagDestroySystem` 捕获 `SessionStamp` 后调用账号组件，再清理自身字段。房间广播和开局使用账号组件按玩家 ID 读取登记的绑定，并在实际发包或安装路由前核对连接状态。
4. 保持查库前登记登录尝试、查库后复核会话、先登记新绑定再撤销旧绑定的顺序。余额按版本合并。断线清理核对完整的 `SessionStamp`。
5. 将通过 `AddComponent` 挂载的 `GatePersistence` 改名为 `GatePersistenceComponent`，同步更新挂载和查询处。

**验收**覆盖 `ROOM-01`、`SESSION-01`、`RECOVER-01` 和 `SETTLE-02`。检查同名并发登录、旧连接销毁、重登录入口页和结算后余额版本。登录与结算都经 `ApplyBalance` 写入在线余额。 [当前账号系统](Server/Hotfix/Gate/GateAccountSystem.cs#L25) · [现有登录 Handler](Server/Hotfix/Gate/GateRoomHandlers.cs#L9) · [结算余额更新](Server/Hotfix/Gate/SettlementService.cs#L108)

## 第 2 批 · 房间操作与阶段转换

1. 将 `RoomSystem.cs` 整理为 `GateRoomComponentSystem.cs`。先迁移 `rooms.CloseSettlement(session, roomId, requestId, matchId)`，再迁移 `rooms.SelectSeat(..., int seat)` 和 `rooms.SetReady(..., bool ready)`，最后迁移建房、入房和退房。回执记录继续使用现有请求结构。让 `TryBegin` 和 `Complete` 留在系统内部。选座分支保留现有校验顺序，座位被占用时优先返回 `SeatOccupied`。
2. 由 `rooms.CanStartMatch(...)` 和 `rooms.BeginMatch(...)` 校验房间、提交 `ActiveMatchId` 与 `Starting`。开局协调器在取得 ID 后重新校验会话和房间，再在同一段无 `await` 的流程中登记对局与房间状态。将两份对局索引的成对写入收口为 `matches.RegisterStart(requestKey, match)`。
3. 由 `rooms.ConfirmMatchStarted(...)`、`rooms.RollbackMatchStart(...)`、`rooms.TryApplyMatchSettlement(...)` 处理阶段转换，先核对房间仍指向原对局。结算时由房间系统按冻结的 `JoinOrder` 设置待结算标记，并递增一次 `Revision`。结算服务提交持久化回执后协调房间更新，先发送 `MatchFinished`，再调用房间系统广播 `RoomStateChanged`。投影与广播在同一段无 `await` 的 Gate 执行中完成。

**验收**覆盖 `ROOM-02–03`、`START-01–02` 和 `SETTLE-01–03`。检查抢座只提交一次、请求重发返回原语义、开局回包丢失后沿用原 `MatchId`，以及结算后从原房再开。检查 `Phase`、`ActiveMatchId`、`PendingSettlementMatchId` 和 `Revision` 的业务写入都由房间系统提交。 [房间操作](Server/Hotfix/Gate/RoomSystem.cs#L74) · [开局登记](Server/Hotfix/Gate/MatchCoordinator.cs#L58) · [结算投影](Server/Hotfix/Gate/SettlementService.cs#L92)

## 第 3 批 · Gate 路由与重连入口

1. 将 `MatchCoordinator.InstallRoute` 和 `RemoveRoute` 移到 `GateBattleRoute.cs`。统一修改 Fantasy `RouteComponent`、`RoutedMatchId` 和 `InputAddress`。开局、掉线、重连、结算调用同一组方法。路由移除按对应 `MatchId` 核对。
2. 将 `MatchRecovery.Restore(..., bool resume)` 拆成 `ResumeBattleAsync(session, matchId, requestId)` 和 `GetBattleSnapshotAsync(session, matchId, requestId, lastVerifiedFrame)`，共用成员资格检查。重连方法按 RPC 回包、复核原会话及成员身份、安装路由、返回成功排列。在线快照沿用当前绑定，并在 RPC 返回后复核请求身份。重连复核失效时补撤销原会话版本。

**验收**覆盖 `SESSION-01`、`RECOVER-01–02`、`RECOVER-04`。检查重连成功回包前路由已可用、快照与回包以两种顺序到达都能接续、迟到撤销只影响对应版本。 [现有路由操作](Server/Hotfix/Gate/MatchCoordinator.cs#L210) · [现有恢复入口](Server/Hotfix/Gate/MatchRecovery.cs#L83)

## 第 4 批 · Scene 初始化与 Battle 生命周期

1. 将 `OnCreateScene` 的初始化入口归入 `RootLifecycle.cs`，用配置生成的 `SceneType.Gate`、`SceneType.Battle` 分派到 `InitializeGate` 和 `InitializeBattleRoot`。使用 `SceneRuntimeType.Root` 守卫 Root 初始化，Battle SubScene 继续经创建路径挂载单局组件。Gate 的就绪标记在数据库和索引准备成功后设置。场景类型判断与开局使用的 Battle Root 寻址分别保留明确入口。
2. 从 `BattleSystem` 迁出 `registry.CreateMatchAsync(...)`、`registry.EnqueueControl(...)`、`registry.Tick(now)`，由 `BattleRegistryComponentSystem` 负责调度。注册入口保存 `TimerId`，`BattleRegistryComponentDestroySystem` 负责停止定时器并清理 ID。清理时检查定时器组件的存活状态，按当前 Fantasy 版本的 Scene 销毁顺序验证。
3. `Tick` 依次执行本轮控制队列、补到期帧和检查结算重试。单帧推进依次消费输入、调用 `BattleSimulation.Step`、计算哈希、发送确认帧、冻结终局结果。输入 Handler 调用 `binding.AcceptInput(message)`。Battle 恢复 Handler 把业务操作交给现有 `BattleRecovery` 的具名方法，沿用同一个控制队列和返回后的复核。
4. 参考 `RoomDebugOptions`，集中读取现有 `DEMO_QA_*` 开关，将战斗时钟倍率交给调度侧。一次性故障的触发记录由对应流程持有。结算发送继续按同一份冻结结果和现有回执处理。

**验收**检查 Gate、Battle Root 各初始化一次，同类型 Battle SubScene 只挂载单局状态，Battle Root 停止后定时器释放。运行 `START-01–02`、`BATTLE-01`、`SESSION-01`、`RECOVER-02`、`SETTLE-01` 和 `REPLAY-01–02`。核对 `4、4、2` 补帧，帧边界控制顺序，第 0 帧快照与确认帧的顺序，以及最终帧哈希。 [当前 Gate 初始化](Server/Hotfix/Gate/GatePersistence.cs#L16) · [当前 Battle 调度](Server/Hotfix/Battle/BattleSystem.cs#L225) · [参考场景分派](<../LockstepArcade-TEngine-Fantasy-Demo-main/Server/Hotfix/OnCreateScene_Config.cs#L9>) · [参考定时器清理](<../LockstepArcade-TEngine-Fantasy-Demo-main/Server/Hotfix/Component/Room/RoomManageComponentSystem.cs#L421>)

## 共同验证

实施顺序、逐项通过标准和验收证据见 [服务器重构任务表与验收标准](<Fantasy 服务器重构任务表与验收标准.md>)。

每批审查本批涉及的组件和协议处理类，分别核对类名的 `Component` 和 `Handler` 后缀。

每批逐项核对涉及的函数和数据结构是否有准确的注释。重构收尾时走查整个服务端手写 C#，补齐此前各批未涉及的声明。

每批从项目根目录构建服务端和运行现有 .NET 用例，再执行该批对应的 Unity、KCP 和 MongoDB 联调。按现有验收方案核对错误码、回执、房间版本、消息顺序、持久化和逐帧重放。 [双端联调与验收方案](<双端联调与验收方案.md>)

```powershell
dotnet build Server/Main/Main.csproj
dotnet test Tests/Replay/CoreReplay.Tests.csproj
```
