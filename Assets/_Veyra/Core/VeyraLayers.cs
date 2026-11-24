using UnityEngine;

namespace VeyraCity.Core
{
    /// <summary>
    /// Physics layers (declared in ProjectSettings/TagManager.asset; <c>VeyraLayersTests</c> checks the names) and the query
    /// masks built from them. Every vehicle collider (player, rivals, traffic, parked cars) is on <see cref="Vehicle"/>, so a
    /// wheel, a shadow probe or a placement probe can tell the road from another car (P1: wheels used to stand on bumpers and
    /// wrecks because every cast used <c>~0</c>). Loose debris (wheels, panels) will be on <see cref="Debris"/>.
    /// This is not the render layer: <c>CarReflectionProbe.CarLayer</c> (30) is for renderers only.
    /// </summary>
    public static class VeyraLayers
    {
        public const int Vehicle = 8, Debris = 9;
        public const string VehicleName = "Vehicle", DebrisName = "Debris";

        // built-in layers a ground query never wants: TransparentFX 1, Ignore Raycast 2, Water 4 (the sea and lakes are visual; a
        // future water collider must not count as ground), UI 5
        const int NotGround = (1 << 1) | (1 << 2) | (1 << 4) | (1 << 5);

        /// <summary>
        /// The static world: what a wheel may stand on, what a shadow or placement probe sees as the ground and what blocks the
        /// chase camera. Everything except the vehicle and debris layers and <see cref="NotGround"/>.
        /// </summary>
        public const int WorldMask = ~((1 << Vehicle) | (1 << Debris) | NotGround);

        /// <summary>What a weapon shot can hit: everything a raycast sees by default (vehicles and debris included).</summary>
        public static int CombatMask => Physics.DefaultRaycastLayers;
    }
}
