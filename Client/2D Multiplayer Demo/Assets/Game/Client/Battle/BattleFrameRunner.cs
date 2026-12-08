using Game.Battle.Core;
using Game.Network;

namespace Game.Client
{
    /// <summary>仅在权威状态通过校验后更新当前帧。</summary>
    public sealed class BattleFrameRunner
    {
        private readonly byte _seat;

        public BattleSyncState Verified { get; private set; }

        public BattleFrameRunner(byte seat) => _seat = seat;

        public bool Restore(BattleSnapshot snapshot)
        {
            if (snapshot.LocalSeat != _seat ||
                !TryRead(snapshot.MatchId, snapshot.CompletedFrame, snapshot.StateHash, snapshot.StateBytes, out var state) ||
                (state.RosterMask & (1 << _seat)) == 0 || (state.RetiredMask & (1 << _seat)) != 0)
                return false;
            Verified = state;
            return true;
        }

        public bool Apply(in BattleFrameUpdate frame)
        {
            if (frame.MatchId != Verified.MatchId || frame.Frame != Verified.CompletedFrame + 1 ||
                !TryRead(frame.MatchId, frame.Frame, frame.StateHash, frame.StateBytes, out var state))
                return false;
            Verified = state;
            return true;
        }

        private static bool TryRead(long match, int frame, ulong hash, byte[] bytes, out BattleSyncState state)
        {
            state = null;
            return BattleSyncCodec.ComputeHash(bytes) == hash && BattleSyncCodec.TryDecode(bytes, out state) &&
                state.MatchId == match && state.CompletedFrame == frame;
        }
    }
}
