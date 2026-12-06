# 2D Multiplayer Demo

一款用 Unity 和 Fantasy 实现的俯视角 2D 联机对战游戏。蓝红两队各 1–3 人，靠移动、瞄准和道具争夺积分。至少需要两名玩家才能开局。

## 本机启动

需要 Unity **2022.3.58f1**、**.NET 9 SDK**、**MongoDB Server** 和 **mongosh**。下面的 MongoDB 命令适用于 PowerShell。

### 1. 启动 MongoDB

结算使用 MongoDB 事务，因此本机也需要启动副本集。首次运行时，先在一个终端执行以下命令并保持它运行。

```powershell
New-Item -ItemType Directory -Path "$env:LOCALAPPDATA/2DMultiplayerDemo/mongo" -Force | Out-Null
mongod --dbpath "$env:LOCALAPPDATA/2DMultiplayerDemo/mongo" --bind_ip localhost --port 27028 --replSet multiplayer-demo
```

在另一个终端初始化一次副本集。

```powershell
mongosh "mongodb://127.0.0.1:27028/?directConnection=true" --eval 'rs.initiate({_id:"multiplayer-demo",members:[{_id:0,host:"localhost:27028"}]})'
mongosh "mongodb://127.0.0.1:27028/?directConnection=true" --eval 'db.hello().isWritablePrimary'
```

等第二条命令返回 `true` 后再启动服务端。以后使用同一数据目录时，只需启动 `mongod`。

### 2. 启动游戏服务端

在仓库根目录运行以下命令。客户端默认连接 `127.0.0.1:20000`（KCP / UDP），数据库连接在 [Fantasy.config](Server/Main/Fantasy.config) 中配置。

```powershell
dotnet run --project Server/Main/Main.csproj -c Release -- -m Develop
```

### 3. 打开两个客户端

1. 在 Unity Hub 中打开 `Client/2D Multiplayer Demo`，打开场景 `Assets/Game/Scenes/Boot.unity`，点击 **Play**。
2. 在 **File → Build Settings** 中选择 **Windows, Mac, Linux → Windows**，构建到一个新目录。场景列表中 `Boot` 应排在第一位，`DemoArena` 应启用。
3. 同时打开 Unity Play Mode 和一个构建出的客户端，或启动两次构建出的游戏。两个客户端分别用不同账号登录。首次登录时自动创建账号，无需密码。同一账号再次登录会替换旧连接。

## 开一局

1. 一名玩家点击 **创建房间**，另一名玩家用房间号 **进入房间**。
2. 两人各选一个不同队伍的座位。普通成员点击 **准备**，房主点击 **开始游戏**。
3. 倒计时 3 秒后开打。比赛最多 5 分钟。

| 操作 | 按键 |
| --- | --- |
| 移动 | `W`、`A`、`S`、`D` |
| 瞄准 | 移动鼠标 |
| 开火 | 单击或按住鼠标左键 |
| 使用道具 | `E` |

靠近道具会在槽位空闲时自动拾取。生命道具回复 3 点生命，积分道具为本队恢复 10 分。角色死亡后 10 秒复活。

双方以 300 分开场。打中敌人扣对方 1 分，致死一击扣 20 分。一方归零或时间到时结束，积分较高的一方获胜，同分为平局。胜、负、平分别奖励 10、2、5 金币。关闭结算页后可以在原房间准备下一局。

意外掉线后，用原账号重新登录并在房间页选择 **重连对局**。主动退出房间会结束本局的参赛资格。

## 局域网联机

在服务端的 [Fantasy.config](Server/Main/Fantasy.config) 中，把 `outerIP` 和 `outerBindIP` 改为服务器的局域网 IP，并在防火墙允许 **UDP 20000**。在客户端的 `Boot` 场景中，把 `AppFlowController` 的 **Endpoint** 改为 `服务器局域网IP:20000`，保存后重新构建客户端。

## 许可证

[MIT](LICENSE)
