# Battle.Core 与战斗配置详细设计

**详细设计 · 2026-12-04**

共享源码同时供 Unity 和 Fantasy 编译，目标 API 为 `netstandard2.1`。本文沿用 `BattleState`、`FrameInput`、`FrameCommands`、`BattleSnapshot` 和 `StateSchemaVersion = 2`。Battle 负责选定输入、发送快照与确认帧，Core 根据冻结配置推进一帧，产生状态与有序事件。 [v1.0 框架](<Unity 2D 联机对战框架（v1.0 已确认）.md>) · [主设计](<Unity 2D 联机对战代码详细设计（评审稿）.md>) · [Battle 运行时](<Fantasy Battle 运行时详细设计.md>) · [Unity 客户端](<Unity 客户端代码详细设计.md>)

## 1. 模块和单步接口

| 模块 | 职责 |
| --- | --- |
| `Math` | Q32.32、定点向量、宽整数开方、距离和线段扫掠。 |
| `Simulation` | 创建初态、深复制状态、按固定顺序执行一帧，写入有序 `BattleEvent`。 |
| `Config` | 读取地图和规则产物，核对完整性、数值范围和配置键，构造只读 `BattleConfig`。 |
| `Serialization` | 规范状态编码、xxHash64、快照校验与恢复。 |
| Unity `Game.MapAuthoring.Editor` | 读取场景标记和规则资产，量化并导出运行时产物。场景资源绑定和发布目录由两端各自的接入层处理。 |

```text
static BattleState BattleSimulation.CreateInitial(long matchId, BattleConfig config,
    byte rosterMask, uint randomSeed)
static BattleState BattleSimulation.Clone(BattleState source)
static void BattleSimulation.Step(BattleState state, BattleConfig config,
    in FrameCommands commands, List<BattleEvent> events)

static long FixedMath.MulRaw(long leftRaw, long rightRaw)
static long FixedMath.DivRaw(long numeratorRaw, long denominatorRaw)
static long FixedMath.SqrtRaw(long nonNegativeRaw)
static FixVec2 FixedMath.Normalize(FixVec2 direction)
static uint BattleRandom.Next(ref uint state)
static uint BattleRandom.NextBelow(ref uint state, uint exclusiveUpperBound)
static bool BattleCollision.TryFindFirstHit(BattleState state, BattleConfig config,
    in BulletState bullet, in FixVec2 start, in FixVec2 end, out byte targetSeat)
static bool BattleCollision.TryFindPickupWinner(BattleState state,
    in PickupState pickup, long pickupRadiusRaw, out byte targetSeat)

static bool BattleConfigCodec.TryLoad(in BattleConfigKey key,
    ReadOnlySpan<byte> mapBytes, ReadOnlySpan<byte> rulesBytes,
    in BattleConfigDigests expected, out BattleConfig config, out ConfigError error)
static byte[] BattleStateCodec.Encode(BattleState state)
static ulong BattleStateCodec.ComputeHash(BattleState state)
static bool BattleStateCodec.TryRestore(BattleSnapshot snapshot, BattleConfig config,
    out BattleState state, out SnapshotError error)
```

`BattleConfigDigests` 持有地图、规则各 32 字节的 SHA-256。`BattleConfig` 对外提供只读边界、出生点、道具点和规则值，加载时复制其集合。`Step` 就地更新由调用方拥有的 `BattleState`，每次清空并写入该帧事件。`Clone` 深复制六座、子弹和道具集合，供客户端确认及预测分支使用。Core 读取逻辑帧、输入及上述配置，Unity 时间、物理回调、Session 和渲染状态位于调用层。

## 2. Q32.32、移动和伪随机

### 2.1 数值约定

`S = 1L << 32`。`FixVec2` 的两轴各为有符号 `long`。中间结果用 `System.Numerics.BigInteger` 承载，运算末尾用受检转换缩回 `long`。以下 `trunc` 均指向零截断。有效配置和输入须满足运算范围。

