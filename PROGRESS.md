# 首版开发进度

**当前状态** 2026-12-05，T01 至 T05 完成，19 个必测用例全部通过。

| 任务 | 验收状态 |
| --- | --- |
| T01 · 双端工程与共享战斗回放 | CORE-01、CORE-02 通过 |
| T02 · 登录、大厅与六座房间 | ROOM-01 至 ROOM-03 通过 |
| T03 · 双客户端开局与确认帧 | START-01、START-02、BATTLE-01、RECOVER-05 通过 |
| T04 · 顶号、退场与快照恢复 | SESSION-01、RECOVER-01 至 RECOVER-04 通过，实际结算抢先已复验 |
| T05 · 持久结算、下一局与发布验收 | SETTLE-01 至 SETTLE-03、REPLAY-01、REPLAY-02 通过，已核验发布构建 |

**关键决策** 从项目根目录 `D:/Documents/Unity Projects/2D Multiplayer Demo` 执行，沿用客户端 `D:/Documents/Unity Projects/2D Multiplayer Demo/Client/2D Multiplayer Demo`。客户端已连接 UnityMCP（`com.coplaydev.unity-mcp`）。以 v1.0 框架和主设计第 8 节为基线。 [TASKS.md](TASKS.md)

**启动入口** 本机 MongoDB 副本集 `multiplayer-demo` 监听 `127.0.0.1:27028`。服务端从 `Build/Server` 运行 `Server.Main.exe -m Develop`，客户端双开 `Build/Windows/2D Multiplayer Demo.exe`。客户端默认连接 `127.0.0.1:20000`。本次验收结束时由发布服务端监听该端口，按正常 30 Hz 运行。

## T01 执行记录

2026-12-05。项目根目录未包含 Git 元数据。UnityMCP `mcpforunity://project/info` 确认连接的是指定客户端，当前打开 Unity 2022.3.58f1，目标 StandaloneWindows64，Standalone 使用默认 Mono 后端。机器另装有 Unity 6000.0.81f1 和 Windows 构建支持。优先核实 Unity 2022.3.62f1 的可用性，避免跨主版本升级现有 2D 工程。已确认 .NET SDK 9.0.315 和随项目的 Fantasy-Net 2026.1.2005 nupkg。未发现运行中的本地 MongoDB 或默认安装目录，后续需要验证本地副本集事务。

当前编写共享 Core 和规范配置及快照编解码。CORE-01 和 CORE-02 等双端证据后再登记通过。

已在既有客户端通过 Unity Editor API 创建带六座出生点、矩形边界和道具点 10 的 DemoArena 及规则资产。导出清单键为 (1,1,1,1)；地图 SHA-256 e82e4bdbb642b3ba1a93a2e58756f4f5b99815df95c259fad18e24ea21db3a32；规则 SHA-256 f12e06173b3303645414f20edcf8aed1d0638c5e5686e46c3cbac68237e7875e。证据为 Assets 下的 release.json 与 Evidence/T01/protocol-alignment.log 和 dotnet-build.log。同步生成 31 个 Outer 类，并保存 Protocol/OpCode.Cache。修复了 Unity 将包内 .NET 输出再次导入的问题，构建目录移到 Shared/.dotnet。

.NET 首轮四组黄金哈希及事件全部一致，八项 NUnit 测试中七项通过。快照篡改测试原改动使随机种子变为零，命中结构错误。已把篡改改为保持随机种子合法，重跑证据见 Evidence/T01/dotnet-replay.log，首轮见 dotnet-replay-first-failure.log。安装并核实 2022.3.62f1c1（Windows 构建支持）。原 Unity 工程无场景未保存变更，已请求正常关闭 2022.3.58f1，以便在既有路径运行新版本 Edit Mode。下一步核对 XML 和兼容构建，再决定 T01 验收能否通过。

2026-12-05 恢复 Goal。按用户要求以其验证过的 Unity 2022.3.58f1 继续，重新核实 UnityMCP 连到既有项目和 StandaloneWindows64。此前用兼容编辑器运行的八项 Edit Mode 已全部通过，见 Evidence/T01/unity-editmode.xml。当前对用户选定的编辑器补跑。MongoDB 8.0.15 的 mongod.exe 已下载并解包，下一阶段用独立端口和数据目录建立本地副本集。

