# 玩家系统重构方案

## 目标

将 Gate 账户系统中属于同一玩家的账号投影、余额和当前会话状态收拢到 `GatePlayer`，由 `GateAccountComponent` 统一维护玩家集合。降低登录、顶号和断线清理逻辑的分散程度，同时保留必要的身份与并发不变量。

本次重构不改变房间和战斗状态的权威归属，也不改变现有登录协议及业务行为（除非另行确认）。

## 当前职责

`GateAccountComponent` / `GateAccountComponentSystem` 当前承担：

- 按账号名查找或创建账号，并读取金币余额。
- 维护玩家当前的 `SessionBinding`，处理重复登录、顶号和断线清理。
- 协调并发登录尝试，防止较早返回的数据库请求覆盖较新的会话。
- 缓存余额，并为登录与结算提供同一玩家粒度的互斥。
- 根据玩家的房间与待结算状态，组装登录后的入口视图。

房间成员（座位、准备状态、入房序号、待结算资格）由房间系统拥有；实时模拟状态（位置、生命、输入缓冲、战斗退场）由 Battle 拥有。

## 目标状态模型

```text
GateAccountComponent
└── Players: Dictionary<PlayerId, GatePlayer>
    ├── PlayerId / AccountName
    ├── Balance (余额及持久化版本)
    ├── CurrentBinding (当前会话及战斗路由)
    ├── SessionEpoch (当前绑定的单调代次)
    └── BalanceLock (登录余额读取与结算共用)
```

使用 `Dictionary<long, GatePlayer>` 按 `PlayerId` 索引，而不是普通列表。若之后要按账号名快速查找，再基于实际需要增加索引；索引只能是派生查找结构，不能成为第二份可独立修改的玩家事实来源。

命名建议为 `GatePlayer` 或 `PlayerRuntime`，避免与战斗模拟中的 `PlayerState` 混淆。

### `GatePlayer` 接口草案

```csharp
public sealed class GatePlayer
{
    public long PlayerId { get; }
    public string AccountName { get; }
    public AccountBalance Balance { get; }
    public bool IsOnline { get; }
    public ulong SessionEpoch { get; }

    public bool IsCurrentSession(Session session);
    public bool TryGetBinding(out SessionBinding binding);

    // 仅由 Gate 账号系统调用；绑定递增代次并返回新的会话标识。
    internal SessionStamp AttachSession(Session session);

    // 只有标识与当前绑定匹配时才清理，避免旧连接的迟到回调清除新连接。
    internal bool DetachSession(SessionStamp stamp);

    // 登录与结算必须使用这个玩家对象上的同一把锁。
    internal SemaphoreSlim BalanceLock { get; }

    internal void UpdateBalance(AccountBalance balance);
}
```

具体字段可按现有类型实现：当前的 `SessionBinding` / `SessionStamp` 可继续使用。优先让绑定对象成为当前会话与路由信息的唯一来源，不要在 `GatePlayer` 再复制一份可写的会话地址、输入地址或对局 ID。

### `GateAccountComponent` 接口草案

```csharp
public sealed class GateAccountComponent : Entity
{
    public IReadOnlyDictionary<long, GatePlayer> Players { get; }

    internal bool TryGetPlayer(long playerId, out GatePlayer player);
    internal FTask<GatePlayer> GetOrCreatePlayerAsync(string accountName);
}
```

`Players` 的实际可变字典应由组件系统封装管理；调用方通过查找和专用方法操作，不直接替换玩家对象或修改集合。

### 系统入口草案

```csharp
public static class GateAccountComponentSystem
{
    public static async FTask<LoginResult> LoginAsync(
        this GateAccountComponent accounts,
        Session session,
        string accountName);

    public static bool TryGetCurrentPlayer(
        this GateAccountComponent accounts,
        Session session,
        out GatePlayer player);

    public static void OnSessionDisposed(
        this GateAccountComponent accounts,
        SessionStamp stamp);
}
```

`TryGetCurrentPlayer` 应核对会话标签中的玩家 ID 和完整会话标识，并确认当前绑定仍指向同一连接。断线处理只调用 `GatePlayer.DetachSession`；旧会话标识不匹配时不做任何清理。

## 并发登录与重连策略

### 推荐的首轮简化：按账号串行登录

首次登录时还没有 `PlayerId`，因此单靠 `GatePlayer.SessionEpoch` 无法协调账号查找/创建之前的并发请求。建议在查找或创建账号之前，按规范化后的账号名获取登录互斥；同一账号的登录串行，不同账号仍可并行。进入临界区后查找/创建账号、获取 `GatePlayer`、读取余额并绑定会话。