| 运算 | 规范 |
| --- | --- |
| 乘、除 | `MulRaw(a,b) = trunc(a × b / S)`。`DivRaw(a,b) = trunc(a × S / b)`，除数需非零。负数乘积使用整数除法获得截断结果。 |
| 开方 | `SqrtRaw(x) = floorSqrt(x × S)`，`x ≥ 0`。`ceilSqrt(n)` 先求整数下取整根，若平方小于 `n` 则加一。 |
| 归一化 | 令 `q = xRaw² + yRaw²`，对非零向量逐轴计算 `sign(v) × floorSqrt(floor((abs(v) × S)² / q))`。得到的分量向零量化。移动的离散轴和量化瞄准先作为整数输入处理，等价于先乘 `S`。零瞄准沿用上一朝向，零移动的位移为零。 |
| 点积和距离平方 | 坐标差先提升为宽整数，再做减法、乘积与求和。距离平方和半径平方在同一尺度比较，边界等值算命中或可拾取。 |
| 资源量化 | 场景坐标用 Unity 世界 XY。Editor 将有限的 Binary32 坐标扩为 `double` 后乘 `S` 并向零截断。规则中的十进制半径或速度按十进制精确数值量化一次。例 `0.20 → 858993459`、`0.08 → 343597383`、`0.50 → 2147483648`。运行时读原始整数。 |

移动先读取帧内复活后的角色位置。`axisDeltaRaw = trunc(dirRaw × MoveSpeedRaw / (S × 30))`，每轴加到脚底坐标并夹到地图闭区间。队友和敌人可重叠。活着的角色用当帧非零瞄准更新朝向。瞄准、碰撞、距离和方向计算在 Core 内统一执行。

### 2.2 XorShift32 与采样

```text
Next(ref state):
    x = state                      # uint，初始非零
    x ^= x << 13
    x ^= x >> 17
    x ^= x << 5
    state = x
    return x

NextBelow(ref state, bound):
    require bound > 0
    count = uint.MaxValue          # 2^32 - 1 个可能的非零输出
    limit = (count / bound) * bound # 用宽整数
    repeat:
        value = Next(ref state) - 1
    until value < limit
    return value % bound
```

`bound = 1` 时也执行一次采样。生成道具时先采空闲点索引，再用 `NextBelow(2)` 选号 `0 → Score`、`1 → Health`。只有存在空闲点才采样。全满时随机状态和对象 ID 保持原值，下一次尝试帧照常增加。

## 3. 逻辑帧和状态变更

第 0 帧用冻结名单初始化。校验对局 ID 为正、随机种子非零、名单只使用低六位且双方各至少占一座。参赛座位按 `0..2 → Upper`、`3..5 → Lower` 设置阵营和出生点。默认满血、空道具槽、两队各 300 分、`NextFireFrame = 91`、`RespawnFrame = 0`、`NextPickupFrame = 240`、`NextObjectId = 1`。空位整条为零。起始方向由阵营默认朝向决定。

```text
Step(state, config, commands, events):
    require state.Config == config.Key
    require state.Phase != Finished and commands.Frame == state.CompletedFrame + 1
    clear events
    N = commands.Frame
    ApplyRetirementsInSeatOrder(commands.RetiredThisFrameMask)

    if N <= state.LastPrepareFrame:
        state.CompletedFrame = N
        return

    state.Phase = Playing
    RespawnAndMoveInSeatOrder(N, commands.Inputs)
    ResolvePickups(state, config, N, commands.Inputs, events)
    FireInSeatOrder(N, commands.Inputs)
    FlyAndResolveInBulletIdOrder(N)
    state.CompletedFrame = N
    EvaluateOutcomeAndAppendEvent(N)
```

