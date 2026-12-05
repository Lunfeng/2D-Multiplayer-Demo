# Unity 客户端代码详细设计

**详细设计 · 2026-12-04**

客户端沿用 Unity 2022.3 LTS、uGUI、Input System、Fantasy.Unity 和共享 `Battle.Core`。启动场景保持客户端常驻组件，场景和 Prefab 通过 Inspector 序列化引用绑定。房间和结算以 Gate 数据为准，战斗用 Battle 的确认输入驱动共享模拟。通用类型、协议及已采纳的设计决策见主设计。 [v1.0 框架](<Unity 2D 联机对战框架（v1.0 已确认）.md>) · [需求说明书](<Unity 2D 联机对战需求说明书.md>) · [系统设计](<Unity 2D 联机对战系统设计.md>) · [代码详细设计](<Unity 2D 联机对战代码详细设计（评审稿）.md>)

## 1. 场景、程序集与状态归属

| 程序集 | 依赖 | 职责 |
| --- | --- | --- |
| `Battle.Core` | 标准库 | 共享的 `FrameInput`、`FrameCommands`、`ConfirmedFrame`、`BattleState`、`BattleSnapshot`、`BattleSimulation`、`BattleStateCodec`。 |
| `Game.Network` | UnityEngine、Fantasy.Unity、`Battle.Core` | `GameConnection`、Outer 生成协议和 Handler。将 RPC 和推送转换为客户端 DTO，并标识来源连接。 |
| `Game.Client` | `Game.Network`、`Battle.Core`、Unity、uGUI、Input System | `AppBootstrap`、页面和场景流程、房间投影、`BattleConnection`、`BattleFrameRunner`、输入与表现。 |
| `Game.MapAuthoring.Editor` | `Battle.Core`、UnityEditor | 导出地图数据。客户端运行时按快照中的配置键查本地战斗配置和场景。 |

- `Boot.unity` 是启动且持续加载的场景，挂载 `AppBootstrap`、常驻 `GameConnection`、`AppFlowController`、`BattleConnection`、uGUI 页面和一个 `EventSystem`。用 Inspector 校验必需引用。场景进入后启用组件和订阅，然后显示登录页。游戏退出时先停止采样和收包分发，再关闭 Session，释放 Fantasy 场景与订阅。
- 地图场景通过 `LoadSceneAsync` 的 Additive 模式加载，保有自己的相机、地图和 `BattleSceneView`。加载成功并通过当前操作令牌检查后，绑定视图、渲染已确认状态、打开输入。退出时反向解除绑定并卸载地图。场景加载器同一时刻仅执行一个地图加载或卸载操作。过期的加载完成后卸载该场景实例，禁止它切页或接管输入。
- 组件通过场景和 Prefab 引用相互访问。`BattleConnection` 按局创建普通 C# 的 `BattleFrameRunner`，结束时释放。`GameConnection` 创建客户端 Fantasy Scene 后登记该 Scene 对应的收包入口，失败或关闭时移除。Handler 通过该入口验证来源 Session、复制数据并入队。`AppFlowController` 是唯一消费方，按顺序将战斗消息交给 `BattleConnection`，避免两个组件从同一队列取走彼此的消息。

| 状态 | 写入方和时机 | 读取方 |
| --- | --- | --- |
| Fantasy Session、连接代数、RPC 关联与入队顺序 | `GameConnection`。切换或失效时更新代数，主线程消费收包。 | `AppFlowController`、`BattleConnection` |
| 当前页、登录身份、余额、房间视图、待展示结算 | `AppFlowController` 在主线程处理用户动作和服务端消息。 | 登录、大厅、房间、结算 View |
| 当前战斗、进场操作、快照候选、确认帧缓存、场景操作令牌 | `BattleConnection` 在主线程按消息顺序和本帧时钟推进。 | 页面流程、地图加载器、帧执行器 |
| 核验态、预测态、已发送输入、120 帧历史 | `BattleFrameRunner` 在主线程按 30 Hz 逻辑帧更新，输入采样器只写设备状态及按下锁存。 | `BattleSceneView`、HUD |
| 角色、子弹、道具的视觉对象和音效消重 | `BattleSceneView` 仅在地图有效期间拥有，按主线程渲染更新。 | uGUI 与 Unity 渲染 |

