using UnityEngine;

namespace VeyraCity.Core
{
    /// <summary>
    /// What a driver wants from the vehicle's combat form (transformation toggle, weapon). Produced by the Input layer
    /// (and later by AI, the same way as <c>DriverIntent</c>); consumed by Gameplay. It lives in Core so neither Input
    /// nor AI has to reference Gameplay, and the physics layer never sees combat.
    /// </summary>
    public struct CombatIntent
    {
        /// <summary>One-shot: switch between the normal and the assault form. The source clears it when read.</summary>
        public bool ToggleTransform;
        /// <summary>Held: fire the weapon (only has an effect in the assault form).</summary>
        public bool Fire;
        /// <summary>C3: how far to turn the turret's aim this frame, degrees: x to the right, y up (the mouse, already scaled; a stick's
        /// rate times the frame time). Zero: no aim input this frame. Read by the combat system, not cleared by it.</summary>
        public Vector2 AimDelta;
        /// <summary>C3: one-shot: lock the nearest target in any direction, or release the lock (the keyboard's way to aim).</summary>
        public bool LockNearest;
        /// <summary>C3: one-shot: lock the next target clockwise (+1) or anticlockwise (-1) round the car from the aim.</summary>
        public int CycleTarget;
    }

    /// <summary>
    /// A source of combat intent. <see cref="ReadCombatIntent"/> is called once per frame by the combat system;
    /// one-shot flags are cleared by the source when read.
    /// </summary>
    public interface ICombatIntentSource
    {
        CombatIntent ReadCombatIntent();
    }
}