| 顺序 | 更新规则与事件 |
| --- | --- |
| 退场 | 座位号升序处理有效退场位，设置累计掩码，清空 `HeldPickup` 和复活计划，保留阵营供在飞子弹识别。在首个有效退场输出 `PlayerRetired`。 |
| 复活与移动 | 死亡帧 `D` 写入 `RespawnFrame = D + 300`。到该帧开始时回固定出生点、满血、阵营默认朝向，清复活计划、开火冷却设为当前帧，保留道具槽。随后同帧可移动、瞄准、使用道具、拾取与开火。输出 `PlayerRespawned`。 |
| 使用道具 | 仅响应存活且未退场座位的 `UsePickupPressed`。血量道具增加自身生命 3，积分道具增加本队 10。按上限裁剪，只有实际增量大于零时清空槽并输出 `PickupUsed`。同队多次加分逐个使用当前队伍分数。 |
| 生成 | 第 `240` 帧起，每 150 个有效帧尝试。按 `PointId` 升序收集空闲点，采点与类型，从全局计数器取新 ID，追加 `PickupSpawned`。当帧新道具可拾取。 |
| 拾取 | 按场上道具 `Id` 升序。仅存活、未退场且空槽的角色参与。选 `(距离平方, 座位号)` 字典序最小者，拾取距离使用 `≤ 拾取半径`。立即写槽、移除道具、输出 `PickupCollected`。空槽按键处理后才拾取的道具，留待后续帧的下一次按键。 |
| 开火 | 存活且满足 `N ≥ NextFireFrame`，并收到按下或按住，则以当帧位置为起点、朝向为方向生成一发子弹。更新 `NextFireFrame = N + 30`，输出 `BulletFired`。按下和按住同时为真也只生成一发。 |
| 飞行与命中 | 以第 4 节规则按子弹 ID 处理。命中立即改血量、积分和复活状态。每次输出 `BulletHit`，致死时随后输出 `PlayerDied`。已有子弹在发射者死亡或退场后继续。 |
| 胜负 | 每次积分变化限制在 `0..300`。双方均完成本帧后，若任一队积分为零或达到 `LastBattleFrame`，按最终比分定胜负。相等为平局，设 `Finished` 并最后输出 `MatchEnded`。 |

准备帧 `1..90` 只执行退场并推进帧号，帧末保持 `Prepare`。第 91 帧开始战斗。已结束的状态拒绝推进下一帧。`BattleEvent` 用只读值存放当前帧、座位、对象 ID 和结果，事件列表顺序就是重放对比顺序。拾取事件含种类、地面道具 ID，使用事件含种类和实际增加值，`BulletHit` 含子弹 ID、发射与受击座位、伤后血量和扣分，`MatchEnded` 含双方比分和结果。道具槽和比分由帧末状态投影到 HUD。

### 3.1 单槽道具阶段

```text
ResolvePickups(state, config, N, inputs, events):
    for seat in ascending seat order:
        if inputs[seat].UsePickupPressed and IsAliveAndPresent(seat):
            kind = player[seat].HeldPickup
            increase = ApplyPickupCapped(kind, seat)
            if increase > 0:
                player[seat].HeldPickup = None
                emit PickupUsed(N, seat, kind, increase)

    if N == state.NextPickupFrame:
        state.NextPickupFrame += config.Rules.PickupIntervalFrames
        freePoints = UnoccupiedPointsInPointIdOrder()
        if freePoints.Count > 0:
            rng = state.RandomState
            point = freePoints[NextBelow(ref rng, freePoints.Count)]
            kind = PickupKindFromIndex(NextBelow(ref rng, 2))
            state.RandomState = rng
            pickup = AppendPickup(AllocateObjectId(state), point, kind)
            emit PickupSpawned(N, pickup)

    for pickup in ascending pickup ID:
        if TryFindPickupWinner(pickup, out seat):
            player[seat].HeldPickup = pickup.Kind
            remove pickup
            emit PickupCollected(N, seat, pickup)
```

`ApplyPickupCapped` 对空槽返回 0。它对血量或积分使用有符号中间值计算夹取后的实际增量。`TryFindPickupWinner` 每次读取最新角色槽位，拾取其他道具不会安排一次额外的使用检查。

## 4. 子弹飞行和圆形扫掠

