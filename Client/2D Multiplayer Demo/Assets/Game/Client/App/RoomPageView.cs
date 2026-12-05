using System;
using Game.Network;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>房间页的 Inspector 绑定与显示。仅在可见期间接收按钮点击。</summary>
    public sealed class RoomPageView : MonoBehaviour
    {
        [SerializeField] private Text roomTitle, roomStatus, primaryLabel;
        [SerializeField] private Text occupancy, blueOccupancy, redOccupancy;
        [SerializeField] private Button leave, primary;
        [SerializeField] private Button[] seats;
        [SerializeField] private Text[] seatLabels, seatDetails, seatMarks;
        [SerializeField] private Image[] seatBorders, seatHighlights;
        private UnityAction[] _seatListeners;
        public event Action PrimaryRequested;
        public event Action LeaveRequested;
        public event Action<int> SeatRequested;

        /// <summary>监听本页按钮并保留各座位委托，以便隐藏时逐一解除。</summary>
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
        }

        /// <summary>页面隐藏时解除本次打开建立的全部订阅。</summary>
        private void OnDisable()
        {
            primary.onClick.RemoveListener(RaisePrimary);
            leave.onClick.RemoveListener(RaiseLeave);
            for (int index = 0; index < _seatListeners.Length; index++)
                seats[index].onClick.RemoveListener(_seatListeners[index]);
        }

        /// <summary>提交主按钮意图，供控制器按当前房间状态解释。</summary>
        private void RaisePrimary() => PrimaryRequested?.Invoke();

        /// <summary>提交退出当前房间的意图。</summary>
        private void RaiseLeave() => LeaveRequested?.Invoke();

        /// <summary>提交从零开始的座位索引。</summary>
        private void RaiseSeat(int seat) => SeatRequested?.Invoke(seat);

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
                    if (index < 3)
                        blueCount++;
                    else
                        redCount++;
                }
                RenderSeat(index, room.Find(owner), owner == player && owner != 0, owner == room.Host,
                    canSelectSeat && (owner == 0 || owner == player));
            }

            if (occupancy != null)
                occupancy.text = $"{blueCount + redCount:00} / 06";
            if (blueOccupancy != null)
                blueOccupancy.text = $"{blueCount} / 3";
            if (redOccupancy != null)
                redOccupancy.text = $"{redCount} / 3";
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
            seatMarks[index].text = occupant == null ? "+" : index < 3 ? "●" : "◆";
            var teamColor = CompetitionTheme.TeamColor(index);
            seatMarks[index].color = teamColor;
            seatBorders[index].color = local ? teamColor : CompetitionTheme.Border;
            seatHighlights[index].enabled = local;
            label.rectTransform.anchoredPosition = new Vector2(label.rectTransform.anchoredPosition.x, occupant == null ? 0 : 8);
            var background = seats[index].colors;
            background.normalColor = occupant == null ? CompetitionTheme.Inset : CompetitionTheme.Panel;
            if (background.normalColor != seats[index].colors.normalColor)
                seats[index].colors = background;
        }
    }
}
