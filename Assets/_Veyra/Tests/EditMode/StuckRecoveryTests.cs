using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.Assists;
using VeyraCity.Gameplay;
using VeyraCity.Racing;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Tests
{
    /// <summary>
    /// P4: the stuck rule. Holding the throttle on the race grid, with the brake or handbrake on (a burnout) or just waiting is never
    /// stuck; throttle against a wall is, and the answer is a prompt, never an upward push. A placed car stands at its rest height.
    /// </summary>
    public class StuckRecoveryTests
    {
        const string KiteDef = "Assets/_Veyra/Data/Vehicles/Kite_Stock_RWD.asset";
        const string CasualPreset = "Assets/_Veyra/Data/Assists/Casual.asset";
        const string Asphalt = "Assets/_Veyra/Data/Surfaces/dry_asphalt.asset";

        static VehicleTestHarness Make()
        {
            var def = AssetDatabase.LoadAssetAtPath<VehicleDefinition>(KiteDef);
            var preset = AssetDatabase.LoadAssetAtPath<AssistPreset>(CasualPreset);
            var surface = AssetDatabase.LoadAssetAtPath<SurfaceDefinition>(Asphalt);
            if (def == null || preset == null || surface == null) Assert.Ignore("vehicle data assets missing");
            var h = VehicleTestHarness.Create(def, preset, surface, 100f, AssetDatabase.LoadAssetAtPath<HandlingFeel>("Assets/_Veyra/Data/Vehicles/HandlingFeel_Arcade.asset"));
            h.Settle();
            return h;
        }

        [Test]
        public void ThePushingRule_NeedsThrottleWithNoBrakeOrHandbrake_OrAReverseRequest()
        {
            Assert.IsTrue(StuckRecovery.IsPushing(new VehicleControls { Throttle = 1f }), "throttle");
            Assert.IsFalse(StuckRecovery.IsPushing(new VehicleControls { Throttle = 0.2f }), "a light throttle is not pushing");
            Assert.IsFalse(StuckRecovery.IsPushing(new VehicleControls { Throttle = 1f, Brake = 1f }), "the race grid holds the brake");
            Assert.IsFalse(StuckRecovery.IsPushing(new VehicleControls { Throttle = 1f, Handbrake = 1f }), "a burnout holds the handbrake");
            Assert.IsTrue(StuckRecovery.IsPushing(new VehicleControls { WantsReverse = true, Brake = 1f }), "brake at a standstill is the reverse request");
            Assert.IsTrue(StuckRecovery.IsPushing(new VehicleControls { WantsReverse = true, Throttle = 1f }), "the processed controls reverse with the throttle and the reverse flag");
            Assert.IsFalse(StuckRecovery.IsPushing(new VehicleControls { WantsReverse = true, Brake = 1f, Handbrake = 1f }), "reverse with the handbrake on");
        }

        /// <summary>Drives a Kite at a wall with the given controls, ticking a StuckRecovery; returns what it did and the largest vertical speed.</summary>
        static (int prompts, int respawns, float maxVy, float promptAt) PushAgainstAWall(float seconds, float throttle, float brake, float handbrake, System.Func<bool> suspended, System.Func<bool> heldInTraffic = null)
        {
            using var h = Make();
            var v = h.Vehicle;
            h.AddWall(new Vector3(0f, 1f, 5f), new Vector3(10f, 2f, 0.5f), 0f);
            Physics.SyncTransforms();
            var stuck = v.gameObject.AddComponent<StuckRecovery>();
            stuck.Bind(v);
            stuck.Suspended = suspended;
            stuck.HeldInTraffic = heldInTraffic;
            float promptAt = -1f, maxVy = 0f;
            h.Script.Policy = veh => new DriverIntent { Throttle = throttle, Brake = brake, Handbrake = handbrake };
            for (int i = 0; i < h.StepsFor(seconds); i++)
            {
                h.Step();
                stuck.Tick(h.Dt);
                maxVy = Mathf.Max(maxVy, Mathf.Abs(v.Body.linearVelocity.y));
                if (promptAt < 0f && stuck.PromptActive) promptAt = h.Time;
            }
            var result = (stuck.Prompts, stuck.Respawns, maxVy, promptAt);
            Object.DestroyImmediate(stuck);
            return result;
        }

        [Test]
        public void ThrottleAgainstAWall_RaisesThePrompt_AfterAboutFourSeconds_WithoutPushingTheCarUp()
        {
            var r = PushAgainstAWall(9f, 1f, 0f, 0f, null);   // the window starts with the push (the approach is inside it); the automatic reset comes at 10 s
            Debug.Log($"[P4] throttle against a wall: prompt at {r.promptAt:0.0} s, prompts {r.prompts}, max |vy| {r.maxVy:0.00} m/s");
            Assert.Greater(r.promptAt, 4f, "not before the car has stopped and the 4 s window has run");
            Assert.Less(r.promptAt, 9f, "and not much after it");
            Assert.Less(r.maxVy, 1.0f, "no upward nudge (the old rule added 2.6 m/s)");
            Assert.AreEqual(0, r.respawns, "the automatic reset waits for its own, longer window");
        }

        [Test]
        public void TheBrakeHeld_TheHandbrakeHeld_OrASuspendedRule_IsNeverStuck()
        {
            Assert.AreEqual(0, PushAgainstAWall(7f, 1f, 1f, 0f, null).prompts, "brake held (the race grid)");
            Assert.AreEqual(0, PushAgainstAWall(7f, 1f, 0f, 1f, null).prompts, "handbrake held (a burnout)");
            Assert.AreEqual(0, PushAgainstAWall(7f, 1f, 0f, 0f, () => true).prompts, "suspended: the race grid and countdown");
        }

        [Test]
        public void QueuedBehindAStoppedCar_WithHalfThrottle_GetsThePromptButNoAutomaticPlacement()
        {
            // P5: the wall stands in for a stopped car the driver keeps pushing against; HeldInTraffic is what GameFlow binds to
            // TrafficSystem.TouchingInLane. The car stops within 3 m of where it starts, so the window runs from the start: 14 s is well
            // past the 10 s automatic-placement window.
            var r = PushAgainstAWall(14f, 0.5f, 0f, 0f, null, () => true);
            Debug.Log($"[P5] queued with half throttle for 14 s: prompt at {r.promptAt:0.0} s, prompts {r.prompts}, placements {r.respawns}");
            Assert.Greater(r.prompts, 0, "half throttle is pushing: the prompt may show");
            Assert.AreEqual(0, r.respawns, "held in traffic: never placed by itself");
        }

        [Test]
        public void AWigglingCarWedgedBetweenTwoWalls_IsStuckToo()
        {
            // the AI's recovery wiggle: throttle for 1.5 s, reverse for 1.5 s, in a pocket too short to get out of
            using var h = Make();
            var v = h.Vehicle;
            h.AddWall(new Vector3(0f, 1f, 5f), new Vector3(10f, 2f, 0.5f), 0f);
            h.AddWall(new Vector3(0f, 1f, -4.2f), new Vector3(10f, 2f, 0.5f), 0f);
            Physics.SyncTransforms();
            var stuck = v.gameObject.AddComponent<StuckRecovery>();
            stuck.Bind(v);
            float t0 = h.Time, promptAt = -1f;
            h.Script.Policy = veh => ((h.Time - t0) % 3f) < 1.5f ? new DriverIntent { Throttle = 1f } : new DriverIntent { Brake = 1f };
            for (int i = 0; i < h.StepsFor(14f); i++)
            {
                h.Step();
                stuck.Tick(h.Dt);
                if (promptAt < 0f && stuck.PromptActive) promptAt = h.Time - t0;
            }
            Debug.Log($"[P4] wiggling in a pocket: prompt at {promptAt:0.0} s, prompts {stuck.Prompts}, respawns {stuck.Respawns}");
            Object.DestroyImmediate(stuck);
            Assert.Greater(promptAt, 0f, "a car that wiggles inside a pocket gets the prompt (net movement is nil)");
        }

        [Test]
        public void ACarStandingOnItsWheels_SitsAtItsRestHeight_AndAPlacedCarStartsThereAtRest()
        {
            using var h = Make();
            var v = h.Vehicle;
            float restY = v.transform.position.y;   // the ground is at y = 0
            Debug.Log($"[P4] rest height: computed {v.RestHeight:0.000} m, settled origin at {restY:0.000} m");
            Assert.AreEqual(v.RestHeight, restY, 0.03f, "the rest height from the definition matches where the suspension settles");
            v.Body.linearVelocity = new Vector3(3f, 2f, 5f);
            VehiclePlacement.Place(v, new Vector3(0f, 0f, 0f), Quaternion.identity);
            Assert.AreEqual(restY, v.transform.position.y, 0.05f, "placed at the rest height, not 0.4 m above it");
            Assert.AreEqual(0f, v.Body.linearVelocity.magnitude, 1e-4f, "placed at rest");
        }
    }
}
