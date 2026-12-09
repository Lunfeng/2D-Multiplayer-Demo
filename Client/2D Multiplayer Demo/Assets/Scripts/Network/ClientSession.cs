using Fantasy;
using System;
using System.Threading.Tasks;
using Game.Client;

namespace Game.Network
{
    public sealed class ClientSession : IDisposable
    {
        public GameConnection Connection { get; } = new();

        /// <summary>连接服务器并提交账号登录，连接失败时返回对应错误。</summary>
        public async Task<Reply<LoginData>> LoginAsync(string account)
        {
            if (!await Connection.Connect())
                return new Reply<LoginData>(GameError.ConnectionLost);

            return await Login(account);
        }

        /// <summary>断开当前网络连接。</summary>
        public void Disconnect() => Connection.Disconnect();

        /// <summary>释放客户端会话持有的网络连接。</summary>
        public void Dispose() => Connection.Dispose();



        /// <summary>把本地帧输入编码为战斗消息并尝试发给服务器。</summary>
        public bool SendInput(long id, in FrameInput input)
        {
            var message = new C2B_BattleInput
            {
                MatchId = id,
                Input = NetMessageProcessor.Pack(input)
            };

            return Connection.TrySend(message);
        }


        /// <summary>登录账号并复制入口、身份、余额及可能附带的房间和结算。</summary>
        private Task<Reply<LoginData>> Login(string account)
        {
            return Connection.Call<C2G_LoginRequest, G2C_LoginResponse, LoginData>(
                new C2G_LoginRequest
                {
                    AccountName = account
                },
                NetMessageProcessor.CopyLogin);
        }

        /// <summary>请求创建房间，并把回包转换为客户端房间投影。</summary>
        public Task<Reply<RoomData>> Create()
        {
            return Connection.Call<C2G_CreateRoomRequest, G2C_CreateRoomResponse, RoomData>(
                new C2G_CreateRoomRequest(),
                reply => NetMessageProcessor.CopyRoom(reply.Room));
        }

        /// <summary>按房间号请求加入房间，并返回房间投影。</summary>
        public Task<Reply<RoomData>> Join(int code)
        {
            return Connection.Call<C2G_JoinRoomRequest, G2C_JoinRoomResponse, RoomData>(
                new C2G_JoinRoomRequest
                {
                    RoomNo = code
                },
                reply => NetMessageProcessor.CopyRoom(reply.Room));
        }

        /// <summary>向指定房间提交选座请求。</summary>
        public Task<Reply<RoomData>> Seat(long roomId, int seat)
            => Connection.Call<C2G_SelectSeatRequest, G2C_SelectSeatResponse, RoomData>(
                new C2G_SelectSeatRequest { RoomId = roomId, Seat = seat }, reply => NetMessageProcessor.CopyRoom(reply.Room));

        /// <summary>向指定房间提交准备或取消准备请求。</summary>
        public Task<Reply<RoomData>> Ready(long roomId, bool ready)
            => Connection.Call<C2G_SetReadyRequest, G2C_SetReadyResponse, RoomData>(
                new C2G_SetReadyRequest { RoomId = roomId, Ready = ready }, reply => NetMessageProcessor.CopyRoom(reply.Room));

        /// <summary>请求离开指定房间，并返回服务端确认的房间编号。</summary>
        public Task<Reply<long>> Leave(long roomId)
        {
            return Connection.Call<C2G_LeaveRoomRequest, G2C_LeaveRoomResponse, long>(
                new C2G_LeaveRoomRequest
                {
                    RoomId = roomId
                },
                reply => reply.RoomId);
        }

        /// <summary>提交关闭指定房间与对局的结算，复制当前房间投影。</summary>
        public Task<Reply<RoomData>> CloseSettlement(long room, long match)
        {
            return Connection.Call<C2G_CloseSettlementRequest, G2C_CloseSettlementResponse, RoomData>(
                new C2G_CloseSettlementRequest
                {
                    RoomId = room,
                    MatchId = match
                },
                reply => NetMessageProcessor.CopyRoom(reply.Room));
        }

        /// <summary>按当前房间 ID 和版本提交开局。</summary>
        public Task<Reply<long>> StartMatch(RoomData room)
        {
            return Connection.Call<C2G_StartMatchRequest, G2C_StartMatchResponse, long>(
                new C2G_StartMatchRequest
                {
                    RoomId = room.Id,
                    ExpectedRevision = room.Revision
                },
                reply => reply.MatchId);
        }

        /// <summary>提交手动重连。</summary>
        public Task<Reply<ulong>> Resume(long match, ulong request)
        {
            return Connection.Call<C2G_ResumeBattleRequest, G2C_ResumeBattleResponse, ulong>(
                new C2G_ResumeBattleRequest
                {
                    MatchId = match,
                    RequestId = request
                },
                reply => reply.RequestId);
        }
    }
}
