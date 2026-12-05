# Unity 2D 联机对战代码详细设计

**详细设计 · 第 8 节已采纳 · 2026-12-04**

以已确认的 v1.0 为技术基线。本文给出工程依赖、核心 C# 声明、协议字段及开局、重连、结算的调用约定。第 8 节记录已采纳的设计决策。 [v1.0 已确认框架](<Unity 2D 联机对战框架（v1.0 已确认）.md>) · [需求说明书](<Unity 2D 联机对战需求说明书.md>) · [系统设计](<Unity 2D 联机对战系统设计.md>) · [Unity 客户端代码详细设计](<Unity 客户端代码详细设计.md>) · [Fantasy Gate 与结算详细设计](<Fantasy Gate 与结算详细设计.md>)

项目根目录为 `D:/Documents/Unity Projects/2D Multiplayer Demo`。现有 Unity 工程为 `D:/Documents/Unity Projects/2D Multiplayer Demo/Client/2D Multiplayer Demo`。下文的 `Server/`、`Protocol/`、`Shared/` 和 `Tests/` 相对于项目根目录。 [开发清单](TASKS.md)

## 1. 工程依赖与写入边界

| 工程或程序集 | 编译依赖 | 职责 |
| --- | --- | --- |
| `Battle.Core` | 标准库，服务端目标 `netstandard2.1` | 数值、地图和规则数据、单步模拟、帧末编码与哈希。用本地 Unity 包的 `Runtime/` 作为唯一源码目录，服务端 `ProjectReference` 编译同一份代码。 |
| `Server.Main` | `Server.Entity`、`Server.Hotfix`、Fantasy.Net | 进程启动和注册程序集。`Fantasy.config` 在同进程配置两个 `MultiThread` Root，Gate 挂 KCP，Battle 创建 SubScene。 |
| `Server.Entity` | `Battle.Core`、Fantasy.Net | Gate/Battle 的 Entity、Component、生成的 Outer/Inner 协议。 |
| `Server.Hotfix` | `Server.Entity`、`Battle.Core`、Fantasy.Net | 两个 Root 的 Handler 和 System 靠目录及命名空间区分。跨 Root 使用 Address 消息和 RPC。 |
| Unity `Game.Network` | Fantasy.Unity、`Battle.Core` | 持有常驻 Fantasy Scene 和 KCP Session，导入 Outer 生成代码，收包时转换为独立的 C# 数据。 |
| Unity `Game.Client` | `Game.Network`、`Battle.Core`、Unity 输入和 UI | 页面流转、跨场景收包缓冲、输入采样、确认与预测、表现。`App/`、`Battle/`、`Presentation/` 先用目录隔离。 |
| Unity `Game.MapAuthoring.Editor` | `Battle.Core`、UnityEditor | 导出六个出生点、边界和有稳定 ID 的道具点，生成双方加载的版本化配置产物。 |

`Protocol/` 保存 `.proto`、`RouteType.Config` 和导出器的 opcode 缓存。导出器分别生成双方需要的代码。客户端和服务端锁定相同的 Fantasy 版本。本机参考源码的版本为 `2026.1.2005`，其 Unity 接入文档要求 `2022.3.62 LTS` 或以上。 [Fantasy Unity 接入文档](Docs/00-GettingStarted/02-QuickStart-Unity.md)

| 状态 | 唯一写入方 | 修改时机 |
| --- | --- | --- |
| `Room`、成员座位、房主、准备和结算页状态 | Gate Root `RoomComponentSystem` | Gate 场景线程内一次同步提交，提交后 `Revision` 加一并推送完整房间视图。 |
| 当前 `SessionBinding`、输入路由、`MatchId → BattleAddress` | Gate Root 对应 System | Gate 场景线程。跨 RPC 或数据库 `await` 后核对当前会话版本、房间或对局操作，再提交回包造成的更改。 |
| `MatchId → SubScene`、开局状态、调度游标 | Battle Root `BattleRegistryComponentSystem` | Battle 场景线程。创建前先保留 `MatchId` 条目，避免两个异步调用同时创建。 |
| 权威 `BattleState`、每座位输入、接收名单和会话版本 | 该局 `BattleMatchComponentSystem` | 沿用 Battle Root 线程。绑定变更在两帧之间处理。取输入、`Step`、计算哈希和提交下发在同一次同步推进中完成。 |
| Unity 确认状态、预测状态、缓冲和表现对象 | `BattleFrameRunner`、`BattleConnection`、各 View | 常驻对象持有连接和战斗缓冲，统一在 Unity 主线程消费。确认态与预测态各自持有状态实例，View 读取结果和事件。 |
| 账号、金币余额、结果及奖励流水 | Gate `SettlementService` 和 MongoDB | 数据库事务提交后再发布余额及结算页。 |

