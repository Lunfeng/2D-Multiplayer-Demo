using System;
using Game.Network;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>显示 Gate 下发的战果与奖励，并上报结算关闭意图。</summary>
    public sealed class SettlementPageView : MonoBehaviour
    {
        [SerializeField] private Text settlementText;
        [SerializeField] private Button closeSettlement;
        public event Action CloseRequested;

        /// <summary>进入结算时绑定当前页面的关闭按钮。</summary>
        private void OnEnable() => closeSettlement.onClick.AddListener(RaiseClose);

        /// <summary>隐藏结算时撤销关闭按钮监听。</summary>
        private void OnDisable() => closeSettlement.onClick.RemoveListener(RaiseClose);

        /// <summary>上报玩家请求关闭当前结算。</summary>
        private void RaiseClose() => CloseRequested?.Invoke();

        /// <summary>只绘制已通过业务校验的结算数据，余额采用最新账号投影。</summary>
        public void Render(SettlementData settlement, long balance, bool busy)
        {
            if (settlement == null)
                return;
            closeSettlement.interactable = !busy;
            string result = settlement.Outcome == 1 ? "胜利" : settlement.Outcome == 2 ? "失败" : "平局";
            settlementText.text = $"{result}\n\n上队  {settlement.UpperScore}    {settlement.LowerScore}  下队\n\n奖励  +{settlement.Reward}\n金币  {balance}";
        }
    }
}