### T01 通过证据

- CORE-01 通过。Fantasy 双端版本 2026.1.2005，协议导出和 31 个 Outer 类型对齐，见 [导出](Evidence/T01/protocol-export.log) 与 [字段和 opcode](Evidence/T01/protocol-alignment.log)。[.NET Release 构建](Evidence/T01/dotnet-build.log) 与 [Unity Windows x64 Mono 构建](Evidence/T01/unity-58-windows-build.json) 均无错误。实测 [.NET 配置摘要](Evidence/T01/dotnet-config.log) 与 [Windows Player 读取打包产物的摘要](Evidence/T01/unity-58-player-config.log) 完全一致。两个运行时均通过协议往返、损坏配置、错误版本和损坏快照断言。
- CORE-02 通过。四份样本第 240、241 帧的固定哈希和有序事件完全一致，满槽、端点外 1 raw、全满生成点、复活及同帧退场变体通过。[.NET 短回放 8/8](Evidence/T01/dotnet-replay.log) · [Unity 2022.3.58f1 Edit Mode 8/8](Evidence/T01/unity-58-editmode.json)。
- 复现入口从项目根目录运行 `dotnet build MultiplayerDemo.sln -c Release`、`dotnet test Tests/Replay/CoreReplay.Tests.csproj -c Release --logger 'console;verbosity=detailed'`、`dotnet Tools/ProtocolExportTool/Fantasy.ProtocolExportTool.dll export --silent --config Protocol/ExporterSettings.json`、`pwsh -File Tests/Replay/Verify-Protocol.ps1`。Unity Test Runner 运行 Edit Mode 的 Game.Core.Tests。

## T02 执行记录

2026-12-05 开始。T01 两个验收用例已通过。先按 Gate 和客户端设计实现注册登录、会话换绑与六座房间，再经实际 KCP 和双 Unity 实例验收。

T02 已实现 Gate 账号唯一索引、业务 ID 号段、会话版本、房间快照和房间操作回执。服务端两个 Root 已启动，Gate KCP 监听 20000。MongoDB 8.0.15 使用本地 27028 单节点副本集，读回已提交的一笔事务。[MongoDB 事务](Evidence/T02/mongodb-transaction.log) · [Gate 启动日志](Evidence/T02/server.log)。Fantasy 曾读入自动生成的模板配置，现由 Entity 的 AdditionalFiles 明确引用 Server/Main/Fantasy.config，两个 Root 已正常注册。

客户端已通过 Unity Editor API 保存 Boot.unity，Inspector 引用常驻控制器及 uGUI 三个页面，构建列表为 Boot 与 DemoArena。下一步执行实际 KCP 房间用例及双独立 Player 按钮核对。

ROOM-01 至 ROOM-03 的真实 KCP Play Mode 已通过，日志见 [房间集成测试](Evidence/T02/room-playmode-first-run.json)。数据库核对同名账号仅一条且 ID 一致，见 [账号查询](Evidence/T02/room-01-db-count.log)。两个 Windows Player 已启动并正常初始化渲染。桌面会话为 Disc 且 LockApp 存在，电脑操作工具捕获失败并报告拒绝访问。已请用户解锁或重新连接桌面以补实体鼠标操作和目视核对。并行通过独立 Player 内部的 EventSystem 驱动真实场景按钮，保存画面、房间投影与操作结果。

三个必测用例已通过。Windows x64 Mono 的两个独立开发 Player 均由真实 EventSystem 完成登录、建房、加入、选座、准备、退房与返回登录，见 [房主日志](Evidence/T02/DualPlayerFinal/A.log) 和 [来宾日志](Evidence/T02/DualPlayerFinal/B.log)。桌面解锁后实际看到了登录及大厅页面，并发现了两处手工测试才显现的问题。已为 Boot 添加清屏相机并复核画面，已补 Fantasy KCP 心跳以维持等待操作的连接。当前防火墙提示由开发构建触发，遮挡窗口，人工流程待点「取消」后继续，游戏所需的本地连接已用上述两个 Player 验证。三项正式用例已通过，准备并行建立 T03，不把黑帧截图计入证据。