子弹在生成帧即飞行。对帧 `N`，已飞帧数为 `N - SpawnFrame + 1`。下一累计距离是 `min(RangeRaw, trunc(BulletSpeedRaw × 已飞帧数 / 30))`。线段起点取上一帧末子弹位置，新子弹取发射位置。终点为 `Origin + MulRaw(Direction, 累计距离)`，逐轴计算。先扫掠整个线段，之后才判定达到射程时移除。v1.0 的矩形边界限制角色脚底移动，子弹按敌人命中或射程终止。

```text
FlyAndResolveInBulletIdOrder(N):
    for bullet in ascending ID:
        p0 = bullet.Position
        distance = CumulativeDistance(bullet.SpawnFrame, N)
        p1 = bullet.Origin + DirectionTimesDistance(bullet.Direction, distance)
        if TryFindFirstHit(bullet, p0, p1, out victim):
            health = max(0, victim.Health - AttackDamage)
            scoreLoss = health == 0 ? LethalScoreLoss : HitScoreLoss
            ApplyHitAndAppendEvents(victim, health, scoreLoss, N)
            remove bullet
        else if distance == RangeRaw:
            remove bullet
        else:
            save p1 and distance
```

候选为处理当前子弹时仍存活、未退场的敌方角色。圆心为其当帧移动后脚底，合并半径 `R = FootRadiusRaw + BulletRadiusRaw`。用原始整数计算 `D = P1 − P0`、`M = P0 − C`、`a = D·D`、`b = M·D`、`c = M·M − R²`。同弹共用 `a` 和 `R²`。

| 筛选顺序 | 判定 |
| --- | --- |
| `c ≤ 0` | 起点已接触，命中，接触比例为 0。 |
| `a = 0` 或 `b ≥ 0` | 最近点是起点，筛除。 |
| `−b ≥ a` | 最近点是终点，`a + 2b + c ≤ 0` 时命中。 |
| 其余 | `Δ = b² − ac ≥ 0` 时命中，保存 `Δ`。 |

一名候选时直接选中。多名候选按首次接触比例量化值和座位号比较。起点接触取零，其余用 `((-b) × S − ceilSqrt(Δ × S²)) / a` 取整数商，终点分支需要时补算 `Δ`。多发子弹依序读取更新后的生命和退场状态，先被打死的目标即刻退出后续扫掠候选。在飞子弹通过冻结座位的阵营筛选敌人。


## 5. 地图、规则产物和版本冻结

### 5.1 Unity 编辑与导出

Unity 场景用显式标记声明矩形边界、六个座位出生点和道具点。边界可由两个世界 XY 角点指定。每个出生点明确配置 `Seat = 0..5`，每个道具点明确配置非零 `PointId`。点移动时保留 ID。导出器按座位号或点 ID 排序，场景层级、对象名称和运行时 `InstanceID` 无需参与编码。使用角色脚底锚点对应的位置，运行时视觉地图的世界坐标原点和比例与导出坐标对齐。

规则资产由 Unity Editor 编辑并导出。定点字段的可编辑来源使用不受区域设置影响的十进制文本，转换到原始整数后统一写入。两个运行时读取同一批产物。逻辑配置跨平台使用规范小端字节，Unity 可用 `TextAsset.bytes` 载入这些字节，服务端读部署目录文件。

### 5.2 运行时字节布局

| 产物 | 固定字段顺序 |
| --- | --- |
| 地图 `.bytes` | 4 字节 ASCII `BMAP`、`formatVersion:u16 = 1`、`MapId:u32`、`MapVersion:u32`、`BoundsMin` 与 `BoundsMax` 各一向量、按座位顺序六个出生点向量、`PointCount:u32`、按点 ID 升序的 `(PointId:u32, Position)`。 |
| 规则 `.bytes` | 4 字节 ASCII `BRUL`、`formatVersion:u16 = 1`、`RulesVersion:u32`，随后为下表列出的字段，按每行顺序编码。 |
| 发布清单 | 至少有 `SimulationVersion`、`MapId`、`MapVersion`、`RulesVersion`、地图和规则文件标识、两份完整文件的 SHA-256。客户端另用 `(MapId, MapVersion)` 解析场景资源键。 |

