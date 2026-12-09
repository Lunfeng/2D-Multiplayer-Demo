using Game.Network;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>显示 Gate 下发的战果与奖励，并上报结算关闭意图。</summary>
    public sealed class SettlementPageControl : MonoBehaviour
    {
        [SerializeField] private Text settlementText, localTeam, blueScore, redScore, reward, coinBalance;
        [SerializeField] private Button closeSettlement;
        [SerializeField] private Text returnLabel;

        /// <summary>进入结算时绑定当前页面的关闭按钮。</summary>
        private void OnEnable()
        {
            closeSettlement.onClick.AddListener(RaiseClose);
            Game = GameManager.Instance;
            Game.pageManager.BalanceChanged += OnBalanceChanged;
            Game.pageManager.BusyChanged += OnBusyChanged;
            Refresh(Game.pageManager.Balance, Game.pageManager.Busy);
        }

        /// <summary>隐藏结算时撤销关闭按钮监听。</summary>
        private void OnDisable()
        {
            closeSettlement.onClick.RemoveListener(RaiseClose);
            if (Game != null)
            {
                Game.pageManager.BalanceChanged -= OnBalanceChanged;
                Game.pageManager.BusyChanged -= OnBusyChanged;
            }
        }

        /// <summary>上报玩家请求关闭当前结算。</summary>
        private void RaiseClose() => _ = Game.CloseSettlementAsync();

        /// <summary>只绘制已通过业务校验的结算数据，余额采用最新账号投影。</summary>
        public void Render(SettlementData settlement, long balance, bool busy, int localSeat)
        {
            if (settlement == null)
                return;
            closeSettlement.interactable = !busy;
            if (returnLabel != null)
                returnLabel.color = CompetitionTheme.PrimaryLabelColor(!busy);
            string result = settlement.Outcome == 1 ? "胜利" : settlement.Outcome == 2 ? "失败" : "平局";
            if (blueScore == null)
            {
                settlementText.text = $"{result}\n\n蓝队  {settlement.BlueScore}    {settlement.RedScore}  红队\n\n奖励  +{settlement.Reward}\n金币  {balance}";
                return;
            }

            settlementText.text = result;
            localTeam.gameObject.SetActive(localSeat >= 0);
            if (localSeat >= 0)
            {
                var team = RoomData.TeamForSeat(localSeat);
                localTeam.text = $"你的队伍 · {CompetitionTheme.TeamName(team)}";
                localTeam.color = CompetitionTheme.TeamColor(team);
            }

            blueScore.text = settlement.BlueScore.ToString();
            redScore.text = settlement.RedScore.ToString();
            reward.text = $"本局奖励  +{settlement.Reward}";
            coinBalance.text = $"金币余额  {balance}";
        }

        private GameManager Game { get; set; }

        /// <summary>余额变化时刷新结算页，并保留当前操作状态。</summary>
        private void OnBalanceChanged(long balance) => Refresh(balance, Game.pageManager.Busy);

        /// <summary>忙碌状态变化时刷新结算页，并保留当前余额。</summary>
        private void OnBusyChanged(bool busy) => Refresh(Game.pageManager.Balance, busy);

        /// <summary>按当前结算、余额和忙碌状态更新结算内容及按钮。</summary>
        private void Refresh(long balance, bool busy)
            => Render(Game.Settlement, balance, busy, Game.CurrentRoom?.Find(Game.PlayerId)?.Seat ?? -1);
    }
}
