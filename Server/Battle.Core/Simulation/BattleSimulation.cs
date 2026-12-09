using System;
using System.Collections.Generic;
using System.Numerics;

namespace Game.Battle.Core
{
    public static class BattleSimulation
    {
        /// <summary>根据地图、参赛名单与随机种子创建第 0 帧的权威状态。</summary>
        public static BattleState CreateInitial(long matchId, BattleConfig config, byte rosterMask, uint randomSeed)
        {
            if (matchId <= 0)
                throw new ArgumentOutOfRangeException(nameof(matchId));
            if (!IsRoster(rosterMask))
                throw new ArgumentOutOfRangeException(nameof(rosterMask));
            if (randomSeed == 0)
                throw new ArgumentOutOfRangeException(nameof(randomSeed));

            var rules = config.Rules;
            var state = new BattleState
            {
                MatchId = matchId,
                Phase = BattlePhase.Prepare,
                LastPrepareFrame = rules.PrepareFrames,
                LastBattleFrame = rules.PrepareFrames + rules.BattleFrames,
                UpperScore = (ushort)rules.InitialScore,
                LowerScore = (ushort)rules.InitialScore,
                RandomState = randomSeed,
                NextPickupFrame = rules.FirstPickupFrame,
                NextObjectId = 1,
                RosterMask = rosterMask
            };
            for (byte seat = 0; seat < 6; seat++)
            {
                if (!HasSeat(rosterMask, seat))
                    continue;
                var team = TeamOf(seat);
                state.PlayerSlots[seat] = new PlayerState
                {
                    Team = team,
                    Position = config.SpawnBySeat[seat],
                    Facing = rules.Facing(team),
                    Health = (ushort)rules.MaxHealth,
                    NextFireFrame = rules.PrepareFrames + 1
                };
            }

            return state;
        }

        /// <summary>校验并推进下一逻辑帧，同时清空调用方提供的事件列表并填入本帧事件。</summary>
        public static void Step(BattleState state, BattleConfig config, in FrameCommands commands,
            List<BattleEvent> events)
        {
            if (state.Phase == BattlePhase.Finished || commands.Frame != state.CompletedFrame + 1)
                throw new InvalidOperationException("Battle phase or frame is invalid.");
            if ((commands.RetiredThisFrameMask & ~0x3f) != 0)
                throw new ArgumentOutOfRangeException(nameof(commands));
            for (int seat = 0; seat < 6; seat++)
                if (!commands[seat].IsValid)
                    throw new ArgumentOutOfRangeException(nameof(commands));

            int frame = commands.Frame;
            events.Clear();
            if (commands.Timing == BattleFrameTiming.TimeExpired)
            {
                Finish(state, frame, events);
                state.CompletedFrame = frame;
                return;
            }

            // 先提交退场再处理复活和移动。同帧退场的角色不会继续行动。
            for (byte seat = 0; seat < 6; seat++)
            {
                int bit = 1 << seat;
                if ((commands.RetiredThisFrameMask & state.RosterMask & ~state.RetiredMask & bit) == 0)
                    continue;
                state.RetiredMask |= (byte)bit;
                state.PlayerSlots[seat].HeldPickup = PickupKind.None;
                state.PlayerSlots[seat].RespawnFrame = 0;
                events.Add(new BattleEvent(BattleEventKind.PlayerRetired, frame, seat));
            }

            bool useFrameLimits = commands.Timing == BattleFrameTiming.UseFrameLimits;
            if (commands.Timing == BattleFrameTiming.StartPlaying)
            {
                state.Phase = BattlePhase.Playing;
                state.NextPickupFrame += frame - (state.LastPrepareFrame + 1);
                for (int seat = 0; seat < state.PlayerSlots.Length; seat++)
                    if (HasSeat(state.RosterMask, seat))
                        state.PlayerSlots[seat].NextFireFrame = frame;
            }

            if (state.Phase == BattlePhase.Playing || (useFrameLimits && frame > state.LastPrepareFrame))
            {
                state.Phase = BattlePhase.Playing;
                // 帧内处理顺序决定最终状态和事件顺序。
                Move(state, config, in commands, events);
                ResolvePickups(state, config, in commands, events);
                Fire(state, config.Rules, in commands, events);
                Fly(state, config, frame, events);
                if (state.UpperScore == 0 || state.LowerScore == 0 || (useFrameLimits && frame >= state.LastBattleFrame))
                    Finish(state, frame, events);
            }

            state.CompletedFrame = frame;
        }

        /// <summary>检查座位是否出现在给定的位掩码中。</summary>
        internal static bool HasSeat(byte mask, int seat) => (mask & (1 << seat)) != 0;
        /// <summary>检查参赛位是否限制在六个座位内，且蓝红两队各有至少一名玩家。</summary>
        internal static bool IsRoster(byte mask) => (mask & 0xc0) == 0 && (mask & 7) != 0 && (mask & 56) != 0;
        /// <summary>按座位编号划分队伍，前 3 席为蓝队，后 3 席为红队。</summary>
        internal static Team TeamOf(int seat) => seat < 3 ? Team.Blue : Team.Red;

