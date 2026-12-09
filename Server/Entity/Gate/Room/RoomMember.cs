namespace Game.Server.Gate;

/// <summary>玩家在当前房间的状态，保存座位、准备位和待结算局。</summary>
public sealed class RoomMember
{
    public required long PlayerId;
    public required string AccountName;
    /// <summary>-1 表示观众席，0 至 5 表示可参赛座位。</summary>
    public int Seat = -1;
    public bool Ready;
    /// <summary>为 0 时无需确认结算，否则记录此成员尚未关闭的对局。</summary>
    public long PendingSettlementMatchId;
}
