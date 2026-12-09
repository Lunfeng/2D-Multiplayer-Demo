using System;

namespace Game.Client
{
    internal sealed class ClientPageManager
    {
        internal event Action<ClientPage> PageChanged;
        internal event Action<bool> BusyChanged;
        internal event Action<long> BalanceChanged;
        internal event Action<string> FeedbackChanged;

        internal ClientPage Page { get; private set; }
        internal long PlayerId { get; private set; }
        internal long Balance { get; private set; }
        internal string Feedback { get; private set; } = "";
        internal bool Busy { get; private set; }

        /// <summary>更新当前玩家身份，并通过余额入口同步账号余额。</summary>
        internal void SetPlayer(long playerId, long balance)
        {
            PlayerId = playerId;
            SetBalance(balance);
        }

        /// <summary>切换当前页面，仅在页面变化时通知订阅者。</summary>
        internal void SetPage(ClientPage page)
        {
            if (Page == page)
                return;
            Page = page;
            PageChanged?.Invoke(page);
        }

        /// <summary>更新操作忙碌状态，并通知页面刷新交互。</summary>
        internal void SetBusy(bool busy)
        {
            if (Busy == busy)
                return;
            Busy = busy;
            BusyChanged?.Invoke(busy);
        }

        /// <summary>更新余额，仅在数值变化时通知订阅者。</summary>
        internal void SetBalance(long balance)
        {
            if (Balance == balance)
                return;
            Balance = balance;
            BalanceChanged?.Invoke(balance);
        }

        /// <summary>更新页面反馈，仅在反馈文本变化时通知订阅者。</summary>
        internal void SetFeedback(string feedback)
        {
            if (Feedback == feedback)
                return;
            Feedback = feedback;
            FeedbackChanged?.Invoke(feedback);
        }
    }

    /// <summary>��פ���������л���ҳ�档�����ڱ�������ҳ�Ա��յ��˷�������</summary>
    public enum ClientPage { Login, Lobby, Room, LoadingBattle, Battle, Settlement }
}