向量固定为 `XRaw:i64, YRaw:i64`。文件以首字段开始计算摘要。规范产物由一处导出并作为同次构建的发布输入，清单中同一个版本键绑定同一份摘要。地图内容发生变化时递增 `MapVersion`，规则参数变化时递增 `RulesVersion`，确定性算法或裁决顺序变化时递增 `SimulationVersion`。快照的字段或编码规则变化由 `StateSchemaVersion` 区分。

| 规则字段组 | 按组顺序存储的字段和 v1 数值 |
| --- | --- |
| 帧计时 `u32` | `TickRate = 30`、`PrepareFrames = 90`、`BattleFrames = 9000`、`FireCooldownFrames = 30`、`RespawnDelayFrames = 300`、`FirstPickupFrame = 240`、`PickupIntervalFrames = 150`。 |
| 生命与积分 `u32` | `MaxHealth = 10`、`AttackDamage = 1`、`InitialScore = 300`、`MaxScore = 300`、`HitScoreLoss = 1`、`LethalScoreLoss = 20`、`ScorePickupAmount = 10`、`HealthPickupAmount = 3`。 |
| 运动和半径 `i64` | `MoveSpeedRaw = 5S`、`BulletSpeedRaw = 10S`、`BulletRangeRaw = 8S`、`FootRadiusRaw = 858993459`、`BulletRadiusRaw = 343597383`、`PickupRadiusRaw = 2147483648`。 |
| 默认朝向 | `UpperFacing`、`LowerFacing` 各一个 Q32.32 向量。按地图约定上队朝下、下队朝上，v1 原始值为 `(0, −S)` 和 `(0, S)`。 |

### 5.3 校验与冻结

- 导出时检查矩形两轴 `min < max`，六座索引完整且各只出现一次。出生点、道具点需在闭区间内，使用量化后的坐标判定。道具点 ID 非零唯一，生产地图至少有一个道具点。重复导出相同内容应得到相同文件字节和摘要。
- 解析前检查 magic、格式版本、长度、键和摘要。读取列表前用剩余长度校验计数，检查末尾已读完。v1 固定 30 Hz 和已确认的帧计时。规则原始值为正，初始积分不超过上限，生命及积分上限可写入 `u16`，时间和状态计数器有足够范围。以宽整数核算最大移动步长、飞行射程、半径总和与地图最远坐标，保证 `Position + Step`、`Origin ± Range` 和相关缩窄能够用 `long` 表示。宽点积和平方根在缩窄前执行。
- Battle Root 收到 `CreateMatch` 后，按四元组查发布清单并比对产物摘要。校验通过后构造不可变配置，挂到本局 SubScene，再创建第 0 帧。不支持的模拟版本、缺失配置或损坏文件返回明确的创建失败原因。
- 客户端从快照状态头读取四元组，查本地同次发布清单并核验两份产物，再用已加载的 `BattleConfig` 校验和恢复状态。入场后只复用这份配置，连同第一次加载的版本键用于重连和在线恢复。缺失键、摘要不符或同局快照的配置键变更时报告配置不兼容。
- 当前开局和快照协议通过版本键关联配置，清单绑定摘要由构建和发布流程保证。发布前应比较双端实际打包的清单键和摘要，避免同一键被各端独立发布为不同内容。已经开始的对局继续持有其配置实例，后续对局可按新键创建。

## 6. 状态编码、哈希和重放

### 6.1 规范状态字节

`StateSchemaVersion = 2`。使用主设计既有顺序，小端写入每个标量，向量先 X 后 Y。下表长度可用于构建固定样本和验证解码边界。

