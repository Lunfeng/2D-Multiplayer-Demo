# Fantasy 服务器重构任务表与验收标准

按实施顺序推进，任务通过对应验收后更新状态并补上证据。四批重构以同一份现有协议、错误码、房间版本和战斗时序作为行为基线。联调步骤与测试环境沿用项目已有用例。 [服务器重构方案](<Fantasy 服务器重构方案.md>) · [双端联调与验收方案](<双端联调与验收方案.md>)

## 实施前

| 编号 | 实施任务 | 通过标准 | 验收方式 | 状态 |
| --- | --- | --- | --- | --- |
| SR-00 | 记录当前服务端基线 | 记录当前代码版本、.NET 和 Unity 版本、运行配置，以及构建和现有 .NET 测试结果。将基线中出现的失败或差异写入记录，供重构后对比。 | 服务端构建、.NET 测试、现有联调记录 | 通过 |

## 第 1 批 · 账号组件与登录

| 编号 | 实施任务 | 通过标准 | 验收方式 | 状态 |
| --- | --- | --- | --- | --- |
| SR-01 | 建立 `GateAccountComponentSystem`。迁移 `accounts.LoginAsync`、`TryGetCurrent` 和 `TryGetBinding`。由 `LoginHandler` 将 `LoginResult` 映射到协议响应。 | 两条连接并发登录同名账号只产生一个 `PlayerId` 和一条当前绑定。新登录、回原房、恢复待结算页时，入口页、房间视图和结算视图与对应场景一致。 | 代码走读、`ROOM-01`、`RECOVER-01`、`SETTLE-02` | 通过 |
| SR-02 | 将断线清理和余额合并收口到 `accounts.OnSessionDisposed`、`accounts.ApplyBalance`。 | 顶号先提交新绑定。迟到的旧 Session 销毁只处理对应 `SessionStamp`，新绑定仍有效。登录和结算调用同一个余额写入口，合并后保留较高版本的余额。 | 走读两个余额写入场景，运行 `SESSION-01`、`SETTLE-02` | 通过 |
| SR-03 | 将挂载到 Gate 的 `GatePersistence` 更名为 `GatePersistenceComponent`，更新挂载和查询。 | Gate 启动时挂载该组件。数据库和索引初始化完成后进入就绪状态，初始化期间登录仍返回 `GateNotReady`。登录和结算均能取得各自的存储入口。 | 服务端构建、Gate 启动记录、`ROOM-01`、`SETTLE-02` | 通过 |

## 第 2 批 · 房间操作与阶段转换

| 编号 | 实施任务 | 通过标准 | 验收方式 | 状态 |
| --- | --- | --- | --- | --- |
| SR-04 | 建立 `GateRoomComponentSystem`。迁移建房、入房、退房、选座、准备和关闭结算，由具名入口处理请求校验和回执。 | Handler 直接调用具体操作，选座接收 `int seat`，准备接收 `bool ready`。六人抢同一座时一条成功、五条 `SeatOccupied`，`Revision` 只加一。旧成员请求保留当前房间状态，退房及关闭结算的重复请求复用原回执语义。 | 代码走读、`ROOM-01–03`、`SETTLE-03` | 通过 |
| SR-05 | 将开局校验和房间阶段转换迁入 Room 扩展方法，将两个开局索引的成对登记收口到 `matches.RegisterStart`。 | 取得 ID 后重新核对会话与房间，登记同一局的索引和 `Starting` 时处于同一段无 `await` 的 Gate 执行。同一请求重试沿用原 `MatchId`，最多创建一个 SubScene。中止先提交时回 `Waiting`，激活先提交时原局继续。 | 开局回包丢失、重复请求和中止竞争，`START-01–02` | 通过 |
| SR-06 | 由 `rooms.TryApplyMatchSettlement` 提交结算后的房间状态，结算服务协调持久化和通知。 | 房间仍指向原 `MatchId` 时才恢复 `Waiting`，保留座位、清除准备、按冻结的 `JoinOrder` 标记待结算，房间版本只加一。持久化后先发 `MatchFinished`，再广播 `RoomStateChanged`。重复提交时每位冻结参赛者只有一条奖励流水，原房可开新局。 | 核对消息顺序、房间版本、MongoDB 结果和奖励流水，运行 `SETTLE-01–03` | 通过 |

