using System.Linq;
using Game.Network;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Game.Client
{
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

    /// <summary>房间页的 Inspector 绑定与显示。仅在可见期间接收按钮点击。</summary>
    public sealed class RoomPageControl : MonoBehaviour
    {
        [SerializeField] private Text roomTitle, roomStatus, primaryLabel;
        [SerializeField] private Text occupancy, blueOccupancy, redOccupancy;
        [SerializeField] private Button leave, primary;
        [SerializeField] private Button[] seats;
        [SerializeField] private Text[] seatLabels, seatDetails, seatMarks;
        [SerializeField] private Image[] seatBorders, seatHighlights;
        private UnityAction[] _seatListeners;

        /// <summary>监听本页按钮并保留各座位委托，以便隐藏时逐一解除。</summary>
        private GameManager Game { get; set; }

        /// <summary>房间页显示时订阅页面、房间和操作状态。</summary>
        private void OnEnable()
        {
            primary.onClick.AddListener(RaisePrimary);
            leave.onClick.AddListener(RaiseLeave);
            _seatListeners = new UnityAction[seats.Length];
            for (int index = 0; index < seats.Length; index++)
            {
                int seat = index;
                _seatListeners[index] = () => RaiseSeat(seat);
                seats[index].onClick.AddListener(_seatListeners[index]);
            }
            Game = GameManager.Instance;
            Game.pageManager.PageChanged += OnPageChanged;
            Game.RoomChanged += Refresh;
            Game.pageManager.BusyChanged += OnBusyChanged;
            Refresh();
        }

        /// <summary>页面隐藏时解除本次打开建立的全部订阅。</summary>
        private void OnDisable()
        {
            primary.onClick.RemoveListener(RaisePrimary);
            leave.onClick.RemoveListener(RaiseLeave);
            for (int index = 0; index < _seatListeners.Length; index++)
                seats[index].onClick.RemoveListener(_seatListeners[index]);
            if (Game != null)
            {
                Game.pageManager.PageChanged -= OnPageChanged;
                Game.RoomChanged -= Refresh;
                Game.pageManager.BusyChanged -= OnBusyChanged;
            }
        }

        /// <summary>提交主按钮意图，供控制器按当前房间状态解释。</summary>
        private void RaisePrimary()
        {
            var button = GetPrimaryButton();
            if (Game.pageManager.Page != ClientPage.Room || !button.Enabled)
                return;

            switch (button.Action)
            {
                case RoomPrimaryAction.Reconnect:
                    _ = Game.ResumeMatchAsync();
                    break;
                case RoomPrimaryAction.StartMatch:
                    _ = Game.StartMatchAsync();
                    break;
                case RoomPrimaryAction.ToggleReady:
                    _ = Game.SetReadyAsync(!Game.CurrentRoom.Find(Game.pageManager.PlayerId).Ready);
                    break;
            }
        }

        /// <summary>提交退出当前房间的意图。</summary>
        private void RaiseLeave() => _ = Game.LeaveRoomAsync();

        /// <summary>提交从零开始的座位索引。</summary>
        private void RaiseSeat(int seat) => _ = Game.SelectSeatAsync(seat);

        /// <summary>渲染房间投影与控制器给出的按钮状态。</summary>
        internal void Render(RoomData room, long player, RoomPrimaryButton state, bool canLeave, bool canSelectSeat)
        {
            if (room == null)
                return;
            roomTitle.text = $"#{room.Number}";
            roomStatus.text = state.Hint;
            primaryLabel.text = state.Label;
            primaryLabel.color = CompetitionTheme.PrimaryLabelColor(state.Enabled);
            primary.interactable = state.Enabled;
            leave.interactable = canLeave;
            int blueCount = 0;
            int redCount = 0;
            for (int index = 0; index < seats.Length; index++)
            {
                long owner = room.Seats[index];
                if (owner != 0)
                {
                    if (RoomData.TeamForSeat(index) == Team.Blue)
                        blueCount++;
                    else
                        redCount++;
                }
                RenderSeat(index, room.Find(owner), owner == player && owner != 0, owner == room.Host,
                    canSelectSeat && (owner == 0 || owner == player));
            }

            if (occupancy != null)
                occupancy.text = $"{blueCount + redCount:00} / {room.Seats.Length:00}";
            if (blueOccupancy != null)
                blueOccupancy.text = $"{blueCount} / {RoomData.SeatsPerTeam}";
            if (redOccupancy != null)
                redOccupancy.text = $"{redCount} / {RoomData.SeatsPerTeam}";
        }

        /// <summary>用队色、形状、本人高亮和独立状态行标识一个座位。</summary>
        private void RenderSeat(int index, MemberData occupant, bool local, bool host, bool selectable)
        {
            seats[index].interactable = selectable;
            var label = seatLabels[index];
            label.text = occupant?.AccountName ?? "空座";
            label.color = occupant == null ? CompetitionTheme.Muted : CompetitionTheme.Text;
            if (seatDetails == null || index >= seatDetails.Length)
                return;

            var detail = seatDetails[index];
            detail.text = occupant == null ? "" : host ? (local ? "你 · 房主" : "房主")
                : occupant.Ready ? (local ? "你 · 已准备" : "✓ 已准备") : local ? "你 · 未准备" : "未准备";
            detail.color = occupant?.Ready == true ? CompetitionTheme.Accent : CompetitionTheme.Muted;
            var team = RoomData.TeamForSeat(index);
            seatMarks[index].text = occupant == null ? "+" : team == Team.Blue ? "●" : "◆";
            var teamColor = CompetitionTheme.TeamColor(team);
            seatMarks[index].color = teamColor;
            seatBorders[index].color = local ? teamColor : CompetitionTheme.Border;
            seatHighlights[index].enabled = local;
            label.rectTransform.anchoredPosition = new Vector2(label.rectTransform.anchoredPosition.x, occupant == null ? 0 : 8);
            var background = seats[index].colors;
            background.normalColor = occupant == null ? CompetitionTheme.Inset : CompetitionTheme.Panel;
            if (background.normalColor != seats[index].colors.normalColor)
                seats[index].colors = background;
        }

        /// <summary>根据房间投影生成主按钮的唯一动作和显示。</summary>
        internal RoomPrimaryButton GetPrimaryButton() => GetPrimaryButton(Game.CurrentRoom, Game.pageManager.PlayerId,
            Game.pageManager.Busy || Game.pageManager.Page != ClientPage.Room);

        /// <summary>根据当前成员、房间阶段和忙碌状态计算主按钮内容。</summary>
        private RoomPrimaryButton GetPrimaryButton(RoomData room, long player, bool busy)
        {
            var member = room?.Find(player);
            if (member == null)
                return default;

            string wait = busy ? "正在处理请求…" : member.Seat < 0 ? "请选择一个空座" : null;
            if (Game.RequiresResume && room.MatchId != 0)
                return new RoomPrimaryButton(RoomPrimaryAction.Reconnect, "重连对局", wait == null, wait ?? "对局正在进行");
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
            if (!room.Seats.Take(RoomData.SeatsPerTeam).Any(id => id != 0))
                return "等待蓝队入座";
            if (!room.Seats.Skip(RoomData.SeatsPerTeam).Any(id => id != 0))
                return "等待红队入座";
            if (room.Members.Any(member => member.Seat < 0))
                return "等待所有玩家入座";
            if (room.Members.Any(member => member.PendingSettlementMatchId != 0))
                return "等待玩家关闭上一局结算";
            return room.Members.Any(member => member.PlayerId != room.Host && !member.Ready)
                ? "等待其他玩家准备" : null;
        }

        /// <summary>页面变化时用新页面和当前忙碌状态刷新房间控件。</summary>
        private void OnPageChanged(ClientPage page) => Refresh(page, Game.pageManager.Busy);

        /// <summary>操作状态变化时用当前页面和新忙碌状态刷新房间控件。</summary>
        private void OnBusyChanged(bool busy) => Refresh(Game.pageManager.Page, busy);

        /// <summary>读取当前页面和忙碌状态，重新渲染房间。</summary>
        private void Refresh() => Refresh(Game.pageManager.Page, Game.pageManager.Busy);

        /// <summary>用给定页面和忙碌状态计算座位与操作按钮的可用性。</summary>
        private void Refresh(ClientPage page, bool busy)
        {
            var room = Game.CurrentRoom;
            long player = Game.pageManager.PlayerId;
            bool inRoom = page == ClientPage.Room;
            Render(room, player, GetPrimaryButton(room, player, busy || !inRoom), !busy,
                !busy && inRoom && room?.Phase == RoomPhase.Waiting);
        }
    }
}
