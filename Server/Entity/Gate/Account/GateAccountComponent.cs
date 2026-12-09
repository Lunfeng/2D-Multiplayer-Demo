using Fantasy.Entitas;

namespace Game.Server.Gate;

/// <summary>Gate Scene 的账号和会话状态，同一场景负责登记、撤销及余额投影。</summary>
public sealed class GateAccountComponent : Entity
{
    /// <summary>签发的会话版本从 1 开始，0 表示未绑定。</summary>
    public ulong NextVersion = 1;
    /// <summary>在查库前分配登录尝试序号。较早返回的请求不能覆盖已提交的更高序号。</summary>
    public ulong NextAttempt = 1;
    /// <summary>账号与结算存储初始化成功后置为真，启动期间用它拒绝登录。</summary>
    public bool Ready;
    private readonly Dictionary<long, GatePlayer> _players = new();

    public bool TryGetPlayer(long playerId, out GatePlayer player)
        => _players.TryGetValue(playerId, out player);

    public GatePlayer GetOrCreatePlayer(long playerId)
    {
        if (!_players.TryGetValue(playerId, out var player))
        {
            player = new GatePlayer(playerId);
            _players.Add(playerId, player);
        }

        return player;
    }
}
