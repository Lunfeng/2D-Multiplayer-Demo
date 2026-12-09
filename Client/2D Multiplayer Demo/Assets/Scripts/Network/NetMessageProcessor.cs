using Fantasy;
using Game.Client;
using System;

namespace Game.Network
{
    /// <summary>在池化消息回收前复制应用流程需要的数据。</summary>
    internal static class NetMessageProcessor
    {
        /// <summary>将协议房间视图复制为客户端使用的房间投影。</summary>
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

        /// <summary>将协议结算视图复制为客户端结算信息。</summary>
        internal static SettlementData CopySettlement(SettlementView view) => view == null ? null : new SettlementData
        {
            RoomId = view.RoomId, MatchId = view.MatchId, Balance = view.Balance,
            Reward = view.RewardCoins, BlueScore = view.UpperScore,
            RedScore = view.LowerScore, Outcome = view.PlayerOutcome
        };

        /// <summary>从登录回包复制账号、房间和待处理结算。</summary>
        internal static LoginData CopyLogin(G2C_LoginResponse reply) => new LoginData
        {
            PlayerId = reply.PlayerId,
            Balance = reply.Balance,
            Entry = (EntryPage)reply.EntryPage,
            Room = CopyRoom(reply.Room),
            Settlement = CopySettlement(reply.Settlement)
        };

        /// <summary>从余额推送中提取玩家编号和最新余额。</summary>
        internal static (long Player, long Coins) CopyBalance(G2C_AccountBalanceChanged message)
            => (message.PlayerId, message.Balance);

        /// <summary>把共享帧输入转成 KCP 战斗输入字段。</summary>
        public static BattleFrameInput Pack(in FrameInput input) => new BattleFrameInput
        {
            MoveX = input.MoveX,
            MoveY = input.MoveY,
            AimX = input.AimX,
            AimY = input.AimY,
            Fire = (byte)input.Fire,
            UsePickupPressed = input.UsePickupPressed
        };

        /// <summary>取出权威状态并复制消息池中的事件。</summary>
        public static bool TryFrame(B2C_BattleFrame source, out ServerFrameUpdate frame)
        {
            frame = default;
            var state = source?.State;
            if (state == null || state.MatchId <= 0 || state.CompletedFrame < 0 ||
                string.IsNullOrEmpty(state.SceneKey))
                return false;

            var snapshot = new BattleState
            {
                MatchId = state.MatchId,
                CompletedFrame = state.CompletedFrame,
                SceneKey = state.SceneKey,
                StartAtMs = state.StartAtMs,
                EndAtMs = state.EndAtMs,
                Phase = (BattlePhase)state.Phase,
                Outcome = (BattleOutcome)state.Outcome,
                RosterMask = (byte)state.RosterMask,
                RetiredMask = (byte)state.RetiredMask,
                UpperScore = (ushort)state.UpperScore,
                LowerScore = (ushort)state.LowerScore,
                MaxHealth = (ushort)state.MaxHealth,
                Bullets = state.Bullets.Count == 0 ? Array.Empty<BattleSyncBullet>() : new BattleSyncBullet[state.Bullets.Count],
                Pickups = state.Pickups.Count == 0 ? Array.Empty<BattleSyncPickup>() : new BattleSyncPickup[state.Pickups.Count]
            };
            if (state.Players.Count != snapshot.Players.Length)
                return false;

            for (int i = 0; i < snapshot.Players.Length; i++)
            {
                var player = state.Players[i];
                snapshot.Players[i] = new BattleSyncPlayer
                {
                    Position = new FixVec2(player.PositionX, player.PositionY),
                    Facing = new FixVec2(player.FacingX, player.FacingY),
                    Health = (ushort)player.Health,
                    RespawnFrame = player.RespawnFrame,
                    HeldPickup = (PickupKind)player.HeldPickup
                };
            }

            for (int i = 0; i < snapshot.Bullets.Length; i++)
            {
                var bullet = state.Bullets[i];
                snapshot.Bullets[i] = new BattleSyncBullet
                {
                    Id = bullet.Id,
                    Position = new FixVec2(bullet.PositionX, bullet.PositionY)
                };
            }

            for (int i = 0; i < snapshot.Pickups.Length; i++)
            {
                var pickup = state.Pickups[i];
                snapshot.Pickups[i] = new BattleSyncPickup
                {
                    Id = pickup.Id,
                    Kind = (PickupKind)pickup.Kind,
                    Position = new FixVec2(pickup.PositionX, pickup.PositionY)
                };
            }

            var events = source.Events.Count == 0 ? Array.Empty<BattleEvent>() : new BattleEvent[source.Events.Count];
            for (int i = 0; i < events.Length; i++)
            {
                var item = source.Events[i];
                events[i] = new BattleEvent((BattleEventKind)item.Kind, snapshot.CompletedFrame, (byte)item.Seat,
                    (byte)item.TargetSeat, item.ObjectId, item.PointId, (PickupKind)item.Pickup, item.Amount,
                    item.Health, (ushort)item.UpperScore, (ushort)item.LowerScore, (BattleOutcome)item.Outcome);
            }
            frame = new ServerFrameUpdate(snapshot, events);
            return true;
        }
    }
}