### T02 通过证据

- ROOM-01、ROOM-02、ROOM-03 均通过 [真实 KCP Play Mode](Evidence/T02/room-playmode-first-run.json)。同名账号只持久化一条记录，重发建房返回原 RoomId。六人抢座为 1 成功、5 SeatOccupied，Revision 6→7，第七人 RoomFull。旧 JoinOrder 和过期 Revision 均不修改状态，房主按座位环顺延，末人退出后房号不可再加入。 [账号查询](Evidence/T02/room-01-db-count.log)
- 桌面解锁后对两个发布 Player 实际点击并目视验证：accept-host 登录建房 100001、选择上队首座；accept-guest 登录、打开房号弹窗加入同房、选择下队首座、准备、主动退房回到大厅。房主看到来宾席位清空。点击截图留在本聊天电脑操作工具输出。独立双 Player 自动化另外覆盖房主退房、返回登录和退出，见 [房主](Evidence/T02/DualPlayerFinal/A.log) 与 [来宾](Evidence/T02/DualPlayerFinal/B.log)。黑帧截图保留用于诊断。
- 本地使用 MongoDB 127.0.0.1:27028，副本集 multiplayer-demo。构建后从 Server/Main/bin/Release/net9.0 执行 `dotnet Server.Main.dll -m Develop`。Unity Test Runner 运行 Play Mode 的 Game.Room.Tests。

## T03 执行记录

2026-12-05。已读对应设计与验收。Gate 开局协调、Battle Root 和动态 SubScene、确认帧与输入路由已通过 .NET 构建，运行日志保存于 Evidence/T03。正在接入 Unity 战斗时间、场景、确认分支与输入。

T03 已实现 Unity 战斗场景、相机、角色/子弹/道具 Prefab、HUD、本地预测和确认帧。Battle Play Mode 的首次启动因测试程序集缺少 Battle.Core 引用未执行，已补引用。添加 Input System 1.7.0 后 Unity Package Manager 长时间无响应，正在诊断和恢复。当前 T03 四项验收仍待通过。

已用本地归档锁定 Input System 1.7.0，项目启用 Both 并保持 2022.3.58f1。首次联调发现 Fantasy 会话 Address 可为负数，已将地址判空改为等于零。两独立 Player 同一局从第 1 帧确认至 112，暂停地图激活后各缓存 19 帧，覆盖活动房间视图先到和快照先到。WASD、鼠标、E 使用 Gameplay.inputactions。开局激活完成后丢弃返回，Gate 对账确认 Active 且双方仍各收到一次第 0 帧。可控时钟和竞态测试 3/3。证据在 Evidence/T03 的 DualPlayer、start-reconciliation-playmode.json、server-start-reconciliation.log 和 dotnet-runtime-tests.log。

## T04 执行记录

2026-12-05。已读框架、Gate、Battle、客户端和验收对应章节。接入精确会话版本撤销、角色主动离场、重连和在线快照。T03 的 RECOVER-05 真实链路已核验预测回滚与哈希，播放器效果复用及音效消重在后续回归补证据。

真实 KCP 的顶号、掉线后回原房、手动恢复、重登后退房和单次退场、在线同会话快照已通过。日志见 [T04 真实链路](Evidence/T04/recovery-playmode-first-run.json)。重连到达顺序、道具槽恢复、故障分支仍需完整验收。

2026-12-05，30 Hz 真链路专项验收结果。

