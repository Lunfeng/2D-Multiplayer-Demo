using System.Runtime.CompilerServices;
using Fantasy;
using Fantasy.Async;
using Fantasy.Network;
using System.Collections.Generic;
#pragma warning disable CS8618
namespace Fantasy
{
   public static class NetworkProtocolHelper
   {
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void C2B_BattleInput(this Session session, C2B_BattleInput C2B_BattleInput_message)
		{
			session.Send(C2B_BattleInput_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void C2B_BattleInput(this Session session, long matchId, int targetFrame, uint inputSequence, BattleFrameInput input)
		{
			using var C2B_BattleInput_message = Fantasy.C2B_BattleInput.Create();
			C2B_BattleInput_message.MatchId = matchId;
			C2B_BattleInput_message.TargetFrame = targetFrame;
			C2B_BattleInput_message.InputSequence = inputSequence;
			C2B_BattleInput_message.Input = input;
			session.Send(C2B_BattleInput_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void B2C_BattleFrame(this Session session, B2C_BattleFrame B2C_BattleFrame_message)
		{
			session.Send(B2C_BattleFrame_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void B2C_BattleFrame(this Session session, long matchId, int frame, uint retiredThisFrameMask, List<BattleFrameInput> inputs, ulong stateHash)
		{
			using var B2C_BattleFrame_message = Fantasy.B2C_BattleFrame.Create();
			B2C_BattleFrame_message.MatchId = matchId;
			B2C_BattleFrame_message.Frame = frame;
			B2C_BattleFrame_message.RetiredThisFrameMask = retiredThisFrameMask;
			B2C_BattleFrame_message.Inputs = inputs;
			B2C_BattleFrame_message.StateHash = stateHash;
			session.Send(B2C_BattleFrame_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void B2C_BattleSnapshot(this Session session, B2C_BattleSnapshot B2C_BattleSnapshot_message)
		{
			session.Send(B2C_BattleSnapshot_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void B2C_BattleSnapshot(this Session session, long matchId, int completedFrame, ulong stateHash, uint purpose, ulong requestId, uint localSeat, byte[] stateBytes)
		{
			using var B2C_BattleSnapshot_message = Fantasy.B2C_BattleSnapshot.Create();
			B2C_BattleSnapshot_message.MatchId = matchId;
			B2C_BattleSnapshot_message.CompletedFrame = completedFrame;
			B2C_BattleSnapshot_message.StateHash = stateHash;
			B2C_BattleSnapshot_message.Purpose = purpose;
			B2C_BattleSnapshot_message.RequestId = requestId;
			B2C_BattleSnapshot_message.LocalSeat = localSeat;
			B2C_BattleSnapshot_message.StateBytes = stateBytes;
			session.Send(B2C_BattleSnapshot_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_ResumeBattleResponse> C2G_ResumeBattleRequest(this Session session, C2G_ResumeBattleRequest C2G_ResumeBattleRequest_request)
		{
			return (G2C_ResumeBattleResponse)await session.Call(C2G_ResumeBattleRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_ResumeBattleResponse> C2G_ResumeBattleRequest(this Session session, long matchId, ulong requestId)
		{
			using var C2G_ResumeBattleRequest_request = Fantasy.C2G_ResumeBattleRequest.Create();
			C2G_ResumeBattleRequest_request.MatchId = matchId;
			C2G_ResumeBattleRequest_request.RequestId = requestId;
			return (G2C_ResumeBattleResponse)await session.Call(C2G_ResumeBattleRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_GetBattleSnapshotResponse> C2G_GetBattleSnapshotRequest(this Session session, C2G_GetBattleSnapshotRequest C2G_GetBattleSnapshotRequest_request)
		{
			return (G2C_GetBattleSnapshotResponse)await session.Call(C2G_GetBattleSnapshotRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_GetBattleSnapshotResponse> C2G_GetBattleSnapshotRequest(this Session session, long matchId, ulong requestId, int lastVerifiedFrame)
		{
			using var C2G_GetBattleSnapshotRequest_request = Fantasy.C2G_GetBattleSnapshotRequest.Create();
			C2G_GetBattleSnapshotRequest_request.MatchId = matchId;
			C2G_GetBattleSnapshotRequest_request.RequestId = requestId;
			C2G_GetBattleSnapshotRequest_request.LastVerifiedFrame = lastVerifiedFrame;
			return (G2C_GetBattleSnapshotResponse)await session.Call(C2G_GetBattleSnapshotRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_LoginResponse> C2G_LoginRequest(this Session session, C2G_LoginRequest C2G_LoginRequest_request)
		{
			return (G2C_LoginResponse)await session.Call(C2G_LoginRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_LoginResponse> C2G_LoginRequest(this Session session, string accountName)
		{
			using var C2G_LoginRequest_request = Fantasy.C2G_LoginRequest.Create();
			C2G_LoginRequest_request.AccountName = accountName;
			return (G2C_LoginResponse)await session.Call(C2G_LoginRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_CreateRoomResponse> C2G_CreateRoomRequest(this Session session, C2G_CreateRoomRequest C2G_CreateRoomRequest_request)
		{
			return (G2C_CreateRoomResponse)await session.Call(C2G_CreateRoomRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_CreateRoomResponse> C2G_CreateRoomRequest(this Session session, ulong requestId)
		{
			using var C2G_CreateRoomRequest_request = Fantasy.C2G_CreateRoomRequest.Create();
			C2G_CreateRoomRequest_request.RequestId = requestId;
			return (G2C_CreateRoomResponse)await session.Call(C2G_CreateRoomRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_JoinRoomResponse> C2G_JoinRoomRequest(this Session session, C2G_JoinRoomRequest C2G_JoinRoomRequest_request)
		{
			return (G2C_JoinRoomResponse)await session.Call(C2G_JoinRoomRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_JoinRoomResponse> C2G_JoinRoomRequest(this Session session, ulong requestId, int roomNo)
		{
			using var C2G_JoinRoomRequest_request = Fantasy.C2G_JoinRoomRequest.Create();
			C2G_JoinRoomRequest_request.RequestId = requestId;
			C2G_JoinRoomRequest_request.RoomNo = roomNo;
			return (G2C_JoinRoomResponse)await session.Call(C2G_JoinRoomRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_SelectSeatResponse> C2G_SelectSeatRequest(this Session session, C2G_SelectSeatRequest C2G_SelectSeatRequest_request)
		{
			return (G2C_SelectSeatResponse)await session.Call(C2G_SelectSeatRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_SelectSeatResponse> C2G_SelectSeatRequest(this Session session, long roomId, ulong requestId, int seat, uint joinOrder, ulong expectedRevision)
		{
			using var C2G_SelectSeatRequest_request = Fantasy.C2G_SelectSeatRequest.Create();
			C2G_SelectSeatRequest_request.RoomId = roomId;
			C2G_SelectSeatRequest_request.RequestId = requestId;
			C2G_SelectSeatRequest_request.Seat = seat;
			C2G_SelectSeatRequest_request.JoinOrder = joinOrder;
			C2G_SelectSeatRequest_request.ExpectedRevision = expectedRevision;
			return (G2C_SelectSeatResponse)await session.Call(C2G_SelectSeatRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_SetReadyResponse> C2G_SetReadyRequest(this Session session, C2G_SetReadyRequest C2G_SetReadyRequest_request)
		{
			return (G2C_SetReadyResponse)await session.Call(C2G_SetReadyRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_SetReadyResponse> C2G_SetReadyRequest(this Session session, long roomId, ulong requestId, bool ready, uint joinOrder, ulong expectedRevision)
		{
			using var C2G_SetReadyRequest_request = Fantasy.C2G_SetReadyRequest.Create();
			C2G_SetReadyRequest_request.RoomId = roomId;
			C2G_SetReadyRequest_request.RequestId = requestId;
			C2G_SetReadyRequest_request.Ready = ready;
			C2G_SetReadyRequest_request.JoinOrder = joinOrder;
			C2G_SetReadyRequest_request.ExpectedRevision = expectedRevision;
			return (G2C_SetReadyResponse)await session.Call(C2G_SetReadyRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_StartMatchResponse> C2G_StartMatchRequest(this Session session, C2G_StartMatchRequest C2G_StartMatchRequest_request)
		{
			return (G2C_StartMatchResponse)await session.Call(C2G_StartMatchRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_StartMatchResponse> C2G_StartMatchRequest(this Session session, long roomId, ulong requestId, ulong expectedRevision)
		{
			using var C2G_StartMatchRequest_request = Fantasy.C2G_StartMatchRequest.Create();
			C2G_StartMatchRequest_request.RoomId = roomId;
			C2G_StartMatchRequest_request.RequestId = requestId;
			C2G_StartMatchRequest_request.ExpectedRevision = expectedRevision;
			return (G2C_StartMatchResponse)await session.Call(C2G_StartMatchRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_LeaveRoomResponse> C2G_LeaveRoomRequest(this Session session, C2G_LeaveRoomRequest C2G_LeaveRoomRequest_request)
		{
			return (G2C_LeaveRoomResponse)await session.Call(C2G_LeaveRoomRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_LeaveRoomResponse> C2G_LeaveRoomRequest(this Session session, long roomId, long matchId, uint joinOrder, ulong requestId)
		{
			using var C2G_LeaveRoomRequest_request = Fantasy.C2G_LeaveRoomRequest.Create();
			C2G_LeaveRoomRequest_request.RoomId = roomId;
			C2G_LeaveRoomRequest_request.MatchId = matchId;
			C2G_LeaveRoomRequest_request.JoinOrder = joinOrder;
			C2G_LeaveRoomRequest_request.RequestId = requestId;
			return (G2C_LeaveRoomResponse)await session.Call(C2G_LeaveRoomRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_CloseSettlementResponse> C2G_CloseSettlementRequest(this Session session, C2G_CloseSettlementRequest C2G_CloseSettlementRequest_request)
		{
			return (G2C_CloseSettlementResponse)await session.Call(C2G_CloseSettlementRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static async FTask<G2C_CloseSettlementResponse> C2G_CloseSettlementRequest(this Session session, long roomId, long matchId, ulong requestId)
		{
			using var C2G_CloseSettlementRequest_request = Fantasy.C2G_CloseSettlementRequest.Create();
			C2G_CloseSettlementRequest_request.RoomId = roomId;
			C2G_CloseSettlementRequest_request.MatchId = matchId;
			C2G_CloseSettlementRequest_request.RequestId = requestId;
			return (G2C_CloseSettlementResponse)await session.Call(C2G_CloseSettlementRequest_request);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void G2C_RoomStateChanged(this Session session, G2C_RoomStateChanged G2C_RoomStateChanged_message)
		{
			session.Send(G2C_RoomStateChanged_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void G2C_RoomStateChanged(this Session session, RoomView room)
		{
			using var G2C_RoomStateChanged_message = Fantasy.G2C_RoomStateChanged.Create();
			G2C_RoomStateChanged_message.Room = room;
			session.Send(G2C_RoomStateChanged_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void G2C_MatchFinished(this Session session, G2C_MatchFinished G2C_MatchFinished_message)
		{
			session.Send(G2C_MatchFinished_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void G2C_MatchFinished(this Session session, SettlementView settlement)
		{
			using var G2C_MatchFinished_message = Fantasy.G2C_MatchFinished.Create();
			G2C_MatchFinished_message.Settlement = settlement;
			session.Send(G2C_MatchFinished_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void G2C_SessionReplaced(this Session session, G2C_SessionReplaced G2C_SessionReplaced_message)
		{
			session.Send(G2C_SessionReplaced_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void G2C_SessionReplaced(this Session session, uint reason)
		{
			using var G2C_SessionReplaced_message = Fantasy.G2C_SessionReplaced.Create();
			G2C_SessionReplaced_message.Reason = reason;
			session.Send(G2C_SessionReplaced_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void G2C_AccountBalanceChanged(this Session session, G2C_AccountBalanceChanged G2C_AccountBalanceChanged_message)
		{
			session.Send(G2C_AccountBalanceChanged_message);
		}
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static void G2C_AccountBalanceChanged(this Session session, long playerId, long balance, long balanceVersion)
		{
			using var G2C_AccountBalanceChanged_message = Fantasy.G2C_AccountBalanceChanged.Create();
			G2C_AccountBalanceChanged_message.PlayerId = playerId;
			G2C_AccountBalanceChanged_message.Balance = balance;
			G2C_AccountBalanceChanged_message.BalanceVersion = balanceVersion;
			session.Send(G2C_AccountBalanceChanged_message);
		}

   }
}