| 区段 | 长度与字段顺序 |
| --- | --- |
| 头部 | **58 字节**。`Schema:u16`、`MatchId:i64`、配置四键各 `u32`、`CompletedFrame:i32`、`Phase:u8`、`Outcome:u8`、两个截止帧 `i32`、双方积分 `u16`、`RandomState:u32`、`NextPickupFrame:i32`、`NextObjectId:u32`、`RosterMask:u8`、`RetiredMask:u8`。 |
| 六座角色 | 每座 **44 字节**，依次为 `Team:u8`、位置、朝向、`Health:u16`、`NextFireFrame:i32`、`RespawnFrame:i32`、`HeldPickup:u8`。空座整条填零。退场位保留其角色记录及阵营，道具槽和复活计划填零。 |
| 在飞子弹 | `BulletCount:u32`，每条 **65 字节**。`Id:u32`、`ShooterSeat:u8`、`SpawnFrame:i32`、起点、位置、方向、`DistanceRaw:i64`。按 ID 升序。 |
| 场上道具 | `PickupCount:u32`，每条 **25 字节**。`Id:u32`、`PointId:u32`、`Kind:u8`、位置。按 ID 升序。 |

空集合下最小长度为 **330 字节**。解码校验完整长度、版本、枚举、帧区间、座位掩码和角色字段。道具数上限取地图点数，检查点 ID 和位置与冻结地图相符。子弹数上限可用 `参赛人数 × ceil(最大飞行帧数 / 冷却帧数)` 推导，v1 最大飞行帧数为 24。两个对象集合都校验 ID 严格递增、跨集合不冲突且小于 `NextObjectId`。子弹来源必须属于冻结座位，退场后发射者的在飞子弹仍可恢复。

帧末哈希为 `xxHash64(StateBytes, seed: 0)`。`BattleStateCodec.ComputeHash` 对规范编码字节计算，快照封套的 `MatchId`、`CompletedFrame` 必须同内层一致。接收后用同一哈希规则校验。快照用途、接收者座位、`RequestId` 和确认帧输入均按各自协议传输，标准状态字节本身进入哈希。输入通过执行结果影响状态，事件作为独立有序结果验收。

### 6.2 回放数据与验收流程

| 每份回放样本 | 内容 |
| --- | --- |
| 配置 | 地图和规则产物及清单摘要，用相同四元组加载。 |
| 起始快照 | `StateBytes`、`CompletedFrame` 和 `StateHash`。支持从第 0 帧连续回放，也支持在指定帧开始的边界用例。 |
| 确认输入序列 | 每条是 `FrameCommands` 的可读记录，包含连续帧号、退场掩码、六座实际采用的移动、瞄准、开火和使用道具输入。 |
| 预期结果 | 每帧的 `StateHash` 和按发生顺序排列的事件。边界帧附帧末字段断言，可选保存完整规范字节以定位差异。 |

服务端 .NET 与 Unity 目标构建对同一录制输入调用 `Step` 并逐帧比对。在检查点编码快照，再用新状态实例恢复，继续执行同一段后续输入。首次不一致时记录双方哈希、帧号、双方有序事件及首个不同字节的字段。一个六名玩家的 9090 帧样本验证比赛走到时限，可选用全无操作且生成点远离出生点的输入。会提前结束的样本按 `MatchEnded` 帧截止。边界样本可以由录制开局推演得出，也可手工构造有效的中间帧快照。预期值独立于待测的 `Step` 实现计算。

## 7. 边界样本

以下四条均从第 **240** 帧末推进第 **241** 帧。使用 `MatchId = 1`、配置键 `(1,1,1,1)` 和第 5 节的规则值。地图矩形为 `[-16,16] × [-16,16]`，六座出生点按 `(0,4),(2,4),(4,4),(0,-4),(2,-4),(4,-4)` 排列，道具点 `10` 在 `(0,0)`。参赛位为各行列出的座位，其余为空。未覆盖字段使用第 0 帧初始化值，将已完成帧设为 `240`、阶段设为 `Playing`、下一次生成帧设为 `390`、随机状态设为 `1`。`NextObjectId` 为当前最大对象 ID 加一。所有坐标表示世界单位，特意标出的 `Raw` 值按原始整数处理。

