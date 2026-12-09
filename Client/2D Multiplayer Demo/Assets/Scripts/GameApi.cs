using System.Threading.Tasks;
using Fantasy;

namespace Game.Network
{
    /// <summary>将客户端业务请求映射为 Fantasy 消息。</summary>
    public sealed class GameApi
    {
        private readonly GameConnection _connection;

        internal GameApi(GameConnection connection) => _connection = connection;

        /// <summary>按当前房间 ID 和版本提交开局。</summary>
        public Task<Reply<(long Match, ulong Revision, uint Status)>> StartMatch(RoomData room)
            => _connection.Call<C2G_StartMatchRequest, G2C_StartMatchResponse, (long, ulong, uint)>(
                new C2G_StartMatchRequest { RoomId = room.Id, ExpectedRevision = room.Revision },
                reply => (reply.MatchId, reply.RoomRevision, reply.StartStatus));

        /// <summary>提交手动重连，回包确认当前对局和请求 ID。</summary>
        public Task<Reply<(long Match, ulong Request)>> Resume(long match, ulong request)
            => _connection.Call<C2G_ResumeBattleRequest, G2C_ResumeBattleResponse, (long, ulong)>(
                new C2G_ResumeBattleRequest { MatchId = match, RequestId = request }, reply => (reply.MatchId, reply.RequestId));

        /// <summary>提交关闭指定房间与对局的结算，复制当前房间投影。</summary>
        public Task<Reply<(long Match, RoomData Room)>> CloseSettlement(long room, long match)
            => _connection.Call<C2G_CloseSettlementRequest, G2C_CloseSettlementResponse, (long, RoomData)>(
                new C2G_CloseSettlementRequest { RoomId = room, MatchId = match },
                reply => (reply.MatchId, ClientProtocol.CopyRoom(reply.Room)));

        public bool SendInput(long id, in FrameInput input) => _connection.TrySend(new C2B_BattleInput
            { MatchId = id, Input = BattleWire.Pack(input) });

        /// <summary>登录账号并复制入口、身份、余额及可能附带的房间和结算。</summary>
        public Task<Reply<LoginData>> Login(string account)
            => _connection.Call<C2G_LoginRequest, G2C_LoginResponse, LoginData>(new C2G_LoginRequest { AccountName = account },
                ClientProtocol.CopyLogin);

        public Task<Reply<RoomData>> Create()
            => _connection.Call<C2G_CreateRoomRequest, G2C_CreateRoomResponse, RoomData>(new C2G_CreateRoomRequest(), reply => ClientProtocol.CopyRoom(reply.Room));

        public Task<Reply<RoomData>> Join(int code)
            => _connection.Call<C2G_JoinRoomRequest, G2C_JoinRoomResponse, RoomData>(
                new C2G_JoinRoomRequest { RoomNo = code }, reply => ClientProtocol.CopyRoom(reply.Room));

        public Task<Reply<RoomData>> Seat(long roomId, int seat)
            => _connection.Call<C2G_SelectSeatRequest, G2C_SelectSeatResponse, RoomData>(
                new C2G_SelectSeatRequest { RoomId = roomId, Seat = seat }, reply => ClientProtocol.CopyRoom(reply.Room));

        public Task<Reply<RoomData>> Ready(long roomId, bool ready)
            => _connection.Call<C2G_SetReadyRequest, G2C_SetReadyResponse, RoomData>(
                new C2G_SetReadyRequest { RoomId = roomId, Ready = ready }, reply => ClientProtocol.CopyRoom(reply.Room));

        public Task<Reply<long>> Leave(long roomId)
            => _connection.Call<C2G_LeaveRoomRequest, G2C_LeaveRoomResponse, long>(
                new C2G_LeaveRoomRequest { RoomId = roomId }, reply => reply.RoomId);
    }
}
