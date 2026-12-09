namespace Game.Network
{
    /// <summary>联机业务返回码。49001 由客户端等待期限产生。</summary>
    public enum GameError : uint
    {
        None = 0,
        NotAuthenticated = 41001,
        SessionReplaced,
        InvalidAccount,
        GateNotReady,
        DatabaseUnavailable,
        InvalidRequest,
        RequestConflict,
        RoomNotFound,
        RoomFull,
        RoomContextChanged,
        AlreadyInRoom,
        SeatOccupied,
        StaleRoomRevision,
        InvalidSeat,
        NotSeated,
        NotRoomHost,
        RoomUnavailable,
        SettlementPending,
        StartConditions,
        MatchConflict,
        MatchUnavailable,
        ConnectionLost,
        /// <summary>本地等待期限已到，连接仍可用于重试。</summary>
        RequestTimedOut = 49001
    }

    /// <summary>Gate 公布的房间阶段，控制选座、准备、开局及重连。</summary>
    public enum RoomPhase : uint { Waiting = 1, Starting, InMatch }
    /// <summary>Gate 登录成功时指示的页面。</summary>
    public enum EntryPage : uint { Lobby = 1, Room, Settlement }
}