- RECOVER-05 通过。匹配 780 的第 101 帧输入在确认后才释放，Unity 已预测的弹体被撤销。第 108 帧按时采用的本地开火复用同一个 SpriteRenderer，确认和重复渲染均未重复播放本地音效。两端第 112 帧哈希均为 `c62658f1b6d3f56b`。[预测与效果](Evidence/T03/prediction-effects-playmode.json)
- SESSION-01 和 RECOVER-01 通过。匹配 897 的第 96 帧保留旧会话已执行输入。帧 106 旧输入已入缓冲，帧 107 旧输入送到 Battle 后扣留。帧 98 撤销后释放，入口返回 BindingInactive。旧撤销再次在帧 117 到达，保留版本 3 的待执行输入，帧 120 实际采用。掉线期间保留座位，未点重连无战斗帧，重登后直接退房只提交一次退场。[客户端验证](Evidence/T04/recovery-session-pickup-playmode.json) · [Battle 注入与释放](Evidence/T04/server-revoke-race.log)
- RECOVER-02 通过。匹配 777 和 778 分别先交付 RPC 和快照，等待期间加载次数为零。旧 Generation 与错误 RequestId 被拒绝。地图暂停时缓存确认帧，各加载一次并从 N+1 核验。[两种顺序和加载](Evidence/T04/recovery-online-playmode.json)
- RECOVER-03 通过。匹配 898 在满生命时恢复生命道具，长按 E 只有一条使用指令，使用事件为零，槽保持。匹配 899 从原座位恢复积分道具，长按仅产生一条使用指令和一个正式事件，HUD 清空。观察者与恢复端最终哈希一致。[道具恢复](Evidence/T04/recovery-session-pickup-playmode.json)
- RECOVER-04 在线分支通过。缺帧停滞约一秒后以 N=42 恢复。超过 120 帧在水位 133 拒绝更早快照，再从 134 接续。哈希错误恢复后首个连续帧再错进入同步失败，保留帧、配置与双方哈希。错误版本显示更新提示。结算抢先随 T05 跑实际 Gate 推送。[在线故障](Evidence/T04/recovery-online-playmode.json)

## T05 并行取证

.NET win-x64 发布运行器与 Unity 2022.3.58f1 StandaloneWindows64 Mono Player 已分别重放 0..9090 共 9091 帧，状态哈希、每帧规范字节与事件顺序完全一致。四个恢复点 90、240、4500、9089 双向八次全通过，第 9091 帧被拒绝。篡改哈希、改动事件、删除一帧三次均定位到第 240 帧。[重放对比](Evidence/T05/replay/compare.log) · [比较器负例](Evidence/T05/replay/comparator-negatives.log) · [Unity 构建](Evidence/T05/unity-build.json)。正在验证实际 MongoDB 事务、结算回包故障和原房再开。

T05 真链路完成一局四人平局并在原房开启下一局，途中一人主动退房、一人掉线。数据库回滚后多数派读取确认重试提交，Battle 在首个回包丢失后等到第二次持久化确认才关闭旧 SubScene。四位冻结参赛者各有一条奖励流水，离房者在线收到余额，掉线者重登取回结算。 [Play Mode](Evidence/T05/settlement-playmode.json) · [服务端](Evidence/T05/server.log) · [数据库](Evidence/T05/mongodb-settlement.log)

## T05 发布回归

2026-12-05。平局 1025 拿到 300:300 与每人 5 金币。事务在第一笔账号更新后中断，重试前的多数派读取证实结果、流水和四个账号余额及版本均与事务前一致。模拟提交结果不明后成功对账。Battle 丢失第一次持久化回执后从原结果重试，停在 9090 帧，收到持久化回执后关闭旧 SubScene。根场景仍返回 Finished，地址为 0。胜负局 1028 确认 300:291，胜负奖额 10 和 2。并行的同结果提交共用一次事务和房间投影，修改最终哈希的提交返回 MatchConflict。实际推送在恢复快照 8608 后、地图激活前进入结算。晚完成的地图已卸载。同房 1027 开新局 1029 后拒绝旧确认帧、输入、结算、重连接口调用和关闭结算回包，继续核验新局。 [平局联调](Evidence/T05/settlement-draw-final.json) · [胜负与页面联调](Evidence/T05/settlement-win-final.json) · [服务端日志](Evidence/T05/server-final-qa.log) · [多数派读](Evidence/T05/mongodb-final.log)

