using System;
using Fantasy;

namespace Game.Network
{
    public readonly struct BattleFrameUpdate
    {
        public BattleSyncState State { get; }
        public BattleEvent[] Events { get; }
        public long MatchId => State.MatchId;
        public int Frame => State.CompletedFrame;

        public BattleFrameUpdate(BattleSyncState state, BattleEvent[] events)
        {
            State = state;
            Events = events;
        }
    }

    /// <summary>战斗同步数据与 Fantasy 协议之间的转换入口。</summary>
    public static class BattleWire
    {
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
        public static bool TryFrame(B2C_BattleFrame source, out BattleFrameUpdate frame)
        {
            frame = default;
            var state = source?.State;
            if (state == null || state.MatchId <= 0 || state.CompletedFrame < 0 ||
                string.IsNullOrEmpty(state.SceneKey))
                return false;

            var snapshot = new BattleSyncState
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
            frame = new BattleFrameUpdate(snapshot, events);
            return true;
        }
    }
}
