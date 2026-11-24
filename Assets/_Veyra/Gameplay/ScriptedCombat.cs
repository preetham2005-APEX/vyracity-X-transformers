using VeyraCity.Core;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// A scripted trigger for the combat system (playtests, harnesses; the combat counterpart of <see cref="ScriptedDriver"/>):
    /// hold <see cref="Fire"/>, set <see cref="Toggle"/> for one transformation (cleared when read).
    /// </summary>
    public sealed class ScriptedCombat : ICombatIntentSource
    {
        public bool Fire, Toggle;

        public CombatIntent ReadCombatIntent()
        {
            var i = new CombatIntent { ToggleTransform = Toggle, Fire = Fire };
            Toggle = false;
            return i;
        }
    }
}