## 第 3 批 · Gate 路由与恢复

| 编号 | 实施任务 | 通过标准 | 验收方式 | 状态 |
| --- | --- | --- | --- | --- |
| SR-07 | 将安装和移除输入路由迁到 `GateBattleRoute`。 | 开局、掉线、重连和结算统一经过该入口。Fantasy 路由项与绑定上的 `RoutedMatchId`、`InputAddress` 一起更新。旧局清理后，新局输入路由仍可用。 | 代码走读、`SESSION-01`、`SETTLE-03` | 通过 |
| SR-08 | 将恢复入口拆成 `ResumeBattleAsync` 和 `GetBattleSnapshotAsync`。 | 手动重连在成功回包前装好路由。重连期间换会话或退房时，复核失败会清理对应旧版本。在线快照沿用当前绑定，从快照帧的下一帧继续。快照与重连回包的两种到达顺序均可恢复一次。 | 记录 `MatchId`、`RequestId`、会话版本和快照帧号，运行 `RECOVER-01–02`、`RECOVER-04` | 通过 |

## 第 4 批 · Scene 初始化与 Battle 生命周期

| 编号 | 实施任务 | 通过标准 | 验收方式 | 状态 |
| --- | --- | --- | --- | --- |
| SR-09 | 在 `RootLifecycle` 按场景类型分派初始化，由 Registry 系统负责定时器启停。 | Gate 和 Battle Root 分别初始化一次。创建同类型 Battle SubScene 时仅挂载单局组件，Battle Root 定时器数量保持一份。关闭 Battle Root 后定时器释放，后续调度次数保持不变。 | 记录 Scene 类型、运行时类型、初始化次数和定时器启停，联动 `START-01–02` | 通过 |
| SR-10 | 迁移 `registry.CreateMatchAsync`、`EnqueueControl` 和 `Tick`，提取具名的单帧步骤、输入接收和恢复操作。 | 控制命令先于逻辑帧提交。10 帧到期时连续三次补帧为 `4、4、2`。合法窗口内采用首份有效输入，缺失输入回退为空操作。第 0 帧快照先于确认帧，最后一帧先广播再冻结结果。 | 运行 Battle 运行时用例及 `BATTLE-01`、`START-01–02`、`SESSION-01`、`RECOVER-02`、`SETTLE-01` | 通过 |
| SR-11 | 集中读取现有 `DEMO_QA_*` 开关，将时钟倍率交给调度侧。 | 默认运行仍按 30 Hz 推进。开启对应开关时，现有开局回包丢失、旧版本撤销和结算故障用例仍能触发预期分支。结算重试使用同一份冻结结果并按原回执收尾。 | 默认配置和故障注入分别运行，`START-02`、`SESSION-01`、`SETTLE-01–02` | 通过 |

## 整体交付验收

| 编号 | 验收项 | 通过标准 | 验收证据 | 状态 |
| --- | --- | --- | --- | --- |
| SR-12 | 命名与职责 | 所有挂载组件的类以 `Component` 结尾，协议消息与 RPC 处理类以 `Handler` 结尾，组件扩展类按 `XxxComponentSystem` 命名。从登录、选座、开局、重连和结算入口能追到负责的组件或协调器。在账号、房间和战斗链路上逐项核对关键状态写入口。 | 命名与调用链走读记录 | 通过 |
| SR-13 | 中文注释全量走查 | `Server/Main`、`Server/Entity` 和 `Server/Hotfix` 下手写 C# 的每个函数和数据结构都有准确的中文注释，覆盖公开和私有方法、构造函数、重写方法、具名局部函数、类、结构体、记录和枚举。涉及异步复核、版本、幂等、帧边界和销毁时序的声明写明相应约束。 | 按目录记录走查范围和补齐结果 | 通过 |
| SR-14 | 全量构建与双端回归 | 服务端 Release 构建通过，现有 .NET 用例全部通过，按联调方案重跑 19 个必测用例。发布回放双方各有 9091 条记录，逐帧哈希、规范状态字节、有序事件及四个检查点的双向恢复结果一致。 | 构建与测试输出、双端日志、MongoDB 核对结果、回放比较输出 | 通过 |

