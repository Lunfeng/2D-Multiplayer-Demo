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
            Game = GameManager.GetOrCreate();
            Game.State.BalanceChanged += Refresh;
            Game.State.BusyChanged += Refresh;
            Refresh();
        }

        /// <summary>隐藏结算时撤销关闭按钮监听。</summary>
        private void OnDisable()
        {
            closeSettlement.onClick.RemoveListener(RaiseClose);
            if (Game != null)
            {
                Game.State.BalanceChanged -= Refresh;
                Game.State.BusyChanged -= Refresh;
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
                settlementText.text = $"{result}\n\n蓝队  {settlement.UpperScore}    {settlement.LowerScore}  红队\n\n奖励  +{settlement.Reward}\n金币  {balance}";
                return;
            }

            settlementText.text = result;
            localTeam.gameObject.SetActive(localSeat >= 0);
            if (localSeat >= 0)
            {
                localTeam.text = $"你的队伍 · {CompetitionTheme.TeamName(RoomSeat.TeamFor(localSeat))}";
                localTeam.color = CompetitionTheme.TeamColor(RoomSeat.TeamFor(localSeat));
            }

            blueScore.text = settlement.UpperScore.ToString();
            redScore.text = settlement.LowerScore.ToString();
            reward.text = $"本局奖励  +{settlement.Reward}";
            coinBalance.text = $"金币余额  {balance}";
        }

        private GameManager Game { get; set; }

        /// <summary>请求关闭当前待展示结算。</summary>
        private void Refresh() => Render(Game.Settlement, Game.State.Balance, Game.State.Busy, Game.CurrentRoom?.Find(Game.State.PlayerId)?.Seat ?? -1);
    }
}
