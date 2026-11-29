using System;
using System.Collections.Generic;
using UnityEngine;
using VeyraCity.Core;
using VeyraCity.Racing;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// A stuck car can always get back on the road, without being thrown (P4; the old rule nudged the car 2.6 m/s up and 3.2 m/s
    /// sideways after 2.5 s of throttle without progress, which launched every player who revved on the race grid).
    /// <list type="bullet">
    /// <item><b>Stuck</b> means: the driver keeps pushing (throttle held with no brake or handbrake, or a reverse request) and the car stays
    /// within <see cref="ProgressMetres"/> of where the window began, below <see cref="FreeSpeed"/>, for the whole window; a wedged AI car
    /// that wiggles back and forth counts (its net movement is nil). With nothing else holding
    /// the car (no brake, no handbrake, not the grid) the only reason left is that something blocks it, so no wheel-spin evidence is
    /// required: measured (StuckRecoveryTests): a Kite pushing a wall at full throttle does not spin its wheels (0.1 m/s at the tyre).
    /// Brake or handbrake held (a burnout, a deliberate stop) and the race grid and countdown (<see cref="Suspended"/>) are never stuck.</item>
    /// <item>After <see cref="PromptSeconds"/> the HUD prompt asks the player to hold R (<see cref="PromptChanged"/>).</item>
    /// <item>After <see cref="AutoResetSeconds"/> the car is placed in the right-hand lane of the nearest at-grade road at its rest
    /// height with zero velocity, ghosted against nearby cars for <see cref="GhostSeconds"/> (<see cref="PlaceOnRoad"/>; the reset key uses the same call).</item>
    /// </list>
    /// Flips are handled by the upright assist in <c>VehicleController</c>, which asks for <see cref="PlaceOnRoad"/> only when it fails.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StuckRecovery : MonoBehaviour
    {
        [Tooltip("Seconds pushing without progress before the HUD asks the player to hold R")] public float PromptSeconds = 4f;
        [Tooltip("Seconds pushing without progress before the car is placed back on the road by itself")] public float AutoResetSeconds = 10f;
        [Tooltip("Above this speed (m/s) the car is moving freely and is never stuck")] public float FreeSpeed = 6f;
        [Tooltip("Less net movement than this (m) over the window counts as no progress (wiggling free and back stays inside it)")] public float ProgressMetres = 3f;
        [Tooltip("How far to look for a road, m")] public float RoadSearch = 480f;
        [Tooltip("After a placement the car passes through nearby cars for this many seconds, so it is not placed inside one")] public float GhostSeconds = 1.5f;

        /// <summary>True while the stuck rule must not count (the race grid and countdown, where holding the throttle is the point).</summary>
        public Func<bool> Suspended;
        /// <summary>
        /// True while the car is held up by traffic it is touching (P5: queued behind a stopped car with the throttle held). The prompt
        /// may still show, but the car is never placed by itself: the queue moves on, and holding R still works.
        /// </summary>
        public Func<bool> HeldInTraffic;
        /// <summary>Raised when the prompt appears (true) or goes (false).</summary>
        public event Action<StuckRecovery, bool> PromptChanged;
        /// <summary>Raised after a placement with its reason ("auto", "reset key", "flipped"): HUD toast, camera cut, telemetry, tests.</summary>
        public event Action<StuckRecovery, string> Recovered;
        public bool PromptActive { get; private set; }
        public int Prompts { get; private set; }
        public int Respawns { get; private set; }

        VehicleController car;
        float timer, ghostUntil;
        Vector3 anchor;
        readonly Collider[] ghostBuffer = new Collider[48];
        readonly List<(Collider a, Collider b)> ghosted = new List<(Collider, Collider)>();

        public void Bind(VehicleController v) { car = v; anchor = v.transform.position; }

        /// <summary>The driver is asking the car to move: throttle with no brake or handbrake, or a reverse request (brake held at a standstill).</summary>
        public static bool IsPushing(in VehicleControls c)
        {
            if (c.Handbrake > 0.1f) return false;
            // the processed controls drive in reverse with the throttle and the reverse flag (brake 0); a raw intent holds the brake at a standstill
            return (c.Throttle > 0.4f && c.Brake < 0.1f) || (c.WantsReverse && c.Brake > 0.4f);
        }

        void FixedUpdate() => Tick(Time.fixedDeltaTime);

        /// <summary>One physics step of the rule (public so the script-simulated tests can drive it).</summary>
        public void Tick(float dt)
        {
            if (car == null || !car.IsInitialised) return;
            if (Suspended != null && Suspended()) { Clear(car.transform.position); return; }
            Vector3 p = car.transform.position;
            // Net progress, not speed: a wedged AI car wiggles (reverse, forward, reverse) and was never still for a whole window.
            // Moving freely (fast, or more than ProgressMetres from where the window began) clears it; a gap in the pushing (the turn
            // between reverse and forward) only slows the clock.
            if (car.State.Speed > FreeSpeed || (p - anchor).sqrMagnitude > ProgressMetres * ProgressMetres) { Clear(p); return; }
            if (IsPushing(car.Controls)) timer += dt; else timer = Mathf.Max(0f, timer - 2f * dt);
            if (timer >= PromptSeconds && !PromptActive)
            {
                PromptActive = true;
                Prompts++;
                if (VehicleEventLog.Enabled) VehicleEventLog.Event("stuck_prompt", car.name, p, $"after {timer:0.0} s: throttle {car.Controls.Throttle:0.00}, brake {car.Controls.Brake:0.00}, {car.State.GroundedWheels} wheels down");
                PromptChanged?.Invoke(this, true);
            }
            if (timer >= AutoResetSeconds && (HeldInTraffic == null || !HeldInTraffic())) PlaceOnRoad("auto");
        }

        void Update()
        {
            if (ghosted.Count == 0 || Time.time < ghostUntil) return;
            foreach (var (a, b) in ghosted) if (a != null && b != null) Physics.IgnoreCollision(a, b, false);
            ghosted.Clear();
        }

        void Clear(Vector3 p)
        {
            timer = 0f;
            anchor = p;
            if (PromptActive) { PromptActive = false; PromptChanged?.Invoke(this, false); }
        }

        /// <summary>
        /// Puts the car in the right-hand lane of the nearest at-grade road (never on a bridge, tunnel or elevated section), facing
        /// along it, at its suspension's rest height with zero velocity, and lets it pass through nearby cars for
        /// <see cref="GhostSeconds"/>. Returns false when no road is near.
        /// </summary>
        public bool PlaceOnRoad(string reason)
        {
            if (car == null) return false;
            Vector3 from = car.transform.position;
            if (!VehiclePlacement.TryNearestLane(car, from, RoadSearch, out var ground, out var rotation, out var roadId, out float s)) return false;
            if (VehicleEventLog.Enabled) VehicleEventLog.Event("stuck_respawn", car.name, from, $"{reason}: to road {roadId} s={s:0}, {Vector3.Distance(from, ground):0.0} m away");
            VehiclePlacement.Place(car, ground, rotation);
            Ghost();
            Respawns++;
            Clear(car.transform.position);
            Recovered?.Invoke(this, reason);
            return true;
        }

        /// <summary>The car passes through the vehicles around it for <see cref="GhostSeconds"/> (so a placement never lands inside one); collision comes back when the time is up.</summary>
        void Ghost()
        {
            int n = Physics.OverlapSphereNonAlloc(car.transform.position, 14f, ghostBuffer, 1 << VeyraLayers.Vehicle, QueryTriggerInteraction.Ignore);
            var mine = car.GetComponentsInChildren<Collider>();
            for (int i = 0; i < n; i++)
            {
                var other = ghostBuffer[i];
                if (other == null || other.attachedRigidbody == car.Body) continue;
                foreach (var m in mine) { Physics.IgnoreCollision(m, other, true); ghosted.Add((m, other)); }
            }
            ghostUntil = Time.time + GhostSeconds;
        }
    }
}
