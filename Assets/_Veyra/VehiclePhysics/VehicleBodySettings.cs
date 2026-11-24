using UnityEngine;

namespace VeyraCity.VehiclePhysics
{
    /// <summary>
    /// How every vehicle rigidbody is set up for contact (P3): interpolation and continuous collision for the cars that are drawn,
    /// and the contact solver values that make car-to-car and car-to-wall hits behave like heavy bodies instead of the project
    /// defaults (10 m/s depenetration, one velocity iteration), under which a car pressed into another was pushed out at 10 m/s
    /// and a pile-up jittered. One versioned asset (<c>Data/Vehicles/VehicleBodySettings.asset</c>, referenced by the game
    /// database); without it the code defaults below apply. Used by <c>VehicleFactory</c> (player and rivals), the traffic and the
    /// parked cars.
    /// </summary>
    [CreateAssetMenu(menuName = "Veyra/Vehicle Body Settings", fileName = "VehicleBodySettings")]
    public sealed class VehicleBodySettings : ScriptableObject
    {
        [Tooltip("Bump when tuning changes; recorded in telemetry")] public int TuningVersion = 1;

        [Header("Rendered cars (player, rivals)")]
        [Tooltip("Interpolate the rigidbody: 100 Hz physics on a 144 Hz display judders without it (AI rivals had none before P3)")] public bool Interpolate = true;
        [Tooltip("Continuous collision for the cars that are drawn; ContinuousDynamic also sweeps against other moving bodies (the tunnelling test of card C3 was run with it)")]
        public CollisionDetectionMode CollisionDetection = CollisionDetectionMode.ContinuousDynamic;

        [Header("Contact solver (every vehicle body, traffic and parked cars included)")]
        [Tooltip("Fastest a vehicle body is pushed out of an overlap, m/s. The project default of 10 m/s threw cars apart on first contact")]
        [Range(0.5f, 10f)] public float MaxDepenetrationVelocity = 2f;
        [Tooltip("Position iterations per body (8-12 keeps a stack of cars from sinking into each other)")] [Range(6, 20)] public int SolverIterations = 10;
        [Tooltip("Velocity iterations per body (the default is 1: contacts resolve in one pass and bounce)")] [Range(1, 12)] public int SolverVelocityIterations = 5;

        static VehicleBodySettings active;

        /// <summary>The settings in force: the asset the game database assigned, else a code-default instance.</summary>
        public static VehicleBodySettings Active
        {
            get
            {
                if (active == null)
                {
                    active = CreateInstance<VehicleBodySettings>();
                    active.name = "VehicleBodySettings (code defaults)";
                    active.hideFlags = HideFlags.HideAndDontSave;
                }
                return active;
            }
            set => active = value;
        }

        /// <summary>A body that is drawn (player or rival): interpolation, continuous collision and the solver values.</summary>
        public void ApplyRendered(Rigidbody rb)
        {
            rb.interpolation = Interpolate ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
            rb.collisionDetectionMode = CollisionDetection;
            ApplySolver(rb);
        }

        /// <summary>Only the contact solver values (traffic and parked cars keep their own interpolation and collision mode).</summary>
        public void ApplySolver(Rigidbody rb)
        {
            rb.maxDepenetrationVelocity = MaxDepenetrationVelocity;
            rb.solverIterations = SolverIterations;
            rb.solverVelocityIterations = SolverVelocityIterations;
        }
    }
}
