using VeyraCity.Core;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// A scripted trigger for the combat system (playtests, harnesses; the combat counterpart of <see cref="ScriptedDriver"/>):
    /// hold <see cref="Fire"/>, set <see cref="Toggle"/> for one transformation (cleared when read). C3: <see cref="AimDelta"/> turns the aim
    /// once (the scripted mouse), <see cref="LockNearest"/> and <see cref="CycleTarget"/> press the lock keys once (all cleared when read).
    /// </summary>
    public sealed class ScriptedCombat : ICombatIntentSource
    {
        public bool Fire, Toggle, LockNearest;
        public UnityEngine.Vector2 AimDelta;
        public int CycleTarget;

        public CombatIntent ReadCombatIntent()
        {
            var i = new CombatIntent { ToggleTransform = Toggle, Fire = Fire, AimDelta = AimDelta, LockNearest = LockNearest, CycleTarget = CycleTarget };
            Toggle = LockNearest = false;
            AimDelta = default;
            CycleTarget = 0;
            return i;
        }
    }
}