两个 Root 即使同进程也通过地址交接。Battle Root 用单调时钟累计 `elapsedTicks × 30`，按 `Stopwatch.Frequency` 换算应完成帧数。单次唤醒每局最多补 4 帧，保留积压。SubScene 初始化时共享父场景的定时器与线程上下文。 [SubScene 初始化](Fantasy.Packages/Fantasy.Net/Runtime/Core/Scene/SubScene.cs#L43) · [Root 的 MultiThread 分支](Fantasy.Packages/Fantasy.Net/Runtime/Core/Scene/Scene.cs#L835)

## 2. 标识、房间和会话模型

`PlayerId`、`RoomId`、`MatchId` 为非零正 `long`，`0` 表示缺省。`MatchId` 由 Gate 分配，持久化结算需要分配器跨重启保持唯一。`RoomNo` 为房间开放期间唯一的公开正整数。运行时 `Address` 按 Fantasy API 存为 `long`，`0` 表示未绑定。`SessionVersion` 是 Gate 进程内严格递增的非零 `ulong`，每次登录换绑分配新版本。座位号 `0..5`，`0..2` 属上排，`3..5` 属下排，`-1` 表示尚未入座。

```csharp
using System.Collections.Generic;
using Fantasy.Network;
using FantasyEntity = Fantasy.Entitas.Entity;

namespace Game.Server.Entity
{
    public enum RoomPhase : byte { Waiting = 1, Starting = 2, InMatch = 3 }

    public sealed class RoomMember
    {
        public long PlayerId;
        public string AccountName = string.Empty;
        public int Seat = -1;
        public bool Ready;
        public uint JoinOrder;
        public long PendingSettlementMatchId;
    }

    public sealed class Room : FantasyEntity
    {
        public long RoomId;
        public int RoomNo;
        public long HostPlayerId;
        public RoomPhase Phase = RoomPhase.Waiting;
        public ulong Revision;
        public long ActiveMatchId;
        public readonly long[] SeatOwners = new long[6];
        public readonly Dictionary<long, RoomMember> Members = new();
        public uint NextJoinOrder = 1;
    }

    public sealed class SessionBinding
    {
        public long PlayerId;
        public Session CurrentSession = null!;
        public ulong SessionVersion;
        public long RoutedMatchId;
        public long RoutedInputAddress;
    }

    public sealed class BattleInputBinding : FantasyEntity
    {
        public long MatchId;
        public long PlayerId;
        public byte Seat;
        public ulong SessionVersion;
        public long GateSessionAddress;
        public bool IsActive;
        public int SendFromFrame;
    }
}
```

| 数据 | 约束与用途 | 生命周期 |
| --- | --- | --- |
| `Room.SeatOwners` / `RoomMember.Seat` | 空槽为 `0`，每次选座或退房在同一次提交中更新两侧。房主在成员表中。房主退房按座位环查找，剩余者均未入座时按 `JoinOrder`。每次加入分配新的 `JoinOrder`，退房请求用它识别本次成员身份。 | Gate 内存，投影到房间视图。 |
| `Room.Revision` / `ActiveMatchId` | 创建后发布首份视图，后续每次可见修改递增。`Waiting` 时 `ActiveMatchId = 0`，开局先写 `Starting` 与新 `MatchId`。 | Gate 内存。客户端按 `RoomId` 和 `Revision` 接受新视图。 |
| `PendingSettlementMatchId` | `0` 表示已处理或没有待展示结算。关闭请求按 `RoomId + MatchId` 检查，重试只确认原结果。 | Gate 房间成员内存。结算金额从持久结果读取。 |
| `SessionBinding` | Gate 维护 `PlayerId → 当前 Session/版本` 和 Session 侧关联。先提交新版本，再关闭旧连接。旧回调按其版本清理旧绑定。 | Gate 内存。 |
| `BattleInputBinding` | 实体的 Fantasy `Address` 是输入目标。`GateSessionAddress` 是网络下发目标。`IsActive` 受对局与当前版本控制。`SendFromFrame = 0` 表示尚未开始广播确认帧，其余值为允许下发的第一帧。 | Battle SubScene 内存，随本局会话换绑或关闭释放。 |

Gate 的活动对局登记保存 `RoomId`、`MatchId`、冻结参赛表、创建请求、启动进度、`BattleAddress` 和待确认的退场/撤销。登记可在房间关闭后继续存在，供投递退场和接收结算。Battle 每个冻结座位保留已接受的最高会话版本和已撤销版本，撤销精确匹配版本。记录在 `BattleMatchComponent`，输入实体销毁后仍能拒绝该版本重新绑入。所有上述房间、会话、输入路由数据都在模拟哈希和战斗快照之外。

## 3. 共享模拟模型

### 3.1 C# 数据声明

```csharp
using System;
using System.Collections.Generic;

namespace Game.Battle.Core
{
    public enum BattlePhase : byte { Prepare = 1, Playing = 2, Finished = 3 }
    public enum Team : byte { Upper = 1, Lower = 2 }
    public enum BattleOutcome : byte { Pending = 0, Upper = 1, Lower = 2, Draw = 3 }
    public enum PickupKind : byte { None = 0, Score = 1, Health = 2 }
    public enum SnapshotPurpose : byte { Start = 1, Resume = 2, Resync = 3 }

    [Flags]
    public enum FireButtons : byte { None = 0, Pressed = 1, Held = 2 }

    public readonly struct FixVec2
    {
        public readonly long XRaw;
        public readonly long YRaw;
        public FixVec2(long xRaw, long yRaw) => (XRaw, YRaw) = (xRaw, yRaw);
    }

    public readonly struct BattleConfigKey
    {
        public readonly uint SimulationVersion, MapId, MapVersion, RulesVersion;
        public BattleConfigKey(uint sim, uint map, uint mapVersion, uint rules)
            => (SimulationVersion, MapId, MapVersion, RulesVersion) = (sim, map, mapVersion, rules);
    }

    public readonly struct FrameInput
    {
        public readonly sbyte MoveX, MoveY;
        public readonly short AimX, AimY;
        public readonly FireButtons Fire;
        public readonly bool UsePickupPressed;

        public FrameInput(sbyte moveX, sbyte moveY, short aimX, short aimY,
            FireButtons fire, bool usePickupPressed)
            => (MoveX, MoveY, AimX, AimY, Fire, UsePickupPressed)
            = (moveX, moveY, aimX, aimY, fire, usePickupPressed);
    }

    public readonly struct FrameInputs
    {
        public readonly FrameInput Seat0, Seat1, Seat2, Seat3, Seat4, Seat5;

        public FrameInputs(FrameInput seat0, FrameInput seat1, FrameInput seat2,
            FrameInput seat3, FrameInput seat4, FrameInput seat5)
            => (Seat0, Seat1, Seat2, Seat3, Seat4, Seat5) = (seat0, seat1, seat2, seat3, seat4, seat5);
    }

    public readonly struct FrameCommands
    {
        public readonly int Frame;
        public readonly FrameInputs Inputs;
        public readonly byte RetiredThisFrameMask;

        public FrameCommands(int frame, FrameInputs inputs, byte retiredThisFrameMask)
            => (Frame, Inputs, RetiredThisFrameMask) = (frame, inputs, retiredThisFrameMask);
    }

    public readonly struct ConfirmedFrame
    {
        public readonly long MatchId;
        public readonly FrameCommands Commands;
        public readonly ulong StateHash;

        public ConfirmedFrame(long matchId, FrameCommands commands, ulong stateHash)
            => (MatchId, Commands, StateHash) = (matchId, commands, stateHash);
    }

    public struct PlayerState
    {
        public Team Team;
        public FixVec2 Position, Facing;
        public ushort Health;
        public int NextFireFrame, RespawnFrame;
        public PickupKind HeldPickup;
    }

    public struct BulletState
    {
        public uint Id;
        public byte ShooterSeat;
        public int SpawnFrame;
        public FixVec2 Origin, Position, Direction;
        public long DistanceRaw;
    }

    public struct PickupState
    {
        public uint Id, PointId;
        public PickupKind Kind;
        public FixVec2 Position;
    }

    public sealed class BattleState
    {
        public long MatchId { get; internal set; }
        public BattleConfigKey Config { get; internal set; }
        public int CompletedFrame { get; internal set; }
        public BattlePhase Phase { get; internal set; }
        public BattleOutcome Outcome { get; internal set; }
        public int LastPrepareFrame { get; internal set; }
        public int LastBattleFrame { get; internal set; }
        public ushort UpperScore { get; internal set; }
        public ushort LowerScore { get; internal set; }
        public uint RandomState { get; internal set; }
        public int NextPickupFrame { get; internal set; }
        public uint NextObjectId { get; internal set; }
        public byte RosterMask { get; internal set; }
        public byte RetiredMask { get; internal set; }

        internal readonly PlayerState[] PlayerSlots = new PlayerState[6];
        internal readonly List<BulletState> LiveBullets = new();
        internal readonly List<PickupState> LivePickups = new();
        internal BattleState() { }

        public PlayerState GetPlayer(int seat) => PlayerSlots[seat];
        public int BulletCount => LiveBullets.Count;
        public BulletState GetBullet(int index) => LiveBullets[index];
        public int PickupCount => LivePickups.Count;
        public PickupState GetPickup(int index) => LivePickups[index];
    }

    public sealed class BattleSnapshot
    {
        private readonly byte[] _stateBytes;

        public long MatchId { get; }
        public int CompletedFrame { get; }
        public ulong StateHash { get; }
        public SnapshotPurpose Purpose { get; }
        public ulong RequestId { get; }
        public byte LocalSeat { get; }
        public ReadOnlyMemory<byte> StateBytes => _stateBytes;

        public BattleSnapshot(long matchId, int completedFrame, ulong stateHash,
            SnapshotPurpose purpose, ulong requestId, byte localSeat, ReadOnlySpan<byte> stateBytes)
        {
            MatchId = matchId;
            CompletedFrame = completedFrame;
            StateHash = stateHash;
            Purpose = purpose;
            RequestId = requestId;
            LocalSeat = localSeat;
            _stateBytes = stateBytes.ToArray();
        }
    }
}
```

| 字段 | 单位及约束 | 哈希 / 快照 / 持久化 |
| --- | --- | --- |
| `BattleState.MatchId`、`Config` | 对局标识与四个正整数版本键，同一版本键在两端对应相同配置产物。 | 哈希与快照。`MatchId` 和版本键另存到结算结果。 |
| 帧号、阶段、结果、双方积分 | 帧号为已完成帧，初始 `0`，最后准备帧 `90`，最后战斗帧 `9090`。第 `91` 帧起计为战斗。比分 `0..300`，初始 `300:300`。结束后阶段为 `Finished`，胜负取整帧结束后的分数。 | 哈希与快照，最终帧、比分和结果另持久化。时间 UI 由帧号和阶段推导。 |
| 六座角色 | `RosterMask` 是冻结参加席位，`RetiredMask` 是累计退场席位。均只用低 6 位，退场是参赛位的子集。位置、朝向使用 Q32.32 原始 `long`。生命 `0..10`，`RespawnFrame = 0` 表示无复活计划。出生位置从地图和座位读取。 | 哈希与快照。账号身份仅在冻结参赛表中，结算持久化身份和座位。 |
| `PlayerState.HeldPickup` | 单个道具槽。`None` 表示空槽，初始为空。拾取仅写入类型，成功使用后清空。掉线、死亡及复活保留，主动退场时清空。场上 `PickupState.Kind` 只允许 `Score` 或 `Health`。 | 哈希与快照。道具槽随对局回收。 |
| 在飞子弹、场上道具 | 二者共享非零递增 `Id`。子弹速度与累计飞行距离分别以世界单位每秒和 Q32.32 世界单位表示。道具点 ID 来自地图。子弹允许按仍保留的参赛槽读取发射者阵营。 | 哈希与快照。 |
| 随机数、下次道具帧、下一个对象 ID | XorShift32 原始状态非零，初始生成帧 `240`、间隔 `150`，起始对象 ID 为 `1`。生成点全满时只推进生成计划。 | 哈希与快照。 |
| `FrameInput` | 移动轴 `-1..1`，瞄准两轴 `-32767..32767`，零向量沿用朝向，开火仅用低两位。`UsePickupPressed` 只在按下事件对应的目标帧为真。全零是无操作。 | 确认帧全量携带六份实际采用值。它们对模拟的结果进入帧末哈希。 |
| `ConfirmedFrame` / `BattleSnapshot` | 确认帧带当帧退场掩码。快照包含帧末编码字节与哈希。`Purpose`、本地座位和关联请求 ID 是快照外层元数据。 | 房间与连接相关元数据留在哈希之外。业务数据库保存结果和奖励，测试回放可保存输入帧和快照。 |

### 3.2 内核方法与状态编码

下列签名使用 `BattleConfig` 封装只读地图和规则。`BattleEvent` 是结构体，至少带 `Kind`、`Frame`、发起座位、目标座位、对象 ID 及结果值，事件按发生顺序追加。`SnapshotError` 枚举至少含 `None`、`MalformedPayload`、`VersionMismatch`、`HashMismatch`、`FrameMismatch`。

| `BattleConfig` 成员 | 建议类型及装载约束 |
| --- | --- |
| `Key` | `BattleConfigKey`。构建记录绑定四元组和产物内容摘要，加载时验证版本键和摘要。 |
| `BoundsMin`、`BoundsMax`、`SpawnBySeat` | `FixVec2` 边界和六个 `FixVec2` 出生点。边界各轴 `min < max`，出生点在边界内。建议初始及复活朝向由规则按阵营提供，开火冷却是否重置见第 8 节。 |
| `PickupPoints` | 只读 `(uint Id, FixVec2 Position)` 序列。ID 非零且唯一，按 ID 升序，坐标在边界内。 |
| `Rules` | 只读规则值。距离、半径及每秒速度用 Q32.32 原始 `long`，帧间隔、生命、积分和伤害用正 `int`。v1 固定 30 Hz，初始比分、计时、开火、复活和道具间隔采用确认框架数值。 |

```text
static BattleState BattleSimulation.CreateInitial(long matchId, BattleConfig config,
    byte rosterMask, uint randomSeed)
static BattleState BattleSimulation.Clone(BattleState source)
static void BattleSimulation.Step(BattleState state, BattleConfig config,
    in FrameCommands commands, List<BattleEvent> events)
static byte[] BattleStateCodec.Encode(BattleState state)
static ulong BattleStateCodec.ComputeHash(BattleState state)
static bool BattleStateCodec.TryRestore(BattleSnapshot snapshot, BattleConfig config,
    out BattleState state, out SnapshotError error)
```

- `Step` 要求 `commands.Frame == state.CompletedFrame + 1`，在调用者拥有的状态实例上就地执行，清空并填充本帧事件缓冲。Battle 对权威态调用。Unity 对确认态的候选副本调用，哈希通过才替换确认态和发布事件。深拷贝包含角色、子弹和道具集合。
- 单步执行顺序为退场 → 复活与移动 → 使用道具 → 道具生成和拾取 → 开火 → 飞行和命中 → 胜负。帧内按座位或对象 ID 升序，扫掠宽整数比较及同值裁决按 v1.0。随机范围采样将每个非零 `r` 映射为 `u = r - 1`，用宽整数计算 `limit = floor((2³²−1)/n) × n`，只接受 `u < limit`，再取 `u mod n`。无空闲点时直接跳过采样。
- 道具阶段先按座位处理 `UsePickupPressed`，战斗阶段中仍存活且所持道具能提高对应数值时才消费，事件 `PickupUsed` 带使用者座位、种类和实际增加值。随后按场上道具 ID 处理拾取，每次从存活且空槽的合格角色中裁决归属，立即同时更新角色槽和场上集合，事件 `PickupCollected` 带拾取者座位、种类和场上道具 ID。每帧的使用阶段只执行一次。
- 此版编码使用 `StateSchemaVersion = 2`，纳入单槽字段。首字段为 `u16`，后续依次写 `MatchId:i64`、四个配置键 `u32`、`CompletedFrame:i32`、`Phase:u8`、`Outcome:u8`、两个截止帧 `i32`、两队积分 `u16`、`RandomState:u32`、`NextPickupFrame:i32`、`NextObjectId:u32`、`RosterMask:u8`、`RetiredMask:u8`。向量固定先 `XRaw:i64` 后 `YRaw:i64`。
- 接着按座位 `0..5` 写六条角色记录，依次为 `Team:u8`、位置、朝向、`Health:u16`、`NextFireFrame:i32`、`RespawnFrame:i32`、`HeldPickup:u8`。空位整条填零，退场位的道具槽填零，阵营仍供在飞子弹读取。随后写 `BulletCount:u32` 和按 ID 升序的子弹，顺序为 `Id:u32`、`ShooterSeat:u8`、`SpawnFrame:i32`、起点、位置、方向、`DistanceRaw:i64`。最后写 `PickupCount:u32` 和按 ID 升序的道具，顺序为 `Id:u32`、`PointId:u32`、`Kind:u8`、位置。
- 用小端顺序编码多字节字段，以种子 `0` 对全部编码字节计算 xxHash64。快照与确认帧共用这一方法。解码先核对长度、版本、掩码和集合上限，再校验稳定 ID、字段范围、配置键、封套 `MatchId` 和 `CompletedFrame` 与内层一致，最后验证哈希。道具数上限取地图点数。子弹数上限从人数、冷却帧与最大飞行帧推导。恢复成功后由调用方一次性替换战斗状态。

## 4. 应用接口与网络协议

### 4.1 业务方法

```text
// Gate Root. Handler 先从 Session 取得当前 SessionBinding。
FTask<StartMatchResult> MatchCoordinator.StartMatchAsync(Session session,
    long roomId, ulong requestId, ulong expectedRevision)
FTask<ResumeResult> MatchCoordinator.ReconnectAsync(Session session, long matchId, ulong requestId)
FTask<SnapshotResult> MatchCoordinator.RequestSnapshotAsync(Session session,
    long matchId, ulong requestId, int lastVerifiedFrame)
FTask<LeaveRoomResult> RoomComponentSystem.LeaveAsync(Session session,
    long roomId, long matchId, uint joinOrder, ulong requestId)
FTask<SettlementCommitResult> SettlementService.CommitAsync(MatchResultData result)

// Battle Root 和 SubScene。Activate、Resume、Revoke、Leave 由帧间控制队列执行。
FTask<CreateMatchResult> BattleRegistryComponentSystem.CreateMatchAsync(CreateMatchCommand command)
MatchStatus BattleRegistryComponentSystem.GetStatus(long matchId)
FTask<MatchStatus> BattleRegistryComponentSystem.AbortStartAsync(long matchId)
FTask<ActivateResult> BattleMatchComponentSystem.ActivateAsync(ActivateMatchCommand command)
FTask<ResumeBindingResult> BattleMatchComponentSystem.ResumeAsync(ResumeBindingCommand command)
FTask<SnapshotResult> BattleMatchComponentSystem.PushSnapshotAsync(SnapshotCommand command)
FTask<RevokeBindingResult> BattleMatchComponentSystem.RevokeAsync(RevokeBindingCommand command)
FTask<LeaveBattleResult> BattleMatchComponentSystem.LeaveAsync(LeaveBattleCommand command)
InputDisposition BattleMatchComponentSystem.TryAcceptInput(BattleInputBinding binding,
    long matchId, int targetFrame, uint inputSequence, in FrameInput input)
ConfirmedFrame BattleMatchComponentSystem.AdvanceOneFrame()

// Unity 的常驻连接和帧执行器。Game.Network 验证 Session 后交付连接代数。
void BattleConnection.OnSnapshot(ulong generation, BattleSnapshot snapshot)
void BattleConnection.OnConfirmedFrame(ulong generation, in ConfirmedFrame frame)
void BattleConnection.OnReconnectResponse(ulong generation, long matchId, ulong requestId, uint errorCode)
bool BattleFrameRunner.TryApplySnapshot(BattleSnapshot snapshot, out SnapshotError error)
ConfirmResult BattleFrameRunner.TryConfirm(in ConfirmedFrame frame)
void BattleFrameRunner.AdvancePrediction(int targetFrame)
```

`Command` / `Result` 的必填字段按下表定义。`InputDisposition` 至少区分 `Accepted`、`AlreadyReceived`、`BindingInactive`、`MatchMismatch`、`OutOfWindow`、`InvalidInput`，供统计和联调。`ConfirmResult` 区分 `Applied`、`Duplicate`、`Gap`、`HashMismatch`、`WrongMatch`，由 `BattleConnection` 负责决定缓存或恢复。RPC 将业务结果映射到 `ErrorCode` 和状态字段。项目分配独立业务错误码范围，生成后保证双端一致。开局的 `StartStatus` 为 `Pending = 1`、`Activated = 2`。Battle 运行状态建议依次分配 `Unknown = 0`、`Creating = 1`、`Created = 2`、`Active = 3`、`Finished = 4`、`Failed = 5`、`Aborted = 6`。`Finished` 同时覆盖结算待确认和结算已完成，活动地址以登记是否仍有 SubScene 为准。

### 4.2 客户端协议

以下类型写法沿用导出器的 `int32`、`int64`、`uint32`、`uint64`、`bool`、`string`、`bytes`。`RequestId:uint64` 为每个用户动作分配的非零 ID，同一次动作重试沿用。登录前的请求按连接对账，登录后的请求按当前会话及业务键校验。重连和恢复快照用请求 ID 对齐推送与 RPC，开局快照的请求 ID 为 `0`。

| Outer 操作 | 请求字段 | 成功返回或推送 |
| --- | --- | --- |
| `Login` | `AccountName:string` | `PlayerId:i64`、`Balance:i64`、`EntryPage:u32`、可选 `RoomView`、可选 `SettlementView`。`EntryPage` 由 Gate 决定大厅、房间或结算。 |
| `CreateRoom` / `JoinRoom` | `RequestId:u64`。加入另带 `RoomNo:i32`。 | `RoomView`。同一创建请求返回原房间。 |
| `SelectSeat` / `SetReady` | `RoomId:i64`、`RequestId:u64`，分别带 `Seat:i32` 或 `Ready:bool`。 | 最新 `RoomView`。Gate 校验当前成员和阶段，座位冲突返回 `SeatOccupied`。 |
| `StartMatch` | `RoomId:i64`、`RequestId:u64`、`ExpectedRevision:u64` | `MatchId:i64`、`RoomRevision:u64`、`StartStatus:u32`。状态为 `Pending` 或 `Activated`，已确定的失败通过 `ErrorCode` 返回。座位及名单变化造成的版本冲突返回 `StaleRoomRevision`。 |
| `LeaveRoom` | `RoomId:i64`、`MatchId:i64`、`JoinOrder:u32`、`RequestId:u64`。等待房间的对局 ID 为 `0`。 | 返回请求对应的 `RoomId` 和 `MatchId`。同请求先查原结果，再用 `JoinOrder` 和对局校验本次成员身份，避免迟到操作影响重新入房后的身份。 |
| `ReconnectBattle` | `MatchId:i64`、`RequestId:u64` | `MatchId`、`RequestId`，成功表示 Gate 已装好路由。战斗快照独立推送。 |
| `GetBattleSnapshot` | `MatchId:i64`、`RequestId:u64`、`LastVerifiedFrame:i32` | `MatchId`、`RequestId`，成功表示 Battle 已提交快照下发。 |
| `CloseSettlement` | `RoomId:i64`、`MatchId:i64`、`RequestId:u64` | 原 `MatchId`、当前 `RoomView`，按原结算标识执行幂等清除。 |
| `RoomStateChanged` / `MatchFinished` / `SessionReplaced` | Gate 推送 | 分别带 `RoomView`、`SettlementView`、当前连接被替换的原因。 |

`RoomView` 包含 `RoomId:i64`、`RoomNo:i32`、`Revision:u64`、`Phase:u32`、`HostPlayerId:i64`、`ActiveMatchId:i64`、六个 `SeatOwners:i64` 和成员列表。成员字段为 `PlayerId:i64`、`AccountName:string`、`Seat:i32`、`Ready:bool`、`JoinOrder:u32`、`PendingSettlementMatchId:i64`。`SettlementView` 包含 `RoomId:i64`、`MatchId:i64`、`FinalFrame:i32`、双方积分 `u32`、玩家胜负平状态 `u32`、`RewardCoins:i32`、`Balance:i64`。

开局和战斗协议字段号提案如下。转码层先校验范围再缩窄类型，六份 `Inputs` 按座位填满，空位和当帧退场位填全零。第一次合法输入占据座位帧槽，`InputSequence` 供同一目标帧重发识别和诊断，帧选择根据 `(Seat, TargetFrame)` 完成。

```protobuf
message C2G_StartMatchRequest // IRequest,G2C_StartMatchResponse
{
    int64 RoomId = 1;
    uint64 RequestId = 2;
    uint64 ExpectedRevision = 3;
}

message G2C_StartMatchResponse // IResponse
{
    int64 MatchId = 1;
    uint64 RoomRevision = 2;
    uint32 StartStatus = 3;
}

message BattleFrameInput
{
    int32 MoveX = 1;
    int32 MoveY = 2;
    int32 AimX = 3;
    int32 AimY = 4;
    uint32 Fire = 5;
    bool UsePickupPressed = 6;
}

message C2B_BattleInput // ICustomRouteMessage,BattleInputRoute
{
    int64 MatchId = 1;
    int32 TargetFrame = 2;
    uint32 InputSequence = 3;
    BattleFrameInput Input = 4;
}

message B2C_BattleFrame // ICustomRouteMessage,BattleInputRoute
{
    int64 MatchId = 1;
    int32 Frame = 2;
    uint32 RetiredThisFrameMask = 3;
    repeated BattleFrameInput Inputs = 4;
    uint64 StateHash = 5;
}

message B2C_BattleSnapshot // ICustomRouteMessage,BattleInputRoute
{
    int64 MatchId = 1;
    int32 CompletedFrame = 2;
    uint64 StateHash = 3;
    uint32 Purpose = 4;
    uint64 RequestId = 5;
    uint32 LocalSeat = 6;
    bytes StateBytes = 7;
}
```

### 4.3 场景之间的 Address 协议

| Inner 操作 | 目标 | 请求字段 | 成功响应和幂等约定 |
| --- | --- | --- | --- |
| `CreateMatch` | Battle Root | `MatchId:i64`、`RoomId:i64`、`GateAddress:i64`、配置键的四个 `u32`、`RandomSeed:u32`、`Roster[]`。每条参赛记录为 `PlayerId:i64`、`Seat:u32`、`Team:u32`、`InitialSessionVersion:u64`。版本 `0` 表示当前离线。 | 返回 `MatchId`、`Status`、`BattleAddress`、`Bindings[]`。绑定项含 `PlayerId`、`Seat`、`SessionVersion`、`InputAddress:i64`。同 `MatchId` 和相同冻结参数复用同一创建记录。参数不同返回 `MatchConflict`。 |
| `QueryMatchStatus` / `AbortMatchStart` | Battle Root | `MatchId:i64` | `MatchId`、`Status:u32`、已知的 `BattleAddress:i64`。中止接口在 Battle 线程裁决，仅取消尚未激活的创建记录。 |
| `ActivateMatch` | Battle SubScene | `MatchId:i64`、`Receivers[]`。每条含 `PlayerId:i64`、`SessionVersion:u64`、`GateSessionAddress:i64`。 | 返回 `MatchId` 和 `Status`。首次激活提交快照后启用帧推进，重复请求读同一结果。 |
| `ResumeBattle` | Battle SubScene | `MatchId:i64`、`PlayerId:i64`、`SessionVersion:u64`、`GateSessionAddress:i64`、`RequestId:u64` | `MatchId`、`SessionVersion`、`RequestId`、`InputAddress:i64`。同一仍有效的绑定复用该地址。同请求重试可重发当前快照，客户端只采用本次等待的响应和快照。 |
| `GetBattleSnapshot` | Battle SubScene | `MatchId:i64`、`PlayerId:i64`、`SessionVersion:u64`、`GateSessionAddress:i64`、`RequestId:u64`、`LastVerifiedFrame:i32` | 返回 `MatchId`、`RequestId` 和已提交快照帧。仅允许当前有效绑定请求。 |
| `RevokeBattleBinding` | Battle SubScene | `MatchId:i64`、`PlayerId:i64`、`SessionVersion:u64` | 确认该版本已记录撤销。重复撤销成功，当前有效的其他版本继续服务。 |
| `LeaveBattle` | Battle SubScene | `MatchId:i64`、`PlayerId:i64` | 确认退场已经排入下一次尚未开始的逻辑帧，或本局已冻结结果。按 `MatchId + PlayerId` 去重，并永久撤销本局参战资格。 |
| `SubmitMatchResult` | Gate Root | `MatchId:i64`、`RoomId:i64`、配置键的四个 `u32`、`FinalFrame:i32`、`UpperScore:u32`、`LowerScore:u32`、`Outcome:u32`、`FinalHash:u64`、冻结参赛名单 `PlayerId + Seat + Team` | `MatchId`、是否已持久化。Gate 复核冻结名单和配置键。重复相同结果返回已有提交结果，内容冲突返回 `MatchConflict`。 |

开局主链路的 Inner 字段号如下。`BattleAddress` 标识对局接收实体。`InputAddress` 标识当前版本的座位输入实体。`GateSessionAddress` 标识下发目标。

```protobuf
message CreateMatchSeat
{
    int64 PlayerId = 1;
    uint32 Seat = 2;
    uint32 Team = 3;
    uint64 InitialSessionVersion = 4;
}

message CreatedInputBinding
{
    int64 PlayerId = 1;
    uint32 Seat = 2;
    uint64 SessionVersion = 3;
    int64 InputAddress = 4;
}

message StartReceiver
{
    int64 PlayerId = 1;
    uint64 SessionVersion = 2;
    int64 GateSessionAddress = 3;
}

message G2B_CreateMatchRequest // IAddressRequest,B2G_CreateMatchResponse
{
    int64 MatchId = 1;
    int64 RoomId = 2;
    int64 GateAddress = 3;
    uint32 SimulationVersion = 4;
    uint32 MapId = 5;
    uint32 MapVersion = 6;
    uint32 RulesVersion = 7;
    uint32 RandomSeed = 8;
    repeated CreateMatchSeat Roster = 9;
}

message B2G_CreateMatchResponse // IAddressResponse
{
    int64 MatchId = 1;
    uint32 Status = 2;
    int64 BattleAddress = 3;
    repeated CreatedInputBinding Bindings = 4;
}

message G2B_ActivateMatchRequest // IAddressRequest,B2G_ActivateMatchResponse
{
    int64 MatchId = 1;
    repeated StartReceiver Receivers = 2;
}

message B2G_ActivateMatchResponse // IAddressResponse
{
    int64 MatchId = 1;
    uint32 Status = 2;
}
```

`CreateMatch` 发给静态配置的 Battle Root 地址。对局控制 RPC 发给返回的 `BattleAddress`。参考本地源码，Gate 普通 RPC 用 `MessageRPC<TRequest, TResponse>`，跨 Root 控制 RPC 用 `AddressRPC<Scene, TRequest, TResponse>`，输入 Handler 用 `Address<BattleInputBinding, C2B_BattleInput>`。本机 Fantasy.Unity 的客户端推送 Handler 是 `Message<T>`，重写 `Run(Session session, T message)`。Handler 在消息归还池前复制需要跨场景留存的字节和数据。 [Address Handler 定义](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Message/Dispatcher/Interface/IAddressMessageHandler.cs#L37) · [Unity Handler 定义](Fantasy.Packages/Fantasy.Unity/Runtime/Core/Network/Message/Dispatcher/Interface/IMessageHandler.cs#L32)

`RouteType.Config` 为 `BattleInputRoute` 分配项目内未占用的编号，框架保留 `1000` 及以下。Gate 安装时先比对已登记的 `RoutedMatchId` 和输入地址。相同映射直接成功，替换时在同一次 Gate 线程操作中先移除旧映射再添加，因为 `AddAddress` 调用的是 `Dictionary.Add`。清理也按旧 `MatchId`、版本和地址匹配。Battle 下发以 Gate `Session.Address` 为目标，同进程转发在 Gate 的线程上下文执行。 [RouteComponent](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Route/RouteComponent.cs#L39) · [战斗输入转发](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Message/Scheduler/OuterMessageScheduler.cs#L190) · [进程内下发](Fantasy.Packages/Fantasy.Net/Runtime/Core/Network/Session/ProcessSession/ProcessScheduler.cs#L253)

## 5. 开局、输入与第一帧

```mermaid
sequenceDiagram
    participant U as Unity
    participant G as Gate Root
    participant B as Battle Root
    participant S as Battle SubScene
    U->>G: StartMatch(RoomId, RequestId, ExpectedRevision)
    Note over G: 验证房间并保留 MatchId，冻结参赛表
    G->>B: CreateMatch(MatchId, Roster, Versions, Seed)
    B->>S: 创建 SubScene、绑定实体和第 0 帧状态
    B-->>G: BattleAddress、各会话的输入地址
    Note over G: 复核会话与成员，安装输入路由
    G->>S: ActivateMatch(MatchId, Receivers)
    S->>G: 提交第 0 帧快照到各 Session.Address
    G-->>U: B2C_BattleSnapshot(Frame 0)
    S-->>G: Active
    G-->>U: StartMatch 响应
    B->>S: 第一次 30 Hz 推进
    S->>G: 提交 B2C_BattleFrame(Frame 1)
    G-->>U: B2C_BattleFrame(Frame 1)
    U->>G: C2B_BattleInput(TargetFrame = F + 3)
    G->>S: 按当前 Session 路由到输入实体
```

图中的快照先于首份确认帧提交。同局的 `StartMatch` 响应与快照可以按任一顺序到 Unity。首次进战斗以有效开局快照为准，响应超时用原请求 ID 查询已开始的操作。

| 步骤 | 提交条件与并发行为 |
| --- | --- |
| Gate 接收开局请求 | 同步核对当前 Session、房主、`Waiting`、`ExpectedRevision`、全员座位及准备、双方各至少一人。通过后记录 `(RoomId, HostPlayerId, RequestId)` 与 `MatchId` 的对应关系，冻结参赛表、配置版本和非零种子，置 `Starting` 并推送。同请求重试先查该记录，再检查已改变的房间版本。另一个开局请求得到 `MatchAlreadyStarting`。 |
| Battle Root 创建 | 按 `MatchId` 先登记 `Creating`，同一参数的并发请求复用结果。创建后为初始在线版本建立未启用的输入实体，生成第 `0` 帧状态，发布 `Created`。Gate 返回前置换了会话时，冻结的参赛身份仍有效，该会话必须手动重连后才能恢复路由。 |
| Gate 安装路由并激活 | 核对登记仍指向本次开局。只为本次 `CreateMatch` 返回的仍有效会话和成员安装映射，并将这些地址交给 `ActivateMatch`。地址返回前积累的退场和撤销转交该 SubScene。若此时房间已无人，活动对局登记仍负责投递这些命令并完成后续收尾。 |
| Battle SubScene 激活 | 核对本局仍处于 `Created`，再核对各版本是否已撤销。先提交所有有效接收者的 `Start` 快照，再登记各自 `SendFromFrame = 1` 并置为 `Active`。重复激活返回现态。Gate 只在房间仍绑定本局时推进到 `InMatch`。 |
| Battle 推第一帧 | 应用帧间控制命令，选取第 `1` 帧全员输入，`Step` 推进并计算哈希。刚收到第 `0` 帧快照的客户端通常最早发第 `3` 帧输入，第一帧允许全员无操作。`1..90` 的移动和开火在模拟中忽略。 |

Gate 允许把仍未确认的开局返回为 `Pending`，继续协调并用房间视图发布结果，原请求 ID 也可查询最终状态。收到创建或激活超时后按同一个 `MatchId` 查状态，`Unknown` 重试同一创建，`Creating` 继续等，`Created` 安装或核对路由后重试激活，`Active` 补齐 Gate 侧登记。已结束的局沿结算流程收尾。决定取消时通过 `AbortMatchStart` 在 Battle 线程裁决。中止抢先则留下 `Aborted` 记录，迟来的创建完成回调负责关闭刚建好的 SubScene。对还未登记的 `MatchId`，中止同样写下 `Aborted` 以阻止迟到的创建。激活抢先则返回已激活状态。只有收到已确定的失败或 `Aborted`，Gate 才按该 `MatchId` 清理路由并将仍属该局的房间恢复为 `Waiting`。Root 保持本进程的终态登记，防止迟到创建重新开一局。

输入缓冲建议每座位固定 12 个槽，槽内保留绝对帧号、输入序号和输入值。`TryAcceptInput` 依次校验运行状态、`MatchId`、当前实体和版本、目标帧 `[CompletedFrame+1, CompletedFrame+12]`、字段范围。首份合法输入占槽，后续同帧消息保留首份。帧边界先应用控制消息，再按座位取值并释放本帧槽。失效绑定与退场清理该座位未采用输入。Gate 拿掉路由后，新输入停止转发。已经排到 Battle 的旧输入即使先入缓冲，也会在撤销生效的帧边界被删除。若一个逻辑帧已取输入并完成，撤销从下一次取输入起生效。

## 6. 重连、预测和结算

### 6.1 会话换绑与快照

- 掉线或顶号时 Gate 核对回调所属的 Session 版本，移除旧路由并投递精确版本的撤销。仍在房的成员保留座位和角色，战斗无操作推进。重新登录先返回房间，客户端建立待重连请求时才发送 `ReconnectBattle`。
- Gate 核对房间成员、该局冻结席位、对局阶段和当前会话。Battle 在帧间拒绝过期或已撤销版本。换绑使旧实体失效并清空其输入，建立或复用新地址。Battle 从最近已完成帧 `N` 编码快照，当次先提交第 `N` 帧快照，再从 `N+1` 给新接收者发确认帧，然后返回输入地址。在线恢复在现有绑定上使用相同下发顺序。
- Gate 在恢复 RPC 返回后复核 Session、成员资格、`MatchId` 和阶段，装好路由才向 Unity 报成功。若期间离房、顶号或结算，按原版本撤销不再可用的绑定并报告当前结果。Unity 用本地连接代数、`MatchId`、`RequestId` 匹配快照与响应。有效快照及成功响应齐备后加载场景，加载期间缓存确认帧。若先获得结算或退房状态，取消本次加载并清理队列。
- `LeaveRoom` 在 Gate 同一次提交中更新成员、座位与房主，撤销重连资格并记录待投递的 `LeaveBattle`。Gate 对原退房请求返回已提交结果，活动对局登记会重试退场指令直至 Battle 确认。Battle 把退场写到下一次尚未开始的确认帧，该座位从该帧起退出角色模拟。仅掉线时角色仍保留。最后一人退房后，活动对局登记继续接收本局结算。

### 6.2 客户端帧执行器

`BattleConnection` 按 `MatchId` 持有待加载快照与确认帧缓冲。`BattleFrameRunner` 分别持有 `verifiedState`、`predictedState`，保留 120 帧输入与状态历史。Unity 以最近收到的服务端帧和本地 30 Hz 单调时钟估算 `F`。采样目标恒为 `F+3`，同目标帧重发保存原序号和值。Input System 的战斗动作表增加 Button 类型的 `UsePickup`，默认绑定 E，以一次按下为一次动作。采样器锁存按下事件，成功生成下一份新目标帧输入时清除锁存，重发沿用该帧原值。切换会话或离开战斗时清除未采样事件。

1. 收到下一连续确认帧，在确认态副本运行 `Step`。哈希一致时提交并发布正式事件，更新远端预测基础。已确认的重复帧直接丢弃，跨越缺口的帧留在缓冲。
2. 从最近已校验状态进行整局预测，最多 30 帧。自己使用原发送记录，远端移动与瞄准最多沿用确认输入 3 帧，远端开火和使用道具始终用无操作。预测输入与确认有差异或出现退场，重放剩余预测帧。预览弹和开火音效用 `MatchId + Seat + FireFrame` 消重。HUD 从确认态读取本地道具槽和比分，正式命中、拾取和道具使用效果由确认态事件驱动。
3. 确认输入重算哈希仍不符、1 秒未推进确认帧或缓存超过 120 帧时，合并为一次恢复请求并暂停确认推进。收到有效的第 `N` 帧快照后替换状态并从 `N+1` 接续，保留当前会话仍有效的原输入。换会话时丢弃旧会话输入。恢复后的下一帧仍校验失败时给出同步失败并记录版本、帧号及双方哈希。

### 6.3 结算数据和生命周期

| 持久化记录 | 必填字段与唯一键 |
| --- | --- |
| `Account` | `PlayerId:long` 主键、`AccountName:string` 唯一索引、`Balance:long` 非负整数金币。 |
| `MatchResult` | `MatchId:long` 主键、`RoomId:long`、版本键、`FinalFrame:int`、双方比分、胜负、`FinalHash`、按座位排序的冻结 `PlayerId + Seat + Team` 名单。哈希可按固定八字节或固定宽度十六进制保存，避免转换为有符号 BSON 整数时溢出。 |
| `MatchReward` | `(MatchId:long, PlayerId:long)` 复合唯一键、`Coins:int`、个人胜负。胜、负、平分别发 `10 / 2 / 5`。 |

Battle 在结束帧冻结结果并停止推进，进入等待 Gate 确认状态。Gate 校对已登记的冻结名单和版本，用 MongoDB 事务写入结果、每位参赛者的奖励流水和余额增量。重试以持久结果对账，确认提交后返回成功。仍在房的参赛者得到待展示结算，已退房参赛者依旧发奖。Gate 释放对应输入路由，Battle Root 关闭 SubScene。房间仍在时，Gate 清 `ActiveMatchId`，恢复入房，重置准备并增加 `Revision`。本地联调以支持事务的 MongoDB 单节点副本集运行。

## 7. 最小可编译骨架与验收

每个路径表示下一轮要建立的文件或职责相近的一组文件。第一批编译目标是共享 Core、服务端 Main/Entity/Hotfix 以及 Unity 的两个运行时程序集。第一条运行链路从两名测试成员的有效房间状态开始，经过真实 KCP 和两类 Address 路由。

| 路径 | 第一批文件 |
| --- | --- |
| `Shared/com.game.battle-core/` | `package.json`、`Battle.Core.csproj`、`Runtime/Battle.Core.asmdef`、`BattleConfig.cs`、`BattleState.cs`、`FrameInput.cs`、`BattleSnapshot.cs`、`BattleSimulation.cs`、`BattleStateCodec.cs`。Core 最小运行行为覆盖第 `0` 帧、完整六槽状态、连续帧号与哈希。 |
| `Protocol/` | `Outer/Room.proto`、`Outer/Battle.proto`、`Inner/MatchControl.proto`、`RouteType.Config`、`ExporterSettings.json` 与 opcode 缓存。以导出结果编译两端。 |
| `Server/Main/` | `Main.csproj`、`Program.cs`、`Fantasy.config`、三程序集注册所需的 `AssemblyHelper.cs`。 |
| `Server/Entity/` | `Entity.csproj`、`Gate/Room.cs`、`Gate/SessionBinding.cs`、`Gate/GateRoomComponent.cs`、`Battle/BattleInputBinding.cs`、`Battle/BattleMatchComponent.cs`、`Battle/BattleMatchRegistryComponent.cs`、`Generate/NetworkProtocol/`。 |
| `Server/Hotfix/` | `Hotfix.csproj`，Gate/Battle 初始化事件，`Gate/RoomComponentSystem.cs`、`Gate/MatchCoordinator.cs`、开局 RPC Handler、`Battle/BattleRegistryComponentSystem.cs`、`Battle/BattleMatchComponentSystem.cs`、`Battle/BattleTickComponentSystem.cs`、创建/激活/输入 Handler。 |
| `Client/2D Multiplayer Demo/` | `Packages/manifest.json` 引用本地核心包，`Assets/Game/Network/Game.Network.asmdef`、`GameConnection.cs`、Outer 推送 Handler 与生成协议，`Assets/Game/Client/Game.Client.asmdef`、`App/AppBootstrap.cs`、`Battle/BattleConnection.cs`、`Battle/BattleFrameRunner.cs`。 |
| `Tests/Replay/` | 第 `0` 帧快照、帧输入样本、预期哈希和事件文件，.NET 与 Unity 测试入口共用样本。 |

| 用例 | 可观察的通过条件 |
| --- | --- |
| 依赖与协议 | .NET 构建 Main、Entity、Hotfix 成功，Unity 编译共享源码和 Outer 生成代码成功。两端版本相同，三条战斗消息均由 Fantasy 导出器生成并被正确分发。 |
| 两人开局与输入 | 两名不同阵营玩家收到同 `MatchId` 的第 `0` 帧快照，每个连接先收到快照再收到第 `1` 帧。首帧可全员无操作，后续输入按 `F+3` 发送，服务端接收窗口、首份合法输入和哈希都符合约定。 |
| 抢座与重复开局 | 两人抢同座只成功一次。重复或超时的创建与激活只产生一个 SubScene、一个初始状态和一条确认帧序列。分别让中止与激活抢先，验证两边状态收敛。 |
| 顶号和退房 | 延迟旧输入至新绑定后，旧输入不能进入选帧。延迟旧版本撤销只影响对应版本。主动退房在确认帧出现一次，普通掉线保留角色。旧对局消息不能影响下一局。 |
| 重连与在线恢复 | 分别让快照及 RPC 先到，场景加载中持续收到确认帧，最终从 `N+1` 连续推进。期间退房或结束时取消加载。注入缺帧、错误哈希和不匹配版本，验证恢复及失败路径。 |
| 跨运行时确定性 | .NET 与 Unity 目标构建重放同一整局 9090 帧，逐帧比对哈希及事件。另覆盖准备和复活边界、碰撞切线和射程端点、多人首个命中、道具竞争和满点跳过、同帧双方归零。 |
| 单槽道具 | 拾取时生命和积分保持原值。满槽角色即使更近也跳过，一个角色每帧最多拾取一件。长按或同目标帧重发只触发一次。按键有效时立即消耗，达到满值时保留。同帧先用旧道具再拾取，空槽按键后本帧捡到的道具保存在槽。死亡和掉线后保留，主动退场清空，快照可恢复道具槽及哈希。 |
| 结算及下一局 | 结算重试和数据库提交后回包丢失时，每人每局只加一次金币。掉线和退房名单照常发奖。房间仍在时保留座位，恢复加入，关闭结算后回房，用不同 `MatchId` 发起下一局。 |

## 8. 已采纳的设计决策

| 事项 | 采用的方案 |
| --- | --- |
| 成员看结算时能否开下一局 | 结算写入后房间立即恢复加入。仍有待展示结算的普通成员关闭后才能准备，房主关闭自己的结算后才能开局。全员开局校验会等仍在房的参赛者处理结算，包括掉线后仍占位的成员。`RoomMember` 保存一个 `PendingSettlementMatchId`，`CloseSettlement` 按 `RoomId + MatchId` 做幂等清除。 |
| 开局超时的状态接口 | 使用 `QueryMatchStatus` 和 `AbortMatchStart`。`StartMatch` 可返回 `Pending`，Battle Root 记录中止终态。 |
| 快照与协议版本 | `StateBytes` 使用统一的规范状态编码，含 `StateSchemaVersion` 和配置四元组。快照封套携带 `RequestId`，确认帧携带按座位排列的六份实际采用输入。 |
| 房间容量 | 首版最多六名成员，未入座成员也计入容量。新成员加入已满房间时，`JoinRoom` 返回 `RoomFull`。 |
| 初始朝向与复活冷却 | 角色初始和复活时朝向对方一侧，复活帧可开火。阵营默认方向由 `BattleConfig` 提供，复活时把 `NextFireFrame` 设为当前帧，零瞄准沿用新朝向。这两项加入双端回放。 |
| 道具槽边界 | 默认 E 键，先使用后拾取，满值时保留道具。角色死亡与掉线时保留，主动退场时清空。使用的恢复效果先于当帧子弹命中。 |
