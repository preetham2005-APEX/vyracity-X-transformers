using UnityEngine;
using VeyraCity.Core;

namespace VeyraCity.AI
{
    /// <summary>
    /// Four wheels for a car that is not a <c>VehicleController</c> (traffic and parked cars, P5): when its rigidbody is dynamic it
    /// stands on four spring-damper rays at its model's ground height, rolls along its length, grips sideways and slows down with
    /// <see cref="Brake"/> (1 = parking brake). Without it a dynamic traffic car dropped onto its body collider (0.22 m above the
    /// model's wheels) and sled on its belly (BUG-177); with it a crashed car rolls and stops like a car. Wheel positions come from
    /// the collider bounds (axles at 32 % of the length, track 84 % of the width). Kinematic bodies are left alone.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RollingBody : MonoBehaviour
    {
        [Tooltip("Parking / panic brake, 0..1: the share of the tyres' grip that slows the car")] [Range(0f, 1f)] public float Brake;
        [Tooltip("Tyre friction coefficient (sideways grip and braking)")] public float Mu = 0.9f;
        [Tooltip("Rolling resistance as a share of the wheel load")] public float RollingResistance = 0.02f;
        [Tooltip("How far the spring is compressed with the car standing still, m")] public float StaticCompression = 0.08f;
        [Tooltip("Height of the spring mounts above the model's ground, m")] public float MountHeight = 0.5f;
        /// <summary>
        /// Front-wheel steering angle, radians (+ = right), set each step by a driver (the traffic lane servo). The rear wheels never
        /// steer: with all four wheels gripping straight ahead the tyres held a dynamic car on a straight line however hard a yaw
        /// torque pushed it, and it ran wide off every junction curve.
        /// </summary>
        [System.NonSerialized] public float Steer;

        const int Wheels = 4;
        float wheelbase = 2.8f;
        /// <summary>Front to rear axle, m (from the collider layout; 2.8 until <see cref="Configure"/> has run).</summary>
        public float Wheelbase => wheelbase;
        /// <summary>Below this speed (m/s) a braked car sticks to where it stopped (static friction); a push the tyres cannot hold breaks it free.</summary>
        const float StickSpeed = 0.05f;
        /// <summary>How fast (s) a stuck car is pulled back to its resting point.</summary>
        const float StickTime = 0.5f;
        Rigidbody rb;
        readonly Vector3[] mounts = new Vector3[Wheels];
        bool ready, stuck;
        Vector3 restPoint;
        /// <summary>Wheels touching the ground at the last step (tests, debugging).</summary>
        public int Grounded { get; private set; }

        /// <summary>Builds the wheel layout from the body's colliders; called on first use, public so a test can force it.</summary>
        public void Configure()
        {
            rb = GetComponent<Rigidbody>();
            var b = new Bounds(Vector3.zero, Vector3.zero);
            bool any = false;
            foreach (var c in GetComponentsInChildren<Collider>(true))
            {
                if (!c.enabled) continue;   // T1: the TippedHull box (disabled while upright) is not where the wheels go
                var wb = c.bounds;   // world-space, axis aligned: fine for a car standing level
                var local = new Bounds(transform.InverseTransformPoint(wb.center), Vector3.zero);
                local.Encapsulate(transform.InverseTransformPoint(wb.min));
                local.Encapsulate(transform.InverseTransformPoint(wb.max));
                if (!any) { b = local; any = true; } else b.Encapsulate(local);
            }
            float length = any ? Mathf.Max(2.5f, b.size.z) : 4.4f, width = any ? Mathf.Max(1.4f, b.size.x) : 1.8f;
            float x = 0.42f * width, z = 0.32f * length;
            mounts[0] = new Vector3(-x, MountHeight, z); mounts[1] = new Vector3(x, MountHeight, z);
            mounts[2] = new Vector3(-x, MountHeight, -z); mounts[3] = new Vector3(x, MountHeight, -z);
            wheelbase = 2f * z;
            // a car's centre of mass is low (about 0.55 m); the box collider's centre (0.9 m) would tip it over under the sideways grip
            rb.centerOfMass = new Vector3(any ? b.center.x : 0f, 0.55f, any ? b.center.z : 0f);
            ready = true;
        }

        void FixedUpdate() => Step(Time.fixedDeltaTime);

        /// <summary>One physics step of the wheels (public so a script-simulated test can drive it).</summary>
        public void Step(float dt)
        {
            if (!ready) Configure();
            if (rb == null || rb.isKinematic || dt <= 0f) { Grounded = 0; stuck = false; return; }
            long fc0 = FrameCost.Start();
            // static friction: a braked car at rest is held to the point where it stopped. Without it the springs' small push along the
            // body (a car settles a little pitched or rolled on a slope) crept it 1-4 cm a minute; the pull-back stays inside the grip
            // limits below, so a push the tyres cannot hold still moves the car and it sticks again where it stops.
            bool holding = Brake > 0.5f && rb.linearVelocity.sqrMagnitude < StickSpeed * StickSpeed;
            if (holding && !stuck) restPoint = rb.position;
            stuck = holding;
            Vector3 vHold = stuck ? (restPoint - rb.position) / StickTime : Vector3.zero;
            vHold.y = 0f;   // the springs own the height; only the ground-plane position is held
            float g = Physics.gravity.magnitude, m = rb.mass;
            float k = m * g / Wheels / Mathf.Max(0.02f, StaticCompression);
            float c = 0.45f * 2f * Mathf.Sqrt(k * m / Wheels);   // about 45 % of critical damping per corner
            float restLength = MountHeight + StaticCompression, reach = restLength + 0.15f;
            Vector3 up = transform.up, fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = transform.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 fwdSteered = Steer != 0f ? Quaternion.AngleAxis(Steer * Mathf.Rad2Deg, Vector3.up) * fwd : fwd;   // wheels 0 and 1 are the front axle
            Vector3 rightSteered = Vector3.Cross(Vector3.up, fwdSteered);
            int grounded = 0;
            for (int i = 0; i < Wheels; i++)
            {
                Vector3 origin = transform.TransformPoint(mounts[i]);
                if (!Physics.Raycast(origin, -up, out var hit, reach, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore)) continue;
                grounded++;
                float compression = restLength - hit.distance;
                float vUp = Vector3.Dot(rb.GetPointVelocity(hit.point), up);
                float load = Mathf.Clamp(k * compression - c * vUp, 0f, 3f * m * g / Wheels);   // never pulls, never more than 3 x its share
                rb.AddForceAtPosition(up * load, hit.point, ForceMode.Force);
                // grip: slide-limited friction at the contact, in the ground plane. Each corner's share stops its slide in one step
                // and also holds gravity's pull along the slope during that step; without that term a braked car kept g·sinθ·dt
                // (1 cm/s on a 10 % grade) and crept downhill for ever.
                Vector3 wheelFwd = i < 2 ? fwdSteered : fwd, wheelRight = i < 2 ? rightSteered : right;
                Vector3 fwdT = Vector3.ProjectOnPlane(wheelFwd, hit.normal).normalized, rightT = Vector3.ProjectOnPlane(wheelRight, hit.normal).normalized;
                Vector3 v = rb.GetPointVelocity(hit.point) - vHold, gravity = Physics.gravity;
                float limit = Mu * load, share = m / Wheels;
                float lateral = Mathf.Clamp(-(Vector3.Dot(v, rightT) / dt + Vector3.Dot(gravity, rightT)) * share, -limit, limit);
                float drag = RollingResistance * load + Brake * Mu * load;
                float longitudinal = Mathf.Clamp(-(Vector3.Dot(v, fwdT) / dt + Vector3.Dot(gravity, fwdT)) * share, -drag, drag);
                rb.AddForceAtPosition(rightT * lateral + fwdT * longitudinal, hit.point, ForceMode.Force);
            }
            Grounded = grounded;
            FrameCost.Stop("RollingBody", fc0);
        }
    }
}