        /// <summary>判断座位已参赛、尚未退场且仍有生命值。</summary>
        internal static bool IsAliveAndPresent(BattleState state, int seat)
            => HasSeat(state.RosterMask, seat) && !HasSeat(state.RetiredMask, seat)
               && state.PlayerSlots[seat].Health != 0;

        /// <summary>先处理到点复活，再应用移动和瞄准输入，将位置限制在地图边界内。</summary>
        private static void Move(BattleState state, BattleConfig config, in FrameCommands commands,
            List<BattleEvent> events)
        {
            var rules = config.Rules;
            for (byte seat = 0; seat < 6; seat++)
            {
                if (!HasSeat(state.RosterMask, seat) || HasSeat(state.RetiredMask, seat))
                    continue;
                ref var player = ref state.PlayerSlots[seat];
                if (player.RespawnFrame == commands.Frame)
                {
                    player.Position = config.SpawnBySeat[seat];
                    player.Facing = rules.Facing(player.Team);
                    player.Health = (ushort)rules.MaxHealth;
                    player.NextFireFrame = commands.Frame;
                    player.RespawnFrame = 0;
                    events.Add(new BattleEvent(BattleEventKind.PlayerRespawned, commands.Frame, seat,
                        health: player.Health));
                }

                if (player.Health == 0)
                    continue;
                var input = commands[seat];
                if (input.MoveX != 0 || input.MoveY != 0)
                {
                    var direction = FixedMath.Normalize(new FixVec2(input.MoveX, input.MoveY));
                    var scale = (BigInteger)FixedMath.One * rules.TickRate;
                    long dx = (long)((BigInteger)direction.XRaw * rules.MoveSpeedRaw / scale);
                    long dy = (long)((BigInteger)direction.YRaw * rules.MoveSpeedRaw / scale);
                    var moved = new FixVec2(checked(player.Position.XRaw + dx), checked(player.Position.YRaw + dy));
                    player.Position = new FixVec2(Math.Clamp(moved.XRaw, config.BoundsMin.XRaw, config.BoundsMax.XRaw),
                        Math.Clamp(moved.YRaw, config.BoundsMin.YRaw, config.BoundsMax.YRaw));
                }

                if (input.AimX != 0 || input.AimY != 0)
                    player.Facing = FixedMath.Normalize(new FixVec2(input.AimX, input.AimY));
            }
        }

        /// <summary>依次结算已持有道具的使用、到期生成和地面道具拾取。</summary>
        private static void ResolvePickups(BattleState state, BattleConfig config, in FrameCommands commands,
            List<BattleEvent> events)
        {
            int frame = commands.Frame;
            var rules = config.Rules;
            for (byte seat = 0; seat < 6; seat++)
            {
                if (!commands[seat].UsePickupPressed || !IsAliveAndPresent(state, seat))
                    continue;
                ref var player = ref state.PlayerSlots[seat];
                var kind = player.HeldPickup;
                int increased = 0;
                if (kind == PickupKind.Health)
                {
                    increased = Math.Min(rules.HealthPickupAmount, rules.MaxHealth - player.Health);
                    player.Health += (ushort)increased;
                }
                else if (kind == PickupKind.Score)
                {
                    int score = player.Team == Team.Blue ? state.UpperScore : state.LowerScore;
                    increased = Math.Min(rules.ScorePickupAmount, rules.MaxScore - score);
                    SetScore(state, player.Team, score + increased);
                }

                if (increased > 0)
                {
                    player.HeldPickup = PickupKind.None;
                    events.Add(new BattleEvent(BattleEventKind.PickupUsed, frame, seat, pickup: kind, amount: increased));
                }
            }

            // 先使用槽内道具，再生成和拾取。使用成功的玩家可在同一帧拾取新道具。
            if (frame == state.NextPickupFrame)
                SpawnPickup(state, config, frame, events);

            for (int index = 0; index < state.LivePickups.Count;)
            {
                var pickup = state.LivePickups[index];
                if (!BattleCollision.TryFindPickupWinner(state, in pickup, rules.PickupRadiusRaw, out byte seat))
                {
                    index++;
                    continue;
                }

                state.PlayerSlots[seat].HeldPickup = pickup.Kind;
                state.LivePickups.RemoveAt(index);
                events.Add(new BattleEvent(BattleEventKind.PickupCollected, frame, seat,
                    objectId: pickup.Id, pointId: pickup.PointId, pickup: pickup.Kind));
            }
        }

