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
        [SerializeField] private Button leave, primary;
        [SerializeField] private Button[] seats;
        [SerializeField] private Text[] seatLabels;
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
            var member = room.Find(player);
            roomTitle.text = $"房间  {room.Number}";
            roomStatus.text = room.Host == player ? "你是房主" : member?.Ready == true ? "已准备" : "未准备";
            primaryLabel.text = state.Label;
            primary.interactable = state.Enabled;
            leave.interactable = canLeave;
            for (int index = 0; index < seats.Length; index++)
            {
                long owner = room.Seats[index];
                var occupant = room.Find(owner);
                string label = occupant?.AccountName ?? "";
                if (owner == room.Host)
                    label += "  房主";
                else if (occupant?.Ready == true)
                    label += "  已准备";
                seatLabels[index].text = label;
                seats[index].interactable = canSelectSeat && (owner == 0 || owner == player);
            }
        }
    }
}
