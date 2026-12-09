using System;

namespace Game.Client
{
    internal sealed class ClientAppState
    {
        internal event Action PageChanged;
        internal event Action BusyChanged;
        internal event Action BalanceChanged;
        internal event Action FeedbackChanged;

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
            PageChanged?.Invoke();
        }

        internal void SetBusy(bool busy)
        {
            if (Busy == busy)
                return;
            Busy = busy;
            BusyChanged?.Invoke();
        }

        internal void SetBalance(long balance)
        {
            if (Balance == balance)
                return;
            Balance = balance;
            BalanceChanged?.Invoke();
        }

        internal void SetFeedback(string feedback)
        {
            if (Feedback == feedback)
                return;
            Feedback = feedback;
            FeedbackChanged?.Invoke();
        }
    }
}