每批完成后执行以下命令，再运行该批表格中的联调用例。最终验收以本轮结果为准。 [联调执行顺序](<双端联调与验收方案.md#L7>) · [发布回放入口和检查条件](<双端联调与验收方案.md#L93>)

```powershell
dotnet build Server/Main/Main.csproj -c Release
dotnet test Tests/Replay/CoreReplay.Tests.csproj -c Release
```

验收记录按任务编号填写执行环境、用例、实际结果与日志或比对文件链接。涉及会话、对局或确认帧时，附相应的标识与关键帧号，方便定位差异。 [项目验收记录示例](PROGRESS.md#L87)

## 本轮验收记录

### SR-00 · 实施前基线

- 2026-12-05，分支 `main`，HEAD `43a2b54f732b4a420e2c2ac6ada20df124d92f28`。工作区已有一份修改的客户端服务日志和两份未跟踪的服务器重构文档，见 Git 快照。 [工作区快照](Evidence/ServerRefactor/SR-00/git-status.txt)
- .NET SDK 9.0.315，服务端目标 `net9.0`，Fantasy-Net 2026.1.2005。UnityMCP 确认客户端使用 Unity 2022.3.58f1、StandaloneWindows64，项目 Standalone 采用默认 Mono 后端。
- 本机使用 `-m Develop`。Gate Root 1001 对外 KCP 20000，对内 TCP 11001。Battle Root 1002 使用 TCP 11002。MongoDB 8.0.15 使用 `127.0.0.1:27028` 的 `multiplayer-demo` 副本集与 `multiplayer_demo` 数据库。 [运行配置](Server/Main/Fantasy.config)
- 服务端 Release 构建通过，0 警告、0 错误。.NET Release 测试通过 11/11。首次并行构建与测试争用共享 Entity DLL，MSBuild 重试后通过，串行复跑也通过。 [构建日志](Evidence/ServerRefactor/SR-00/server-build.log) · [首次测试](Evidence/ServerRefactor/SR-00/dotnet-test.log) · [串行复跑](Evidence/ServerRefactor/SR-00/dotnet-test-serial.log)
- 上轮 19 项联调及 9091 帧逐帧回放作为行为对照，覆盖并发登录、顶号、回房以及事务故障后的余额恢复。 [历史验收记录](<Evidence/ClientRefactor/验收记录.md>)

### SR-01–03 · 账号组件与登录

- 2026-12-05，Unity 2022.3.58f1 Play Mode 通过 UnityMCP 连到本轮构建的服务端。联调使用隔离的 KCP 20020、TCP 11021/11022 和 MongoDB 测试数据库。测试结束后还原临时客户端测试入口。服务端 Release 构建 0 警告、0 错误，现有 .NET Release 测试 11/11 通过。 [测试运行配置](Evidence/ServerRefactor/SR-01-03/runtime-config.xml) · [构建](Evidence/ServerRefactor/SR-01-03/server-build.log) · [.NET 测试](Evidence/ServerRefactor/SR-01-03/dotnet-test.log)
- SR-01 的 ROOM-01、RECOVER-01 和 SETTLE-02 通过。同名并发登录在 MongoDB 多数派读中只有一条账号记录，均对应 PlayerId 3。重登回到 RoomId 1、座位 3，未手动重连前没有战斗流。MatchId 257 结算后，掉线玩家 260 重登拿到原座位 4 和原局待结算视图。 [房间与恢复](Evidence/ServerRefactor/SR-01-03/room-session-recovery.json) · [结算](Evidence/ServerRefactor/SR-01-03/settlement.json) · [MongoDB 多数派读](Evidence/ServerRefactor/SR-01-03/mongodb-majority.json)
- SR-02 的 SESSION-01、SETTLE-02 通过。MatchId 1 的旧版本 2 在第 98 帧前被撤销，目标 106 和 107 的旧输入未被采用。第 117 帧附近重发旧撤销后，版本 3 的输入在第 120 帧被采用，两端哈希同为 `da9e902f497ad578`。登录和结算共用 `ApplyBalance`，仅较高余额版本写入。结算故障注入中回滚前后多数派读相同，提交结果不明时由多数派确认，MatchId 257 的四位冻结参赛者各有一条奖励记录并得到 5 金币、版本 1。 [会话与输入](Evidence/ServerRefactor/SR-01-03/server-room-session.log) · [事务及终局帧 9090](Evidence/ServerRefactor/SR-01-03/server-settlement-retry.log) · [余额入口](Server/Hotfix/Gate/GateAccountComponentSystem.cs)
- SR-03 通过。隔离库中的索引冲突使 Gate 进入初始化重试，真实 KCP 登录返回 `GateNotReady`。移除冲突索引后 Gate 报告就绪。常规运行中的 ROOM-01 验证账号存储入口，SETTLE-02 验证结算存储入口。 [初始化期间的登录](Evidence/ServerRefactor/SR-01-03/gate-not-ready.json) · [冲突解除与 Gate 就绪](Evidence/ServerRefactor/SR-01-03/server-readiness.log)
- 首次结算用例因 UnityMCP 查询返回空响应而中断，调整测试作业轮询后通过。独立的就绪后补测曾在 Play Mode 切换后卡在作业状态，已停止该次作业。 [结算中断记录](Evidence/ServerRefactor/SR-01-03/settlement-interrupted.json) · [就绪补测作业](Evidence/ServerRefactor/SR-01-03/gate-ready.json)

### SR-04–06 · 房间操作与阶段转换

- Release 构建 0 警告、0 错误，.NET 测试 11/11。ROOM-01–03 与 START-01–02 的 KCP 用例通过。六人抢座以 1 成功、5 `SeatOccupied` 提交 `Revision 6→7`。MatchId 1 的激活回包丢失后重试仍查询同一局，双方在第 0 至 112 帧的哈希匹配。 [构建](Evidence/ServerRefactor/SR-04-06/server-build.log) · [.NET](Evidence/ServerRefactor/SR-04-06/dotnet-test.log) · [房间和开局](Evidence/ServerRefactor/SR-04-06/room-start.json) · [开局对账](Evidence/ServerRefactor/SR-04-06/server-start.log)
- SR-04 的回执入口收口到房间组件。SR-05 在复核会话、版本和房间后，同一段 Gate 执行登记对局与开局请求，再提交 `Starting`。中止先提交时逻辑帧停在 0，激活先提交时原局继续。 [房间职责](Server/Hotfix/Gate/GateRoomComponentSystem.cs) · [开局控制竞态](Evidence/ServerRefactor/SR-14/dotnet-test.log)
- SR-06 的房间状态和版本由房间组件提交。结算代码走查确认先发 `MatchFinished`，再广播已提交的房间版本。第二批首次结算 Play Mode 作业超时，服务端无对应的联机请求。随最终版本用独立作业重新通过 SETTLE-01–03，验证事务回滚、丢回执、冻结名单发奖、版本 1 和原房 MatchId 1→2。 [初次作业](Evidence/ServerRefactor/SR-04-06/settlement.json) · [结算并发与冲突](Evidence/ServerRefactor/SR-09-11/server-settlement-parallel.log) · [事务和原房重开](Evidence/ServerRefactor/SR-09-11/settlement-draw.json) · [MongoDB 多数派读](Evidence/ServerRefactor/SR-09-11/settlement-draw-mongodb-majority.json)

### SR-07–08 · Gate 路由与恢复

- Release 构建 0 警告、0 错误，.NET 测试 11/11。首轮恢复作业读取 UnityMCP 状态时返回不完整的 SSE，最终版采用 UTF-8 解析和状态查询重试重新运行所有相关用例。 [构建](Evidence/ServerRefactor/SR-07-08/server-build.log) · [.NET](Evidence/ServerRefactor/SR-07-08/dotnet-test.log)
- 最终版 SESSION-01、RECOVER-01–02、RECOVER-04 和 SETTLE-03 通过。MatchId 6 旧输入 106/107 被丢弃，第 120 帧采用新输入，两端哈希为 `8e86f3425f7840c4`。MatchId 8 的 RPC 先到，从第 6 帧接续。MatchId 10 的快照先到，从第 5 帧接续。两次 RequestId 都为 110，地图各加载一次。原房开新局后，旧局输入和关页重试未污染新局。 [恢复 Play Mode](Evidence/ServerRefactor/SR-09-11/normal.json) · [新局路由](Evidence/ServerRefactor/SR-09-11/settlement-win.json)

### SR-09–11 · Scene 初始化与 Battle 生命周期

- Release 构建 0 警告、0 错误，.NET 测试 11/11。Gate 1001 和 Battle 1002 各初始化一次，多个单局 SubScene 共用 Battle Root 的定时器 2。独立关闭检查确认定时器 ID 清为 0，关闭后排队的控制在等待期间执行 0 次。首次关闭探针等待时仍在已销毁场景的同步上下文中，改为从线程池继续后通过。 [构建](Evidence/ServerRefactor/SR-09-11/server-build.log) · [Root 日志](Evidence/ServerRefactor/SR-09-11/server-lifecycle.log) · [停止调度](Evidence/ServerRefactor/SR-09-11/timer-result.txt)
- SR-10 的可控时钟补帧为 `4、4、2`，验证 12 帧窗口、首份有效输入和缺失输入。真实 KCP 双会话从第 0 帧快照接续至第 112 帧，顶号撤销和快照回包顺序用例通过。 [帧边界断言](Evidence/ServerRefactor/SR-14/dotnet-test.log) · [常规 Play Mode 11/11](Evidence/ServerRefactor/SR-09-11/normal.json)
- SR-11 使用默认 30 Hz 完成常规联调。开局激活回包、旧版本撤销、事务回滚、提交结果不明、结算回包丢失、并行重复和不同哈希的故障分支均被触发。结算回复成功后回收 SubScene，Battle Root 仍查询到 `Finished` 且地址为 0。 [开局回包](Evidence/ServerRefactor/SR-09-11/server-lifecycle.log) · [掉线与回滚](Evidence/ServerRefactor/SR-09-11/server-settlement-draw.log) · [冲突与回收](Evidence/ServerRefactor/SR-09-11/server-settlement-parallel.log)

### SR-12–14 · 最终验收

- SR-12 走查 8 个本项目 Fantasy 组件和 20 个协议 Handler 的命名及调用。账号系统写当前绑定和余额，房间系统写房间阶段与版本，Battle Root 注册表推进控制和逻辑帧，跨场景流程经协调器。
- SR-13 以 C# 语法树核对手写声明。Main 共 2 个文件、1 个类型、2 个函数（含顶层入口）。Entity 共 5 个文件、29 个类型、2 个函数。Hotfix 共 19 个文件、47 个类型、115 个函数。已走查中文注释及异步复核、版本、幂等、帧边界与销毁顺序。 [注释与命名核对](Evidence/ServerRefactor/SR-14/source-audit.log)
- 最终服务端 Release 构建 0 警告、0 错误，.NET 11/11，Unity Edit Mode 8/8。回放使用本轮 .NET Release 运行器及工作区现有 Unity 2022.3.58f1 Windows Mono 发布 Player，客户端与共享 Core 源码没有本轮改动。协议字段、配置键、地图与规则摘要和状态编码版本一致。 [Release](Evidence/ServerRefactor/SR-14/server-build.log) · [.NET](Evidence/ServerRefactor/SR-14/dotnet-test.log) · [Edit Mode](Evidence/ServerRefactor/SR-14/editmode.json) · [协议](Evidence/ServerRefactor/SR-14/protocol-alignment.log) · [服务端配置](Evidence/ServerRefactor/SR-14/server-config.log) · [Player 配置](Evidence/ServerRefactor/SR-14/player-config.log)

| 必测用例 | 结果 | 本轮证据 |
| --- | --- | --- |
| CORE-01 | 通过 | [协议](Evidence/ServerRefactor/SR-14/protocol-alignment.log) · [错误配置拒绝](Evidence/ServerRefactor/SR-14/editmode.json) · [发布配置](Evidence/ServerRefactor/SR-14/player-config.log) |
| CORE-02 | 通过 | [.NET 短回放](Evidence/ServerRefactor/SR-14/dotnet-test.log) · [Unity 短回放](Evidence/ServerRefactor/SR-14/editmode.json) |
| ROOM-01 | 通过 | [并发登录与建房重发](Evidence/ServerRefactor/SR-09-11/normal.json) · [多数派读](Evidence/ServerRefactor/SR-09-11/normal-mongodb-majority.json) |
| ROOM-02 | 通过 | [六人抢座、第七连接和版本 6→7](Evidence/ServerRefactor/SR-09-11/normal.json) |
| ROOM-03 | 通过 | [旧入房序号、旧版本和房主顺延](Evidence/ServerRefactor/SR-09-11/normal.json) |
| START-01 | 通过 | [第 0 至 112 帧](Evidence/ServerRefactor/SR-09-11/normal.json) · [回包和活动视图扣留](Evidence/ServerRefactor/SR-09-11/lifecycle.json) · [房主 Player](Evidence/ServerRefactor/SR-14/DualPlayer-battle/A.log) · [来宾 Player](Evidence/ServerRefactor/SR-14/DualPlayer-battle/B.log) |
| START-02 | 通过 | [激活回包丢失后沿用对局](Evidence/ServerRefactor/SR-09-11/server-lifecycle.log) · [中止/激活两种顺序](Evidence/ServerRefactor/SR-14/dotnet-test.log) |
| BATTLE-01 | 通过 | [4、4、2 及输入窗口](Evidence/ServerRefactor/SR-14/dotnet-test.log) · [真实确认帧](Evidence/ServerRefactor/SR-09-11/normal.json) |
| SESSION-01 | 通过 | [旧版本清理与新输入](Evidence/ServerRefactor/SR-09-11/normal.json) · [旧输入扣留和释放](Evidence/ServerRefactor/SR-01-03/server-room-session.log) |
| RECOVER-01 | 通过 | [保留房间和座位、同局重连、单次退场](Evidence/ServerRefactor/SR-09-11/normal.json) |
| RECOVER-02 | 通过 | [快照与成功回包两种顺序](Evidence/ServerRefactor/SR-09-11/normal.json) |
| RECOVER-03 | 通过 | [道具槽恢复和满值变体](Evidence/ServerRefactor/SR-09-11/normal.json) |
| RECOVER-04 | 通过 | [缺帧、溢出、错误哈希和不匹配版本](Evidence/ServerRefactor/SR-09-11/normal.json) · [结算抢先](Evidence/ServerRefactor/SR-09-11/settlement-win.json) |
| RECOVER-05 | 通过 | [预测回滚、对象复用及音效](Evidence/ServerRefactor/SR-09-11/normal.json) |
| SETTLE-01 | 通过 | [掉回执后回收](Evidence/ServerRefactor/SR-09-11/server-settlement-win.log) · [重复提交和哈希冲突](Evidence/ServerRefactor/SR-09-11/server-settlement-parallel.log) · [胜负奖励 10/2](Evidence/ServerRefactor/SR-09-11/settlement-win-mongodb-majority.json) · [平局奖励 5](Evidence/ServerRefactor/SR-09-11/settlement-draw-mongodb-majority.json) |
| SETTLE-02 | 通过 | [回滚和结果不明后的多数派读](Evidence/ServerRefactor/SR-09-11/server-settlement-draw.log) · [离房、掉线和重登](Evidence/ServerRefactor/SR-09-11/settlement-draw.json) |
| SETTLE-03 | 通过 | [同房重开、关页重试和旧消息隔离](Evidence/ServerRefactor/SR-09-11/settlement-win.json) · [房主 Player](Evidence/ServerRefactor/SR-14/DualPlayer-settlement/A.log) · [来宾 Player](Evidence/ServerRefactor/SR-14/DualPlayer-settlement/B.log) |
| REPLAY-01 | 通过 | [双方各 9091 帧，哈希、规范字节、有序事件一致](Evidence/ServerRefactor/SR-14/replay/compare.log) · [终局检查和元数据](Evidence/ServerRefactor/SR-14/replay/dotnet/metadata.json) |
| REPLAY-02 | 通过 | [90 帧双向](Evidence/ServerRefactor/SR-14/replay/compare-90.log) · [240 帧双向](Evidence/ServerRefactor/SR-14/replay/compare-240.log) · [4500 帧双向](Evidence/ServerRefactor/SR-14/replay/compare-4500.log) · [9089 帧双向](Evidence/ServerRefactor/SR-14/replay/compare-9089.log) |
