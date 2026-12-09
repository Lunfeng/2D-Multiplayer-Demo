using System;

namespace Game.Battle.Core
{
    public enum BattlePhase : byte { Prepare = 1, Playing = 2, Finished = 3 }
    public enum Team : byte { Blue = 1, Red = 2 }
    public enum BattleOutcome : byte { Pending = 0, Blue = 1, Red = 2, Draw = 3 }
    public enum PickupKind : byte { None = 0, Score = 1, Health = 2 }

    [Flags]
    public enum FireButtons : byte { None = 0, Pressed = 1, Held = 2 }
}
