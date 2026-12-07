# 2D Multiplayer Demo

一款用 Unity 和 Fantasy 实现的俯视角 2D 联机对战游戏。蓝红两队各 1–3 人，靠移动、瞄准和道具争夺积分。至少需要两名玩家才能开局。

## 启动和发布服务端

在 Windows x64 上安装 **.NET 9 SDK**，在仓库根目录运行：

```powershell
.\publish-server.cmd
.\start-server.cmd
```

1. **打包。** `publish-server.cmd` 将服务端及其 .NET 运行时、`Fantasy.config`、战斗配置、启动脚本和 MongoDB 工具一起输出到 `Build\Server`。首次打包会下载并校验 MongoDB，后续使用缓存。
2. **本机启动。** 根目录的 `start-server.cmd` 会调用 `Build\Server\start-server.cmd`。看到 `Gate account and room services are ready.` 后，客户端可以连接 `127.0.0.1:8081`（KCP / UDP）。
3. **发布到另一台机器。** 复制整个 `Build\Server` 目录。目标 Windows x64 机器不需要另装 .NET Runtime；在复制好的目录里运行 `start-server.cmd`。服务器供其他电脑连接时，先按下文的局域网配置更新服务端和客户端地址。

默认配置下，启动脚本使用发布目录内的 `MongoDB` 工具启动或复用副本集 `multiplayer-demo`。首次启动会初始化副本集，等它可写后再启动 Fantasy。账号和金币数据保存在 `%LOCALAPPDATA%\2DMultiplayerDemo\mongo`。关闭游戏服务端后，MongoDB 仍在后台运行。

## 使用和发布客户端

### 在 Unity 内运行

1. 在 Unity Hub 用 **Unity 2022.3.58f1** 打开 `Client/2D Multiplayer Demo`。
2. 打开 `Assets/Game/Scenes/Boot.unity`。在层级面板选中 `Boot` 对象，确认 `AppFlowController` 的 **Endpoint**。服务端和客户端在同一台电脑时使用 `127.0.0.1:8081`。
3. 启动服务端后，点击 Unity 的 **Play**，输入账号名登录。首次登录会自动创建账号，无需密码。

### 构建 Windows 客户端

1. 在 Unity 里打开 **File → Build Settings**，选择 Windows x64，确认 `Boot` 排在场景列表第一位，`DemoArena` 也已启用。
2. 点击 **Build**，将可执行文件输出为 `Build\Windows\2D Multiplayer Demo.exe`。
3. 发布时复制整个 `Build\Windows` 目录。玩家双击其中的 `2D Multiplayer Demo.exe` 启动，在 Windows 上可以直接运行构建产物。

本机联机可以打开两次构建出的客户端，也可以同时运行一个客户端和 Unity Play Mode。使用两个不同账号登录，同一账号再次登录会替换旧连接。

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

1. 修改服务端的 [Fantasy.config](Server/Main/Fantasy.config)，将 `outerIP` 和 `outerBindIP` 设为服务器的局域网 IP。重新发布并在服务器防火墙允许 **UDP 8081**。
2. 在 Unity 的 `Boot` 场景，把 `AppFlowController` 的 **Endpoint** 改为服务器的局域网地址，例如 `192.168.1.20:8081`。保存场景、重新构建客户端，再把客户端目录发给玩家。

## 手动启动服务端

### 1. 启动 MongoDB

以系统 `PATH` 中的 `mongod` 和 `mongosh` 为例。也可以使用 `Build\Server\MongoDB` 里的同名程序。

在一个 PowerShell 窗口执行以下命令，并保持窗口运行。再次启动时沿用同一个数据目录。

```powershell
$dataDir = Join-Path $env:LOCALAPPDATA '2DMultiplayerDemo\mongo'
New-Item -ItemType Directory -Path $dataDir -Force | Out-Null
mongod --dbpath "$dataDir" --bind_ip localhost --port 27028 --replSet multiplayer-demo
```

首次使用该数据目录时，另开一个窗口运行第一条命令初始化副本集。以后启动时直接执行第二条，等它返回 `true`。

```powershell
mongosh 'mongodb://127.0.0.1:27028/?directConnection=true' --eval "rs.initiate({_id:'multiplayer-demo',members:[{_id:0,host:'localhost:27028'}]})"
mongosh 'mongodb://127.0.0.1:27028/?directConnection=true' --eval 'db.hello().isWritablePrimary'
```

### 2. 启动 Fantasy

从源码调试时，在仓库根目录执行：

```powershell
dotnet run --project Server/Main/Main.csproj -c Release -- -m Develop
```

运行已发布的服务端时，在 `Build\Server` 目录执行：

```powershell
.\Server.Main.exe -m Release --pid 1
```

如果配置指向其他 MongoDB，用发布目录内的 `Fantasy.config` 设置连接地址，并先确认该数据库已运行且支持事务。

## 许可证

[MIT](LICENSE)