        /// <summary>预约下一次生成帧，并从尚未占用的道具点随机生成一种道具。</summary>
        private static void SpawnPickup(BattleState state, BattleConfig config, int frame, List<BattleEvent> events)
        {
            state.NextPickupFrame += config.Rules.PickupIntervalFrames;
            var occupied = new HashSet<uint>();
            foreach (var pickup in state.LivePickups)
                occupied.Add(pickup.PointId);
            var free = new List<PickupPoint>();
            foreach (var point in config.PickupPoints)
                if (!occupied.Contains(point.Id))
                    free.Add(point);

            if (free.Count == 0)
                return;
            uint random = state.RandomState;
            var chosen = free[(int)BattleRandom.NextBelow(ref random, (uint)free.Count)];
            var kind = BattleRandom.NextBelow(ref random, 2) == 0 ? PickupKind.Score : PickupKind.Health;
            state.RandomState = random;
            var newPickup = new PickupState
            {
                Id = state.NextObjectId++, PointId = chosen.Id, Kind = kind, Position = chosen.Position
            };
            state.LivePickups.Add(newPickup);
            events.Add(new BattleEvent(BattleEventKind.PickupSpawned, frame, objectId: newPickup.Id,
                pointId: chosen.Id, pickup: kind));
        }

        /// <summary>为有开火输入且冷却已结束的玩家生成子弹，并更新其下次可开火帧。</summary>
        private static void Fire(BattleState state, BattleRules rules, in FrameCommands commands, List<BattleEvent> events)
        {
            for (byte seat = 0; seat < 6; seat++)
            {
                if (!IsAliveAndPresent(state, seat) || commands[seat].Fire == FireButtons.None)
                    continue;
                ref var player = ref state.PlayerSlots[seat];
                if (commands.Frame < player.NextFireFrame)
                    continue;
                var bullet = new BulletState
                {
                    Id = state.NextObjectId++, ShooterSeat = seat, SpawnFrame = commands.Frame,
                    Origin = player.Position, Position = player.Position, Direction = player.Facing
                };
                state.LiveBullets.Add(bullet);
                player.NextFireFrame = commands.Frame + rules.FireCooldownFrames;
                events.Add(new BattleEvent(BattleEventKind.BulletFired, commands.Frame, seat, objectId: bullet.Id));
            }
        }

        /// <summary>推进子弹轨迹，结算命中伤害和扣分，并移除已命中或耗尽射程的子弹。</summary>
        private static void Fly(BattleState state, BattleConfig config, int frame, List<BattleEvent> events)
        {
            var rules = config.Rules;
            for (int index = 0; index < state.LiveBullets.Count;)
            {
                var bullet = state.LiveBullets[index];
                // 每帧从初始位置重算累计射程，避免逐帧累加的定点舍入误差。
                long distance = rules.DistanceAfter(frame - bullet.SpawnFrame + 1);
                var end = FixedMath.Travel(bullet.Origin, bullet.Direction, distance);
                if (BattleCollision.TryFindFirstHit(state, config, in bullet, in bullet.Position, in end, out byte seat))
                {
                    ref var target = ref state.PlayerSlots[seat];
                    target.Health = (ushort)Math.Max(0, target.Health - rules.AttackDamage);
                    bool died = target.Health == 0;
                    int previous = target.Team == Team.Blue ? state.UpperScore : state.LowerScore;
                    int loss = Math.Min(previous, died ? rules.LethalScoreLoss : rules.HitScoreLoss);
                    SetScore(state, target.Team, previous - loss);
                    events.Add(new BattleEvent(BattleEventKind.BulletHit, frame, bullet.ShooterSeat, seat,
                        bullet.Id, amount: loss, health: target.Health));
                    if (died)
                    {
                        target.RespawnFrame = frame + rules.RespawnDelayFrames;
                        events.Add(new BattleEvent(BattleEventKind.PlayerDied, frame, seat, bullet.ShooterSeat, bullet.Id));
                    }
                    state.LiveBullets.RemoveAt(index);
                }
                else if (distance == rules.BulletRangeRaw)
                {
                    state.LiveBullets.RemoveAt(index);
                }
                else
                {
                    bullet.Position = end;
                    bullet.DistanceRaw = distance;
                    state.LiveBullets[index++] = bullet;
                }
            }
        }

        /// <summary>更新指定队伍的权威分数。</summary>
        private static void SetScore(BattleState state, Team team, int score)
        {
            if (team == Team.Blue)
                state.UpperScore = (ushort)score;
            else
                state.LowerScore = (ushort)score;
        }

        /// <summary>根据最终分数确定胜负或平局，结束模拟并记录终局事件。</summary>
        private static void Finish(BattleState state, int frame, List<BattleEvent> events)
        {
            state.Phase = BattlePhase.Finished;
            state.Outcome = state.UpperScore == state.LowerScore
                ? BattleOutcome.Draw : state.UpperScore > state.LowerScore ? BattleOutcome.Blue : BattleOutcome.Red;
            events.Add(new BattleEvent(BattleEventKind.MatchEnded, frame, upperScore: state.UpperScore,
                lowerScore: state.LowerScore, outcome: state.Outcome));
        }
    }
}
