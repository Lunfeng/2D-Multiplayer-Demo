namespace Game.Network
{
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
        ConnectionLost
    }

    public enum RoomPhase : uint { Waiting = 1, Starting, InMatch }
    public enum EntryPage : uint { Lobby = 1, Room, Settlement }
}