网络回调返回前，将供客户端异步或跨场景处理的字段复制为业务值。生成协议对象、可变列表和池化缓冲只在网络层的当前处理期间使用。当前 Fantasy.Unity 的单向推送继承 `Message<T>`，重写 `Run(Session, T)`。每次消费 Unity 主循环先分发已收到的服务端消息，再提交页面与加载结果，随后生成输入、推进预测，最后刷新表现。 [Fantasy.Unity Handler 定义](Fantasy.Packages/Fantasy.Unity/Runtime/Core/Network/Message/Dispatcher/Interface/IMessageHandler.cs#L32)

## 2. 客户端数据与关键接口

沿用主设计的 `RoomView`、`SettlementView` 和 `SnapshotPurpose` 字段。`RoomView` 的接收顺序用 `RoomId + Revision` 校验。客户端新增的连接代数和场景令牌均为进程内关联值，生命周期跟随连接或加载操作。

```csharp
using Game.Battle.Core;

namespace Game.Client
{
    public enum ClientPage : byte { Login, Lobby, Room, LoadingBattle, Battle, Settlement }
    public enum BattleClientPhase : byte { Idle, AwaitingAdmission, Loading, Running, Recovering, AwaitingSettlement, SyncFailed }

    public readonly struct BattleOperation
    {
        public readonly ulong ConnectionGeneration;
        public readonly long MatchId;
        public readonly SnapshotPurpose Purpose;
        public readonly ulong RequestId;

        public BattleOperation(ulong generation, long matchId, SnapshotPurpose purpose, ulong requestId)
            => (ConnectionGeneration, MatchId, Purpose, RequestId)
                = (generation, matchId, purpose, requestId);
    }

    public readonly struct SentFrameInput
    {
        public readonly int TargetFrame;
        public readonly uint Sequence;
        public readonly FrameInput Input;

        public SentFrameInput(int targetFrame, uint sequence, FrameInput input)
            => (TargetFrame, Sequence, Input) = (targetFrame, sequence, input);
    }

    public readonly struct BattleHudState
    {
        public readonly int VerifiedFrame, RemainingFrames, RespawnFrames;
        public readonly BattlePhase Phase;
        public readonly ushort UpperScore, LowerScore, LocalHealth;
        public readonly PickupKind HeldPickup;

        public BattleHudState(int verifiedFrame, int remainingFrames, int respawnFrames,
            BattlePhase phase, ushort upperScore, ushort lowerScore, ushort localHealth,
            PickupKind heldPickup)
        {
            (VerifiedFrame, RemainingFrames, RespawnFrames) = (verifiedFrame, remainingFrames, respawnFrames);
            (Phase, UpperScore, LowerScore, LocalHealth) = (phase, upperScore, lowerScore, localHealth);
            HeldPickup = heldPickup;
        }
    }
}
```

```text
// Game.Network。沿用主设计第 4.2 节的操作名和协议字段。
ulong GameConnection.Generation { get; }
bool GameConnection.TryDequeue(out ClientNetEvent networkEvent)
bool GameConnection.TrySendBattleInput(long matchId, int targetFrame, uint sequence, in FrameInput input)
void GameConnection.InvalidateSession()

// 页面流程持有当前投影及房间身份
ClientPage AppFlowController.Page { get; }
void AppFlowController.ApplyNetworkEvent(in ClientNetEvent networkEvent)
void AppFlowController.RequestStartMatch()
void AppFlowController.RequestLeaveRoom(bool quitAfterLeaving)
void AppFlowController.RequestCloseSettlement()
void BattleSceneLoader.BeginLoad(string sceneKey, ulong loadToken)
void BattleSceneLoader.CancelOrUnload(ulong loadToken)

// Game.Client。Battle 收包入口接收网络层已核对的连接代数。
void BattleConnection.SetRoomContext(RoomView room, long playerId, bool requiresManualReconnect)
void BattleConnection.BeginReconnect(long matchId, ulong requestId)
void BattleConnection.OnSnapshot(ulong generation, BattleSnapshot snapshot)
void BattleConnection.OnConfirmedFrame(ulong generation, in ConfirmedFrame frame)
void BattleConnection.OnReconnectResponse(ulong generation, long matchId, ulong requestId, uint errorCode)
void BattleConnection.OnBattleSceneLoaded(ulong loadToken, BattleSceneView view)
void BattleConnection.OnMatchFinished(SettlementView result)
void BattleConnection.Tick(long nowTicks)
void BattleConnection.EndMatch(long matchId)

// BattleFrameRunner。其余签名沿用主设计第 4.1 节。
bool BattleFrameRunner.TryApplySnapshot(BattleSnapshot snapshot, out SnapshotError error)
ConfirmResult BattleFrameRunner.TryConfirm(in ConfirmedFrame frame)
void BattleFrameRunner.RecordSentInput(in SentFrameInput input)
void BattleFrameRunner.AdvancePrediction(int targetFrame)
BattleHudState BattleFrameRunner.GetHudState()

void BattleInputSampler.SetGameplayEnabled(bool enabled)
FrameInput BattleInputSampler.PeekInput()
void BattleInputSampler.ConsumePresses()
void BattleInputSampler.Clear()
```

`ClientNetEvent` 携带 `Generation`、消息种类及已复制的 DTO。`BattleHudState` 为只读投影，包含确认帧号、阶段、剩余帧数、双方积分、本地生命与复活倒计时、`HeldPickup`。`LoadToken` 单调增长，每次开始、结束或取消地图加载时更新。`GameConnection` 的普通 RPC 使用现有 Outer 协议，回复按发送前捕获的连接代数与操作 `RequestId` 交付。网络发送结果仅说明当前连接是否接手本次发送，是否采用输入以确认帧为准。

## 3. 页面状态与房间操作

| 页面与操作 | 进入或退出条件 |
| --- | --- |
| 登录 | 建立 KCP 会话后调用 `Login`。成功按 `EntryPage` 和返回的 DTO 进入大厅、房间或结算。断线或顶号使连接代数失效，关闭战斗输入并清除旧操作，回登录页并区分提示。 |
| 大厅 | 展示 Gate 下发的余额。建房或按房间号加入成功后附着到响应里的 `RoomId`。房满显示 `RoomFull`。返回登录使旧 Session 失效。 |
| 等待房间 | 展示房间号和六座。普通玩家已入座且清掉自己的待结算后可准备。房主完成待结算且满足当前房间开局条件时可提交 `StartMatch`，携带本地最新 `Revision`。 |
| 开局房间 | `StartStatus.Pending` 或最新视图进入 `Starting` 时显示开局中。超时以原 `RequestId` 重试，使用原请求参数。Gate 给出确定失败或更新视图恢复等待时，清除本次开局候选。 |
| 重连房间 | 重登得到进行中或开局中的原房间视图时，显示「离开」和「重连对局」。再次登录收到待结算则直接显示结算。 |
| 战斗加载与战斗 | 第 4 节的进场条件齐备后开始加载，完成绑图和应用状态后显示战斗。战斗内部的准备、对战、结束阶段由 `BattleState.Phase` 驱动。 |
| 结算 | 接受当前房间及对局的 `MatchFinished`，或登录响应明确带回结算。展示 Gate 返回的结果和余额。关闭结算通过 `CloseSettlement` 得到最新房间视图后回房。 |

- 同房间的新 `Revision` 覆盖旧投影。只有当前动作对应的登录、创建或进入响应可以安装新的房间归属。换房、退房、换连接时清理该房间的等待操作和快照候选。迟到响应可以结束自己所属的等待状态，只有当前业务键的结果可以改页。
- 房间页根据投影计算按钮是否可用，Gate 对请求做最终校验。`StaleRoomRevision` 使用服务端已有房间推送刷新。工作中的操作保存原 `RequestId` 和提交参数，其重试沿用原值。用户基于更新后的视图再次提交才分配新请求 ID。
- 退房携带当前 `RoomId`、`MatchId` 和 `JoinOrder`。重连房间页成功退房后回大厅。战斗内点击退出后立即冻结本地输入并等待 Gate 的退出确认，收到确认后关闭游戏。超时保留退房请求以供同 ID 重试。实际连接中断进入登录页，重登时按 Gate 的当前结果恢复。
- 仍在房的成员在结算期保有座位。结算写入后，房间可恢复加入。按已采纳的规则，普通成员关闭自己的结算后才能准备，房主关闭自己的结算后才能再开局。多次收到同一结算只保留一份，已成功关闭的结果不再打开。

## 4. 开局、重连与场景交接

首次开局用当前连接、房间的活动 `MatchId` 以及 `Start` 快照确认进场。房主的 `StartMatch` 响应和 `RoomStateChanged` 可先提供 `MatchId`，普通成员从房间视图获得。若 `Start` 快照先到，当前仍在原房间并具备自动进场资格时暂存一个候选，等房间视图确认对应的 `MatchId` 和本地座位再消费。该候选沿用战斗缓存上限。成功登录到正在开局或对战的房间后，当前连接进入手动重连路径。已经退房、结束或被取代的连接和对局标识会淘汰早到候选。

```mermaid
sequenceDiagram
    participant G as Gate
    participant N as GameConnection
    participant B as BattleConnection
    participant V as BattleSceneView
    par 房间确认
        G-->>N: RoomStateChanged 含活动 MatchId
        N->>B: 更新本局进场资格
    and 开局快照
        G-->>N: B2C_BattleSnapshot 第 0 帧
        N->>B: 应用当前连接的快照候选
    end
    B->>V: 加载地图，记录加载令牌
    G-->>N: B2C_BattleFrame 从第 1 帧起
    N->>B: 按帧号缓存
    V-->>B: 场景加载完成
    B->>B: 核验令牌并连续确认缓存帧
    B->>V: 渲染核验态并启用战斗动作
```

手动重连以 `(Generation, MatchId, Resume, RequestId)` 查找同一次操作。进入重连等待后即接收该局的确认帧。快照用 `BattleStateCodec.TryRestore` 验证版本、帧号、哈希及本地座位。`ReconnectBattle` 成功表示 Gate 已安装输入路由。两项齐备才能加载地图，并在地图准备好后从快照下一帧接续。`MatchFinished`、离房或连接失效会使操作和加载令牌失效，对应的晚到回调仅执行清理。

```mermaid
sequenceDiagram
    participant U as 房间页
    participant B as BattleConnection
    participant G as Gate
    participant V as 地图加载器
    U->>B: 点击重连，记录 MatchId 和 RequestId
    B->>G: ReconnectBattle
    par 快照
        G-->>B: Resume 快照，完成帧 N
    and 路由已安装
        G-->>B: ReconnectBattle 成功
    end
    B->>V: 加载地图
    G-->>B: 缓存 N+1 及后续确认帧
    alt 加载期间收到结算或退房
        B->>B: 取消进场，转结算或大厅
        V-->>B: 晚到的加载结果只卸载
    else 场景加载完成
        V-->>B: 当前加载令牌有效
        B->>B: 应用快照并从 N+1 继续
        B->>U: 进入战斗
    end
```

## 5. 输入、确认与预测

### 5.1 输入采样

| Input System 动作 | 绑定和输出 |
| --- | --- |
| `Move` | WASD，生成两个 `-1..1` 的离散移动轴。斜向归一化由共享模拟处理。 |
| `Aim` | 鼠标屏幕坐标经地图相机转为世界平面坐标。从本地预测角色脚底指向该点，量化为 `-32767..32767` 两轴。零向量由模拟沿用角色朝向。 |
| `Fire` | 鼠标左键。分别记录按下与按住，按住时的开火频率由模拟冷却决定。 |
| `UsePickup` | E 键 Button。只锁存按下动作，长按只产生一次 `UsePickupPressed`。 |

输入采样器在设备事件到来时保存移动、瞄准、按住值及按下锁存，按下锁存消费一次。主线程每次逻辑采样以最新服务端帧为时钟基准估算当前帧 `F`，目标帧固定为 `F+3`。第一个时钟基准来自快照，后续以更高的服务端帧号和接收时的单调时间更新。重连或恢复重新锚定，正常运行时新目标帧必须高于上一份新输入。已有该目标帧的发送记录时沿用原序号和内容。只有连接接手一条新输入时才消费锁存。若帧估计跳过一个目标帧，服务端对缺失输入按无操作选帧。

普通登录、房间、结算、地图加载和暂停同步时关闭战斗动作。进入准备或死亡时清除当时尚未采样的按下事件。共享模拟仍根据目标帧的权威角色状态决定是否应用输入。已发送输入保持原内容，换连接或离开该局时清空。场景采样器用 `OnEnable` / `OnDisable` 对称管理 Action Map 和回调。uGUI 输入模块继续处理页面操作。

### 5.2 确认态与预测态

1. `BattleConnection` 按帧号缓存当前对局的 `ConfirmedFrame`。帧执行器从最新已核验帧取下一连续帧，用 `BattleSimulation.Step` 在候选状态计算，并和服务端 `StateHash` 比较。匹配后提交核验态和有序事件。旧帧和相同的重复帧直接丢弃。有缺口时等待，后续帧留在缓存。
2. `BattleFrameRunner` 持有彼此独立的核验态和预测态，以及最近 120 帧的状态、帧命令和本地原发送输入。预测最多超前核验态 30 帧。本地使用同目标帧的已发送输入。远端移动和瞄准最多延续最后一份确认输入 3 帧，预测远端开火与用道具均取无操作。退场指令由确认帧提供。
3. 已预测帧的命令与确认不同、出现退场，或同帧预测状态与核验态不一致时，从最新核验态重新执行后续预测帧。确认分支仍哈希不一致时进入快照恢复。客户端每个 Unity 更新周期处理有限数量的缓存帧，余下的按顺序继续处理。计时、比分和胜负由逻辑帧及 Gate 结果推进。
4. 核验态到达 `Finished` 时关闭战斗输入并等待 `MatchFinished`。收到当前局的正式结算时直接显示，即使地图加载或确认帧还在处理。胜负和金币显示用 Gate 结果。

### 5.3 在线快照恢复

核验分支重算不符、对局中连续 1 秒未提交新确认帧，或待确认缓存超过 120 帧时，进入 `Recovering`。停止确认和预测推进，保留最后一次核验态供 HUD 展示。仅保留一个当前恢复请求，按 `(Generation, MatchId, Resync, RequestId)` 匹配 `GetBattleSnapshot` 和推送。以通过完整校验的推送作为恢复依据。成功 RPC 表示快照已提交下发。RPC 先超时但同一次快照仍到达时，可按其有效性恢复。

- 快照完成帧 `N` 至少等于最后核验帧。替换状态后清除不晚于 `N` 的缓存和预测事件，从 `N+1` 连续处理。留存当前会话仍有效的原目标帧输入，清空过时的远端输入延续基准。快照恢复后首次连续确认仍哈希不符时，进入 `SyncFailed`，记录 `MatchId`、帧号、配置版本及双方哈希。结算和退房仍由当前会话处理。
- 加载与恢复共用 120 帧待确认上限。超出后清理缓冲，并记录最高被丢弃帧。恢复使用的快照至少覆盖这个水位。地图加载期间发生溢出时，已有有效快照可供加载配置。具备路由资格后可请求新快照，`LastVerifiedFrame` 取已核验的进场快照帧。补到可接续的快照才进入战斗。等待快照或请求超时时，当前页可用同一请求 ID 和原参数重试。换连接、换局或收到终止结果会淘汰旧请求。
- `TryRestore` 失败按错误类别处理。配置版本不兼容时显示需要更新客户端，停止该次加载或恢复。无效编码、封套帧号不符或哈希错误保留最后一份有效状态，提示同步失败并记录诊断。用户可退房。尚在等待进场的候选遇到错误时留在房间页，仍能接收结算。

## 6. HUD 与表现

| 数据或对象 | 表现来源及生命周期 |
| --- | --- |
| 本地角色位置、朝向及预览弹 | 读取整局预测中的本地结果。回滚后用短插值修正角色画面。预览弹用 `(MatchId, Seat, FireFrame)` 关联。确认后复用，同键只播放一次开火音效，回滚取消时移除预览。 |
| 远端角色及正式子弹 | 角色按相邻确认态插值，用座位标识角色、用对象 ID 标识正式子弹。死亡、复活及退场由核验态驱动。显示对象在地图绑定时从当前核验状态重建，离场时统一释放。 |
| 场上道具、HUD 道具槽与使用效果 | 场上道具按 `PickupState.Id` 显示。道具槽读取本地座位的 `HeldPickup`，显示图标和 E 提示。拾取、使用和命中表现来自核验事件，同帧用掉旧道具再捡新的，HUD 直接显示该帧末所持道具。 |
| 双方比分、本地生命、计时 | 从 `BattleHudState` 刷新。计时由正式逻辑帧与阶段推导。回滚或快照接续后以最新核验状态刷新。 |
| 结算结果与余额 | 由 Gate 响应或推送更新。结束模拟与正式结算之间显示等待结果。 |

地图视图的脚底锚点与共享状态坐标对应。uGUI 页面在显示时绑定本页事件，隐藏时解绑，避免场景加载和返回房间后重复调用。首次绑定和快照恢复后按当前核验态重建可见对象，加载和恢复期间已经确认的历史帧只更新世界状态。视图从绑定时的核验帧之后开始播放事件。输入与相机引用在地图卸载前解绑。

## 7. 文件清单

沿用现有 Unity 工程 `D:/Documents/Unity Projects/2D Multiplayer Demo/Client/2D Multiplayer Demo`。下表路径相对于项目根目录 `D:/Documents/Unity Projects/2D Multiplayer Demo`。Unity 工程内的 `Assets/Game/Client` 使用同一个 `Game.Client.asmdef`。

| 路径 | 主要文件 |
| --- | --- |
| `Client/2D Multiplayer Demo/Assets/Game/Network/` | `Game.Network.asmdef`、`GameConnection.cs`、`ClientNetEvent.cs`、`OuterMessageMapper.cs`、`Handlers/`、`Generated/`。 |
| `Client/2D Multiplayer Demo/Assets/Game/Client/App/` | `AppBootstrap.cs`、`AppFlowController.cs`、`ClientPage.cs`、`RoomViewState.cs`、`BattleSceneLoader.cs`。 |
| `Client/2D Multiplayer Demo/Assets/Game/Client/Battle/` | `BattleConnection.cs`、`BattleOperation.cs`、`BattleFrameRunner.cs`、`BattleInputSampler.cs`、`BattleHudState.cs`。 |
| `Client/2D Multiplayer Demo/Assets/Game/Client/Presentation/` | `LoginView.cs`、`LobbyView.cs`、`RoomViewBehaviour.cs`、`SettlementViewBehaviour.cs`、`BattleHudView.cs`、`BattleSceneView.cs`。 |
| `Client/2D Multiplayer Demo/Assets/Game/Scenes/` | `Boot.unity` 与按地图配置关联的战斗场景。常驻 uGUI 与 `EventSystem` 在 `Boot.unity`。地图场景提供相机、视图挂点和场景表现。 |
| `Client/2D Multiplayer Demo/Assets/Game/Input/` | `Gameplay.inputactions`，包含移动、瞄准、开火、使用道具。 |
| `Client/2D Multiplayer Demo/Assets/Game/Tests/` | Edit Mode 验收状态转换、采样和帧执行器，Play Mode 验收场景加载与 HUD。双端重放共用主设计的 `Tests/Replay` 数据。 |

## 8. 验收用例

| 用例 | 操作与通过条件 |
| --- | --- |
| 两端首次开局 | 两名玩家各进一队。分别让房间推送和第 0 帧快照先到。每端只加载一次地图，渲染核验态，从第 1 帧连续处理确认帧。普通队员仅凭房间推送与快照就可进入。 |
| 开局超时 | 房主的开局 RPC 超时。以同一 `RequestId` 和原参数重试，房间继续显示开局中。若 Gate 确认启动，原快照能接续。若 Gate 确认中止，房间回到等待状态。 |
| 重登与手动重连 | 两人战斗中断开一人。重登先回房间，只有点击「重连对局」后才发恢复请求。让快照及 RPC 分别先到，齐备时只加载一次，从 `N+1` 开始核验。 |
| 加载与退场竞争 | 在地图加载中发放结算或确认离房，分别转结算或大厅。让旧加载回调最后执行，场景被卸载且旧回调无法启用输入。 |
| 顶号与迟到响应 | 用第二连接登录同账号。第一连接回登录页，旧快照、房间推送和 RPC 无法改变当前连接视图。 |
| 输入锁存与重发 | 两个采样时刻之间按一下 E，下一份新输入携带一次 `UsePickupPressed`。长按持续多帧只发一次按下，目标帧始终为 `F+3`，同帧重发值和序号相同。 |
| 单槽道具与预测纠正 | 道具使用输入被改为无操作时，HUD 以核验态保留道具。验证同帧先用后捡、满值保留、重连后的道具槽一致，确认和预测修正期间正式效果只出现一次。 |
| 快照恢复 | 注入确认帧缺口、1 秒停滞、缓存溢出、错误哈希和版本不匹配。恢复成功从快照下一帧继续。快照必须覆盖被丢弃区间，连续确认再次哈希不符时记录诊断。 |
| 结算与下一局 | 结算写入后新成员可加入，上一局尚未关闭结算的成员不能准备或开局。逐人关闭后回原房间、保留座位并正常开下一局。旧结算推送无法重新打开结算页。 |

## 9. 已同步的文档约定

| 涉及条款 | 已同步的约定 |
| --- | --- |
| 需求说明书第 3 节与 v1.0 第 5 节 | 脚底碰撞统一使用圆形。 |
| 需求说明书第 3、4 节与系统设计第 2、3、6 节 | E 键及道具边界按已采纳的规则执行。结算写入后恢复入房，留在房间的玩家关闭自己的结算后才能准备或开局。 |
| v1.0 第 3 节与主设计第 4.2 节 | `LeaveRoom` 使用 `RoomId`、`MatchId`、`JoinOrder` 和 `RequestId`。 |
| 主设计第 4.1 节与本设计第 2 节 | `Game.Network` 验证 `Session` 来源。客户端收包入口使用 `Generation` 和复制后的数据。 |
