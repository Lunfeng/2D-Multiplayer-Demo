using System;
using System.Threading.Tasks;
using System.Linq;
using Game.Network;

namespace Game.Client
{
    /// <summary>退房回包对跨页流程的影响。没有有效确认时保留当前页面。</summary>
    internal enum LeaveRoomOutcome { AwaitingConfirmation, ReturnToLobby, QuitPlayer }

    /// <summary>Gate 回包携带的开局状态。第 0 帧快照提供激活已经完成的证据。</summary>
    internal enum StartReplyStatus : uint { Pending = 1, Active = 2 }

    /// <summary>房间主按钮当前对应的业务动作。</summary>
    internal enum RoomPrimaryAction { None, StartMatch, Reconnect, ToggleReady }

    /// <summary>一次计算获得的主按钮动作、文字和可用性，显示与点击共用。</summary>
    internal readonly struct RoomPrimaryButton
    {
        public readonly RoomPrimaryAction Action;
        public readonly string Label;
        public readonly bool Enabled;
        public readonly string Hint;

        /// <summary>保存房间控制器按同一份投影计算的按钮状态。</summary>
        public RoomPrimaryButton(RoomPrimaryAction action, string label, bool enabled, string hint)
            => (Action, Label, Enabled, Hint) = (action, label, enabled, hint);
    }

    /// <summary>根据当前房间和会话状态决定选座、准备、开局及重连的可用条件。</summary>
    internal sealed class RoomPageController
    {
        private readonly RoomModel _model;
        private readonly GameConnection _network;
        private readonly BattleConnection _battle;
        private readonly Action<GameError> _showError;
        private RoomData _startParameters;
        private ulong _startRequest;

        // Gate 用原始房间、成员和对局身份识别一次退房，重试不能读取更新后的房间值。
        private (ulong Request, long Room, uint JoinOrder, long Match, bool Quit)? _leaveRequest;

        /// <summary>当前房主仍有可重试的开局请求，尚未进入战斗。</summary>
        public bool CanRetryStart => _startParameters != null && _battle.Runner == null;

        /// <summary>控制器读取房间 Model 的已提交投影。</summary>
        public RoomPageController(RoomModel model, GameConnection network, BattleConnection battle, Action<GameError> showError)
            => (_model, _network, _battle, _showError) = (model, network, battle, showError);

        /// <summary>房间归属或结算有变时撤销已缓存的开局和退房操作。</summary>
        public void InvalidateRequests()
        {
            ForgetStartRequest();
            _leaveRequest = null;
        }

        /// <summary>清除已经完成、失败或被更高版本撤销的开局尝试。</summary>
        public void ForgetStartRequest()
        {
            _startParameters = null;
            _startRequest = 0;
        }

        /// <summary>根据投影及等待中的操作生成主按钮的唯一动作和显示。</summary>
        public RoomPrimaryButton GetPrimaryButton(long player, bool busy, bool manualReconnect, bool retryStart)
        {
            var room = _model.Current;
            var member = room?.Find(player);
            if (member == null)
                return default;

            string wait = busy ? "正在处理请求…" : member.Seat < 0 ? "请选择一个空座" : null;
            if (manualReconnect && room.MatchId != 0)
                return new RoomPrimaryButton(RoomPrimaryAction.Reconnect, "重连对局", wait == null, wait ?? "对局正在进行");
            if (retryStart && room.Host == player)
                return new RoomPrimaryButton(RoomPrimaryAction.StartMatch, "重试开局", wait == null, wait ?? "继续上一次开局请求");
            if (room.Phase != RoomPhase.Waiting)
                return new RoomPrimaryButton(RoomPrimaryAction.None, "开局中", false, "正在等待对局启动");

            if (room.Host == player)
            {
                string reason = wait ?? GetStartBlockReason(room);
                return new RoomPrimaryButton(RoomPrimaryAction.StartMatch, "开始游戏", reason == null,
                    reason ?? "双方就绪，可以开局");
            }

            if (member.PendingSettlementMatchId != 0)
                wait ??= "请先关闭上一局结算";
            return new RoomPrimaryButton(RoomPrimaryAction.ToggleReady, member.Ready ? "取消准备" : "准备",
                wait == null, wait ?? (member.Ready ? "已准备，等待房主开局" : "点击准备后等待房主开局"));
        }

        /// <summary>按 Gate 的同一组开局条件生成首个阻塞原因。返回 null 表示双方均满足开局条件。</summary>
        private static string GetStartBlockReason(RoomData room)
        {
            if (!room.Seats.Take(3).Any(id => id != 0))
                return "等待蓝队入座";
            if (!room.Seats.Skip(3).Any(id => id != 0))
                return "等待红队入座";
            if (room.Members.Any(member => member.Seat < 0))
                return "等待所有玩家入座";
            if (room.Members.Any(member => member.PendingSettlementMatchId != 0))
                return "等待玩家关闭上一局结算";
            return room.Members.Any(member => member.PlayerId != room.Host && !member.Ready)
                ? "等待其他玩家准备" : null;
        }

