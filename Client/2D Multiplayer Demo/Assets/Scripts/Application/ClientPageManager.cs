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

        internal void SetPlayer(long playerId, long balance)
        {
            PlayerId = playerId;
            SetBalance(balance);
        }

        internal void SetPage(ClientPage page)
        {
            if (Page == page)
                return;
            Page = page;
            PageChanged?.Invoke(page);
        }

        internal void SetBusy(bool busy)
        {
            if (Busy == busy)
                return;
            Busy = busy;
            BusyChanged?.Invoke(busy);
        }

        internal void SetBalance(long balance)
        {
            if (Balance == balance)
                return;
            Balance = balance;
            BalanceChanged?.Invoke(balance);
        }

        internal void SetFeedback(string feedback)
        {
            if (Feedback == feedback)
                return;
            Feedback = feedback;
            FeedbackChanged?.Invoke(feedback);
        }
    }

    /// <summary>常驻流程允许切换的页面。加载期保留房间页以便收到退房操作。</summary>
    public enum ClientPage { Login, Lobby, Room, LoadingBattle, Battle, Settlement }
}