串行化后可评估移除 `InFlight`、`LatestBinding`、`NextAttempt` 及会话标签上的登录尝试状态，但前提是它们已不再承担其他用途，并且对应的行为测试通过。账号名校验、当前会话认证、顶号通知和迟到断线保护仍需保留。

**语义选择：**这种方案按实际进入临界区的顺序处理登录，不保证“最后发起请求的一定获胜”，因为异步锁不一定承诺请求发起顺序。如果产品必须维持“最后发起的登录优先”，则应在账号名层面（拿到 `PlayerId` 之前）保留一个代次/请求序号，数据库操作完成后仅允许最新代次绑定；不要试图只用玩家级会话代次替代它。

### 会话代次、顶号和断线

- 每次将新连接附加到 `GatePlayer` 时递增 `SessionEpoch`，并把该代次写入 `SessionStamp`。
- 顶号时替换当前绑定，使用旧绑定的标识撤销其 Battle 路由，再按现有 UX 发送顶号通知并关闭旧连接。
- 重连时沿用同一个 `GatePlayer`，为新连接创建新代次；由现有恢复流程更新 Battle 路由。
- 断线回调携带连接销毁时捕获的旧 `SessionStamp`。只有它和 `GatePlayer` 当前绑定完整匹配时才能清除绑定。
- Battle 仍在帧边界安装/撤销路由，并拒绝旧代次输入。本次重构不移除这些跨场景有效性保障。

余额锁与会话生命周期互相独立：断线或顶号不应替换余额锁，否则登录与结算可能在不同锁上并发修改同一玩家余额。

## 状态边界

| 状态 | 权威归属 | `GatePlayer` 是否持有 |
| --- | --- | --- |
| 玩家 ID、账号名 | Gate / 持久化账号 | 是 |
| 余额与余额版本投影 | Gate，持久化由数据库负责 | 是 |
| 当前会话与 Gate 战斗路由 | Gate | 是 |
| 余额互斥 | Gate 玩家运行态 | 是 |
| 房间、座位、准备状态、入房序号 | Gate 房间系统 | 否 |
| 待结算成员资格 | 房间/结算流程 | 否 |
| 战斗位置、生命、输入及复活 | Battle 模拟状态 | 否 |

`GatePlayer` 可以通过 ID/绑定携带跨系统路由所需信息，但不要复制房间或 Battle 的权威状态。

## 迁移计划

1. **记录不变量与现有行为**：覆盖首次登录、同账号重复登录、顶号、旧会话迟到断开、掉线后房间/对局恢复，以及登录与结算并发读写余额。
2. **引入 `GatePlayer`**：添加玩家类和 `Players` 字典，先明确字段与方法；不要在本阶段同时改并发策略。
3. **迁移会话与余额数据**：将 `Current`、`Balances` 及余额锁合并进玩家对象。同步迁移所有读写方，尤其是结算存储路径，确保同一玩家始终使用同一个锁和余额投影。
4. **集中会话操作**：登录、当前连接检查、顶号和断线清理统一调用 `GatePlayer` 方法；不让其他系统直接改其内部绑定。
5. **简化登录并发流程**：在确认需要的顺序语义后，采用账号级串行登录，或保留账号级代次实现“最后发起优先”。之后才删除旧的尝试计数与映射。
6. **删除兼容状态并验证**：搜索所有旧字段引用，移除重复状态；运行目标测试及构建，检查协议和房间/Battle 行为未发生非预期变化。

## 验收条件

- 每个在线/曾登录玩家在 Gate 中只有一个 `GatePlayer` 实例和一份权威余额投影。
- 同一账号并发登录遵循文档选定的先后语义；不同账号登录不被全局锁串行化。
- 旧会话不能执行当前玩家请求，也不能通过迟到断线回调清除新会话。
- 顶号与断线后的房间保留、重连入口及 Battle 路由恢复行为符合现状。
- 登录余额读取与结算更新使用同一个 `GatePlayer.BalanceLock`。
- 房间和 Battle 仍各自持有其权威状态；没有新增重复可写投影。
- 旧 `Current`、`Balances`、`BalanceLocks` 及已废弃的登录 bookkeeping 不再被调用方引用。

## 暂不纳入

- 清理离线玩家对象及其余额缓存的回收策略。
- 修改账号认证方式或引入密码/令牌。
- 改变房间、比赛结算和 Battle 模拟数据模型。
- 删除 Battle 的版本检查、帧边界控制或快照校验。
