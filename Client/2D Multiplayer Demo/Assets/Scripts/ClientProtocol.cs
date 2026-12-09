using Fantasy;

namespace Game.Network
{
    /// <summary>在池化消息回收前复制应用流程需要的数据。</summary>
    internal static class ClientProtocol
    {
        internal static RoomData CopyRoom(RoomView view)
        {
            if (view == null)
                return null;

            var members = new MemberData[view.Members.Count];
            for (int i = 0; i < members.Length; i++)
            {
                var member = view.Members[i];
                members[i] = new MemberData(member.PlayerId, member.PendingSettlementMatchId,
                    member.AccountName, member.Seat, member.Ready);
            }

            return new RoomData(view.RoomId, view.HostPlayerId, view.ActiveMatchId, view.RoomNo, view.Revision,
                (RoomPhase)view.Phase, view.SeatOwners.ToArray(), members);
        }

        internal static SettlementData CopySettlement(SettlementView view) => view == null ? null : new SettlementData
        {
            RoomId = view.RoomId, MatchId = view.MatchId, Balance = view.Balance,
            Reward = view.RewardCoins, UpperScore = view.UpperScore,
            LowerScore = view.LowerScore, Outcome = view.PlayerOutcome
        };

        internal static LoginData CopyLogin(G2C_LoginResponse reply) => new LoginData
        {
            PlayerId = reply.PlayerId,
            Balance = reply.Balance,
            Entry = (EntryPage)reply.EntryPage,
            Room = CopyRoom(reply.Room),
            Settlement = CopySettlement(reply.Settlement)
        };

        internal static (long Player, long Coins) CopyBalance(G2C_AccountBalanceChanged message)
            => (message.PlayerId, message.Balance);
    }
}