最终构建使用 Unity 2022.3.58f1、Windows x64、Mono 和 .NET 9 win-x64。除专项故障注入外，最终回归在发布服务端的正常 30 Hz 时钟上跑了 Play Mode 11/11，Edit Mode 8/8，.NET 11/11。发布客户端与 .NET 的连续回放逐帧一致。发布服务端已核对正式 Fantasy.config 和配置摘要。Windows 发布构建 0 错误、0 警告。 [Play Mode](Evidence/T05/final-playmode.json) · [Edit Mode](Evidence/T05/final-editmode.json) · [.NET](Evidence/T05/final-dotnet-tests.log) · [客户端构建](Evidence/T05/unity-release-final.json) · [发布客户端配置](Evidence/T05/release-player-config.log) · [服务端发布](Evidence/T05/server-publish-final.log) · [发布客户端重放](Evidence/T05/replay/release-compare.log)

## 19 个必测用例

| 用例 | 状态 | 证据 |
| --- | --- | --- |
| CORE-01 | 通过 | [协议](Evidence/T01/protocol-alignment.log) · [.NET 配置](Evidence/T01/dotnet-config.log) · [发布客户端配置](Evidence/T05/release-player-config.log) |
| CORE-02 | 通过 | [Unity 短回放](Evidence/T05/final-editmode.json) · [.NET 短回放](Evidence/T05/final-dotnet-tests.log) |
| ROOM-01 | 通过 | [真实会话](Evidence/T05/final-playmode.json) · [账号唯一性](Evidence/T02/room-01-db-count.log) |
| ROOM-02 | 通过 | [六人抢座和第七连接](Evidence/T05/final-playmode.json) |
| ROOM-03 | 通过 | [旧请求与退房](Evidence/T05/final-playmode.json) · [双 Player 房主](Evidence/T02/DualPlayerFinal/A.log) · [双 Player 来宾](Evidence/T02/DualPlayerFinal/B.log) |
| START-01 | 通过 | [房间视图先到](Evidence/T03/DualPlayer/A.log) · [快照先到](Evidence/T03/DualPlayer/B.log) · [双端帧核验](Evidence/T05/final-playmode.json) |
| START-02 | 通过 | [真实激活丢包](Evidence/T03/server-start-reconciliation.log) · [中止竞态](Evidence/T05/final-dotnet-tests.log) |
| BATTLE-01 | 通过 | [调度和输入窗口](Evidence/T05/final-dotnet-tests.log) · [实际采用帧](Evidence/T05/final-playmode.json) |
| SESSION-01 | 通过 | [Battle 收包与撤销](Evidence/T04/server-revoke-race.log) · [新旧输入核验](Evidence/T04/recovery-session-pickup-playmode.json) |
| RECOVER-01 | 通过 | [回房、手动重连和单次退场](Evidence/T05/final-playmode.json) |
| RECOVER-02 | 通过 | [RPC 与快照的两种顺序](Evidence/T05/final-playmode.json) |
| RECOVER-03 | 通过 | [恢复槽、长按 E 与满值保留](Evidence/T04/recovery-session-pickup-playmode.json) |
| RECOVER-04 | 通过 | [在线快照故障](Evidence/T04/recovery-online-playmode.json) · [实际结算抢先](Evidence/T05/settlement-win-final.json) |
| RECOVER-05 | 通过 | [预览弹回滚、复用和音效去重](Evidence/T05/final-playmode.json) |
| SETTLE-01 | 通过 | [丢回执、并行、冲突和清理](Evidence/T05/server-final-qa.log) · [10／2／5 金币](Evidence/T05/mongodb-final.log) |
| SETTLE-02 | 通过 | [事务回滚与不明提交](Evidence/T05/server-final-qa.log) · [离房和离线奖励](Evidence/T05/settlement-draw-final.json) |
| SETTLE-03 | 通过 | [原房重开与旧消息隔离](Evidence/T05/settlement-win-final.json) · [房间重开、准备和关页约束](Evidence/T05/settlement-draw-final.json) |
| REPLAY-01 | 通过 | [发布端 9091 条](Evidence/T05/replay/release-compare.log) · [边界及独立检查点](Evidence/T05/replay/compare.log) |
| REPLAY-02 | 通过 | [四个检查点双向恢复](Evidence/T05/replay/compare.log) · [比较器负例](Evidence/T05/replay/comparator-negatives.log) |
