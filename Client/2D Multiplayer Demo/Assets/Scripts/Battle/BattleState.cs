using Game.Network;

namespace Game.Client
{
    /// <summary>仅在权威状态通过校验后更新当前帧。</summary>
    public sealed class BattleState
    {
        public BattleSyncState Verified { get; private set; }

        public BattleState(BattleSyncState initial) => Verified = initial;

        public bool Apply(in BattleFrameUpdate frame)
        {
            var state = frame.State;
            if (state == null || Verified.Phase == BattlePhase.Finished || state.MatchId != Verified.MatchId ||
                state.CompletedFrame <= Verified.CompletedFrame || state.SceneKey != Verified.SceneKey)
                return false;
            Verified = state;
            return true;
        }
    }
}