| 样本 | 初态与输入 | 第 241 帧期望 |
| --- | --- | --- |
| 同帧先用后捡 | 座位 0 位于 `(0,0)`、生命 6、槽内 `Health`。座位 3 在出生点。点 10 上有 ID 1 的 `Score`。本帧只有座位 0 按使用。 | 生命 9，槽变为 `Score`，场上道具清除。积分仍为 `300:300`。事件依次为 `PickupUsed(0, Health, +3)`、`PickupCollected(0, Score, 1)`。 |
| 并列拾取 | 座位 0 和 1 分别在 `(-0.5,0)`、`(0.5,0)`，槽均为空。座位 3 在出生点。点 10 上有 ID 1 的 `Health`，全员无操作。 | 两人都在拾取半径边界，座位 0 获得 `Health`，座位 1 为空。仅一个 `PickupCollected(0, Health, 1)`。追加变体让座位 0 槽满，座位 1 获得道具。 |
| 射程端点命中 | 座位 0 在 `(0,0)` 朝正 X，ID 1 的子弹从同位置朝正 X 发射，`SpawnFrame = 218`，角色 `NextFireFrame = 248`。帧 240 末距离为 `floor(10S × 23 / 30)`。座位 3 生命 10，脚底 `XRaw = 8S + 1202590842`，`YRaw = 0`。全员无操作。 | 第 24 个飞行帧到达 `8S`。子弹在终点恰好接触并命中，座位 3 血量为 9、下队积分为 299，子弹移除。若敌脚底再向外 1 raw，则到射程后移除且无命中。 |
| 同帧双方归零 | 座位 0 和 3 脚底分别在 `(0,0)`、`(0.875,0)`，相向朝正 X 和负 X，各 1 血，两队各 20 分。ID 1、2 为两座在第 240 帧从各自脚底发出的相向子弹，已有飞行距离为 `floor(10S / 30)`，两座 `NextFireFrame = 270`。全员无操作。 | ID 1 先击杀座位 3，其已发出的 ID 2 继续击杀座位 0。两队 0 分，双方 `RespawnFrame = 541`，子弹清空。事件顺序为命中 1、座位 3 死亡、命中 2、座位 0 死亡、`MatchEnded(Draw)`。 |

下表按第 6 节的字节布局对这些初态和预期末态独立编码，并计算种子为 0 的 xxHash64。数值用固定 16 位十六进制表示。

| 样本 | 第 240 帧末 | 第 241 帧末 |
| --- | --- | --- |
| 同帧先用后捡 | `afd097b6a7fc6792` | `61d858de5422b978` |
| 并列拾取 | `fed7ef9f6913c244` | `9dac1e00ccd16f27` |
| 射程端点命中 | `d84047110d9b7090` | `d4ea2503afe140e0` |
| 同帧双方归零 | `2d4ee2f31d4185f5` | `e82487ab79bbec9c` |

| 补充断言 | 通过条件 |
| --- | --- |
| 截断、归一化及随机拒绝采样 | 验证负数向零截断、斜向与符号对称。XorShift32 从种子 1 产生 `270369`、`67634689`、`2647435461`。验证单空闲点仍取一次点随机值，拒绝样本重取，所有点满时 RNG 和对象 ID 原值保持。 |
| 角色生命周期 | 验证第 90 帧无移动及开火，第 91 帧允许操作。死亡帧 `D` 到 `D+299` 无法使用，`D+300` 帧首复活，可在同帧开火并保留原道具。退场与复活同帧时退场先执行。 |
| 同帧道具与比分 | 满血或满分使用保留道具。两个同队座位争用积分上限，先处理较小座位，后一座按前者处理后的比分决定是否消费。空槽按键且当帧拾取时，道具保留在槽。 |
| 扫掠退化与顺序 | 覆盖起点重叠、线段零位移、内段相切、投影顺序与首次接触顺序不同、等接触比例按座位号、先死目标在后续子弹的候选中跳过。 |
| 字节与恢复 | 对四条边界样本分别在 240 帧快照恢复运行，核对状态和有序事件。覆盖非零 `HeldPickup`、剩余子弹、道具、随机状态与退场掩码的往返编码。篡改一字节、错误版本或追加尾部字节应被拒绝。 |