        /// <summary>等待阶段可以选择空座或自己的座位。Gate 提交时仍会核对版本和占有者。</summary>
        public bool CanSelectSeat(long player, int seat)
        {
            var room = _model.Current;
            return room?.Phase == RoomPhase.Waiting && room.Find(player) != null &&
                seat >= 0 && seat < room.Seats.Length && (room.Seats[seat] == 0 || room.Seats[seat] == player);
        }

        /// <summary>将选中的座位和当前成员版本发送给 Gate。</summary>
        public Task<Reply<RoomData>> SelectSeat(long player, int seat, ulong request)
        {
            var room = _model.Current;
            return _network.Seat(room, room.Find(player).JoinOrder, seat, request);
        }

        /// <summary>根据当前权威投影切换本人的准备状态。</summary>
        public Task<Reply<RoomData>> ToggleReady(long player, ulong request)
        {
            var room = _model.Current;
            var member = room.Find(player);
            return _network.Ready(room, member.JoinOrder, !member.Ready, request);
        }

        /// <summary>提交开局。等待超时后沿用原房间版本和请求 ID，以便 Gate 查询或继续同一次开局。</summary>
        /// <param name="player">发起开局的本地玩家 ID。</param>
        /// <param name="newRequest">仅用于创建首次开局请求。</param>
        /// <param name="operationIsCurrent">由页面确认回包尚属于本次操作。</param>
        public async Task RequestStartMatch(long player, ulong newRequest, Func<bool> operationIsCurrent)
        {
            if (_startParameters == null)
            {
                _startParameters = _model.Current;
                _startRequest = newRequest;
            }

            ulong generation = _network.Generation;
            var parameters = _startParameters;
            ulong request = _startRequest;
            uint joinOrder = parameters.Find(player).JoinOrder;
            var reply = await _network.StartMatch(parameters, request);
            if (!operationIsCurrent() || !_network.IsCurrentSession(generation) || _startRequest != request ||
                !OwnsRoomMembership(player, parameters.Id, joinOrder))
                return;

            if (reply.Error != GameError.None)
            {
                _showError(reply.Error);
                if (reply.Error != GameError.RequestTimedOut && reply.Error != GameError.ConnectionLost)
                {
                    ForgetStartRequest();
                    _battle.ForgetStartCandidate();
                }
                return;
            }

            // RPC 已和发出的传输请求配对。核对开局状态、房间版本及当前活动对局后，允许与第 0 帧快照会合。
            if (reply.Value.Match > 0 && reply.Value.Revision > parameters.Revision &&
                (StartReplyStatus)reply.Value.Status is StartReplyStatus.Pending or StartReplyStatus.Active &&
                (_model.Current.MatchId == reply.Value.Match || _model.Current.MatchId == 0 && _model.Current.Revision < reply.Value.Revision))
                _battle.ConfirmStartMatch(reply.Value.Match);
        }

        /// <summary>验证退房结果属于原房间成员和同一请求。</summary>
        /// <param name="quitAfterLeaving">首个请求确认后是否关闭 Player。重试沿用原意图。</param>
        /// <returns>确认成功时指出应返回大厅还是关闭 Player。</returns>
        public async Task<LeaveRoomOutcome> RequestLeaveRoom(long player, bool quitAfterLeaving, ulong request, Func<bool> operationIsCurrent)
        {
            var member = _model.Current?.Find(player);
            if (member == null)
                return LeaveRoomOutcome.AwaitingConfirmation;
            ulong generation = _network.Generation;
            long match = _battle.MatchId != 0 ? _battle.MatchId : _model.Current.MatchId;
            var leave = _leaveRequest ??= (request, _model.Current.Id, member.JoinOrder, match, quitAfterLeaving);
            if (leave.Match != 0)
                _battle.BeginLeave(true);

            var result = await _network.Leave(leave.Room, leave.JoinOrder, leave.Match, leave.Request);
            if (!operationIsCurrent() || !_network.IsCurrentSession(generation) || _leaveRequest?.Request != leave.Request ||
                !OwnsRoomMembership(player, leave.Room, leave.JoinOrder))
                return LeaveRoomOutcome.AwaitingConfirmation;
            if (result.Error is GameError.RequestTimedOut or GameError.ConnectionLost)
            {
                // Gate 可能已退房，仅开放重试。等待确定结果前继续冻结该局输入。
                _battle.AllowLeaveRetry();
                _showError(result.Error);
                return LeaveRoomOutcome.AwaitingConfirmation;
            }

            _leaveRequest = null;
            if (result.Error != GameError.None || result.Value.Room != leave.Room || result.Value.Match != leave.Match)
            {
                _battle.BeginLeave(false);
                _showError(result.Error == GameError.None ? GameError.RoomContextChanged : result.Error);
                return LeaveRoomOutcome.AwaitingConfirmation;
            }

            return leave.Quit ? LeaveRoomOutcome.QuitPlayer : LeaveRoomOutcome.ReturnToLobby;
        }

        /// <summary>进入同一房间会生成新的成员序号，因此仅凭房间 ID 无法授权旧回包。</summary>
        private bool OwnsRoomMembership(long player, long roomId, uint joinOrder)
            => _model.Current?.Id == roomId && _model.Current.Find(player)?.JoinOrder == joinOrder;
    }
}
