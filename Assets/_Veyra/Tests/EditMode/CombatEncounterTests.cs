using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Gameplay;
using VeyraCity.UI;
using VeyraCity.VehiclePhysics;
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>
    /// T6: enemies that fight back. Waves grow; weapon damage depends on the target (traffic, the player, another drivable car) and the
    /// shipped values give the brief's fight lengths; a hostile fires only with a line of sight and the player in its cone; the player's
    /// auto-aim takes the hostile list and never a wreck; the HUD's off-screen arrows sit on the screen edge toward the hostile.
    /// </summary>
    public class CombatEncounterTests
    {
        const string DurabilityAsset = "Assets/_Veyra/Data/Combat/VehicleDurability.asset";
        const string FormAsset = "Assets/_Veyra/Data/Combat/CombatForm_Assault.asset";

        [Test]
        public void Waves_GrowInCountAndSkill()
        {
            var p = CombatEncounterProfile.Defaults;
            Assert.AreEqual(2, p.CountFor(1), "the first wave: 2 hostiles");
            Assert.AreEqual(3, p.CountFor(2));
            Assert.AreEqual(4, p.CountFor(3));
            Assert.AreEqual(4, p.CountFor(9), "never more than 4 at once");
            Assert.Less(p.SkillFor(1), p.SkillFor(2), "skill rises");
            Assert.LessOrEqual(p.SkillFor(20), p.SkillMax);
        }

        [Test]
        public void WeaponDamage_DependsOnTheTarget_AndGivesTheBriefsFightLengths()
        {
            var d = AssetDatabase.LoadAssetAtPath<VehicleDurabilityProfile>(DurabilityAsset);
            var form = AssetDatabase.LoadAssetAtPath<CombatFormProfile>(FormAsset);
            if (d == null || form == null) Assert.Ignore("combat assets missing");
            Assert.AreEqual(d.WeaponHitDamage, VehicleHealth.WeaponDamage(d, VehicleHealth.Kind.Traffic, false), "traffic: as before (4 hits)");
            Assert.AreEqual(d.WeaponHitDamage, VehicleHealth.WeaponDamage(d, VehicleHealth.Kind.Parked, false));
            Assert.AreEqual(d.PlayerWeaponHitDamage, VehicleHealth.WeaponDamage(d, VehicleHealth.Kind.Car, true), "the player");
            Assert.AreEqual(d.CarWeaponHitDamage, VehicleHealth.WeaponDamage(d, VehicleHealth.Kind.Car, false), "a hostile or a rival");
            // the player holds the trigger on one hostile and 90 % of the shots land (C3: the lock key lands nearly all): 6-10 s (the brief)
            float kill = FireUntil(form, d.CarHealth / d.CarWeaponHitDamage, 0.9f, 0f, 0f);
            // C3: even with every shot landing, one full cell (~25 shots) does not kill a hostile
            float allHit = FireUntil(form, d.CarHealth / d.CarWeaponHitDamage, 1f, 0f, 0f);
            // one hostile at skill 0.55 fires in bursts (stop under 10 % of the cell, start over 76 %) and half its shots land: 15-25 s
            var hostile = Object.Instantiate(form);
            // T6 follow-up: the shipped encounter asset (it overrides the code defaults), as the game plays it
            var enc = AssetDatabase.LoadAssetAtPath<CombatEncounterProfile>("Assets/_Veyra/Data/Combat/CombatEncounter.asset");
            if (enc == null) enc = CombatEncounterProfile.Defaults;
            hostile.ShotsPerSecond = enc.WeaponShotsPerSecond;
            var t = enc.Driver;
            float survive = FireUntil(hostile, d.CarHealth / d.PlayerWeaponHitDamage, 0.5f, t.BurstStop, Mathf.Lerp(t.BurstStartLow, t.BurstStartHigh, 0.55f));
            Object.DestroyImmediate(hostile);
            Debug.Log($"[T6] balance: the player destroys a hostile in {kill:0.0} s of fire at 90 % hits ({allHit:0.0} s with every hit); the player survives {survive:0.0} s of one hostile's fire at 50 %");
            Assert.That(kill, Is.InRange(6f, 10f), "player vs one hostile: 6-10 s of accurate fire");
            Assert.That(allHit, Is.GreaterThanOrEqualTo(6f), "a full cell never kills a hostile, even with every shot landing");
            Assert.That(survive, Is.InRange(15f, 25f), "the player survives 15-25 s of one hostile's focused fire");
        }

        /// <summary>Seconds of fire until <paramref name="hits"/> land at <paramref name="accuracy"/>, the trigger held (or in bursts between
        /// the cell shares <paramref name="stop"/> and <paramref name="start"/> when start > 0).</summary>
        static float FireUntil(CombatFormProfile p, float hits, float accuracy, float stop, float start)
        {
            var w = CombatMath.WeaponState.Full(p);
            float landed = 0f, t = 0f;
            bool bursting = true;
            const float dt = 0.01f;
            while (landed < hits - 1e-3f && t < 120f)
            {
                w.Tick(dt, p);
                float e = w.Energy / p.EnergyMax;
                if (start > 0f) { if (bursting && e < stop) bursting = false; else if (!bursting && e > start) bursting = true; }
                if (bursting && w.TryFire(p)) landed += accuracy;
                t += dt;
            }
            return t;
        }

        [Test]
        public void Hostile_FiresOnlyWithALineOfSight_AndThePlayerInItsCone()
        {
            using (var r = new CombatTestRig())
            {
                var hostile = r.H.Vehicle;
                var t = hostile.transform;
                var target = VehicleFactory.Create(CombatTestRig.KiteDefinition(), null, CombatTestRig.DryAsphalt(), t.position + t.forward * 30f, t.rotation, false);
                target.Body.isKinematic = true;
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.transform.position = t.position + t.forward * 15f + Vector3.up * 1.5f;
                wall.transform.localScale = new Vector3(8f, 4f, 0.5f);
                var ai = hostile.gameObject.AddComponent<CombatAIDriver>();
                try
                {
                    ai.Init(hostile, target, 0.6f, new CombatAITuning(), null);
                    bool armed = true;
                    ai.Armed = () => armed;
                    ai.Energy01 = () => 1f;
                    ai.Health01 = () => 1f;
                    Physics.SyncTransforms();
                    bool everFired = Run(ai, 2f);
                    Assert.IsFalse(everFired, "a wall in the way: no shot");
                    Assert.IsFalse(ai.HasLineOfSight);
                    Object.DestroyImmediate(wall);
                    Physics.SyncTransforms();
                    Assert.IsTrue(Run(ai, 2f), "a clear line and the player ahead: it fires (after its reaction time)");
                    Assert.AreEqual(CombatAIDriver.Mode.Engage, ai.State, "near, with a line of sight: engaging");
                    armed = false;
                    Assert.IsFalse(Run(ai, 0.3f, out bool asked), "turret stowed: no shot");
                    Assert.IsTrue(asked, "and it asks for the turret");
                    armed = true;
                    target.Body.position = t.position + t.right * 25f;   // beside it, outside the 24 degree cone
                    target.transform.position = target.Body.position;
                    Physics.SyncTransforms();
                    Assert.IsFalse(Run(ai, 1.5f), "the player outside its cone: no shot");
                }
                finally
                {
                    if (wall != null) Object.DestroyImmediate(wall);
                    Object.DestroyImmediate(target.gameObject);
                }
            }
        }

        [Test]
        public void Hostile_PullsOutOnlyIntoAClearLane_AndGoesBackForAnOncomingCar()
        {
            // T6 follow-up (BUG-253): the next lane is checked as far as an oncoming car closes in (84 m at 10 m/s), not only as far as the
            // hostile's own look-ahead (26 m), and a car coming at it ends an overtake
            using (var r = new CombatTestRig())
            {
                var hostile = r.H.Vehicle;
                var origin = new Vector3(0f, 0f, 8000f);   // outside the city: no road near, so no route (it drives at the goal)
                hostile.ResetTo(origin + Vector3.up * 0.6f, Quaternion.identity);
                r.H.Settle(1f);
                var target = VehicleFactory.Create(CombatTestRig.KiteDefinition(), null, CombatTestRig.DryAsphalt(), origin + Vector3.forward * 500f, Quaternion.identity, false);
                target.Body.isKinematic = true;
                var stopped = Box(origin + new Vector3(0f, 0.8f, 26f), true);
                var coming = Box(origin + new Vector3(-3.4f, 0.8f, 75f), false);
                var ai = hostile.gameObject.AddComponent<CombatAIDriver>();
                try
                {
                    ai.Init(hostile, target, 0.6f, new CombatAITuning(), null);
                    ai.Armed = () => false;
                    ai.Energy01 = () => 1f;
                    ai.Health01 = () => 1f;
                    Decide(r.H, ai);
                    Assert.IsFalse(ai.Overtaking, "a car in the next lane 70 m ahead (past its own 26 m look-ahead): it waits behind the stopped car");
                    coming.transform.position = origin + new Vector3(-3.4f, 0.8f, -200f);   // gone by (moved through the transform: SyncTransforms carries it)
                    Decide(r.H, ai);
                    Assert.IsTrue(ai.Overtaking, "the next lane clear: it pulls out round the stopped car");
                    stopped.transform.position = origin + new Vector3(30f, 0.8f, 0f);   // out of its way
                    var p = hostile.transform.position;
                    coming.transform.position = new Vector3(p.x, 0.8f, p.z + 30f);
                    coming.linearVelocity = new Vector3(0f, 0f, -12f);
                    Decide(r.H, ai);
                    Assert.IsFalse(ai.Overtaking, "a car coming at it: back to its own lane");
                }
                finally
                {
                    Object.DestroyImmediate(stopped.gameObject);
                    Object.DestroyImmediate(coming.gameObject);
                    Object.DestroyImmediate(target.gameObject);
                }
            }
        }

        [Test]
        public void Hostile_SlowsForACarCrossingItsPath_NotForOneInItsLaneOrTheNext()
        {
            // T6 follow-up (BUG-257): a hostile at 25 m/s with a junction 40 m ahead
            Vector3 me = Vector3.zero, fwd = Vector3.forward;
            const float v = 25f;
            float crossing = CombatAIDriver.CrossingLimit(me, fwd, v, new Vector3(15f, 0f, 40f), Vector3.left, 10f);
            Assert.Less(crossing, v - 5f, "a car on the cross street, 15 m out at 10 m/s, would meet it in the junction: it slows");
            Assert.Greater(crossing, 0f, "far enough out to roll on while it brakes");
            Assert.AreEqual(float.MaxValue, CombatAIDriver.CrossingLimit(me, fwd, v, new Vector3(-5f, 0f, 40f), Vector3.left, 10f), "already across: no limit");
            Assert.AreEqual(float.MaxValue, CombatAIDriver.CrossingLimit(me, fwd, v, new Vector3(60f, 0f, 40f), Vector3.left, 10f), "it gets there long after this car has gone: no limit");
            Assert.AreEqual(float.MaxValue, CombatAIDriver.CrossingLimit(me, fwd, v, new Vector3(9f, 0f, 40f), Vector3.left, 0f), "waiting at its stop line: no limit (an empty red light is still run)");
            Assert.AreEqual(float.MaxValue, CombatAIDriver.CrossingLimit(me, fwd, v, new Vector3(-3.4f, 0f, 30f), Vector3.back, 14f), "oncoming in the next lane: Avoid's, not a crossing");
            Assert.AreEqual(0f, CombatAIDriver.CrossingLimit(me, fwd, 0f, new Vector3(12f, 0f, 3f), Vector3.left, 10f), 1e-4f, "stopped at the junction with a car about to cross in front: it waits");
        }

        /// <summary>One physics step at 10 m/s, then one decision of the hostile.</summary>
        static void Decide(VehicleTestHarness h, CombatAIDriver ai)
        {
            h.Vehicle.Body.linearVelocity = h.Vehicle.transform.forward * 10f;
            Physics.SyncTransforms();
            h.Step();
            ai.ReadIntent();
        }

        /// <summary>A car-sized box with a body: kinematic (a stopped car) or free and weightless (it keeps the velocity it is given).</summary>
        static Rigidbody Box(Vector3 at, bool kinematic)
        {
            var go = new GameObject("TestCar");
            go.transform.position = at;
            go.AddComponent<BoxCollider>().size = new Vector3(1.9f, 1.5f, 4.5f);
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = kinematic;
            rb.useGravity = false;
            rb.linearDamping = 0f;
            rb.constraints = RigidbodyConstraints.FreezeRotation;
            return rb;
        }

        static bool Run(CombatAIDriver ai, float seconds) => Run(ai, seconds, out _);

        static bool Run(CombatAIDriver ai, float seconds, out bool toggled)
        {
            bool fired = false;
            toggled = false;
            for (int i = 0; i < Mathf.RoundToInt(seconds / Time.fixedDeltaTime); i++)
            {
                ai.ReadIntent();
                var c = ai.ReadCombatIntent();
                fired |= c.Fire;
                toggled |= c.ToggleTransform;
            }
            return fired;
        }

        [Test]
        public void PlayerAutoAim_TakesTheHostiles_NeverAWreck()
        {
            using (var r = new CombatTestRig())
            {
                var t = r.H.Vehicle.transform;
                var hostile = VehicleFactory.Create(CombatTestRig.KiteDefinition(), null, CombatTestRig.DryAsphalt(), t.position + t.forward * 25f, t.rotation, false);
                hostile.Body.isKinematic = true;
                var p = ScriptableObject.CreateInstance<VehicleDurabilityProfile>();
                try
                {
                    var health = hostile.gameObject.AddComponent<VehicleHealth>();
                    health.Bind(p, VehicleHealth.Kind.Car);
                    Physics.SyncTransforms();
                    r.Deploy();
                    r.Combat.ExtraTargets = new List<VehicleController> { hostile };
                    r.Run(0.5f);
                    Assert.AreEqual(hostile.Body, r.Combat.Target, "the hostile ahead is tracked");
                    while (health.Condition != VehicleHealth.State.Destroyed) health.TakeHit(hostile.transform.position);
                    r.Run(0.3f);
                    Assert.IsNull(r.Combat.Target, "a destroyed hostile is dropped");
                }
                finally
                {
                    Object.DestroyImmediate(hostile.gameObject);
                    Object.DestroyImmediate(p);
                }
            }
        }

        [Test]
        public void HostileWeapon_NeverFiresWithoutAClearShot()
        {
            // T6 (AI4): a hostile's weapon fires only when the next barrel has a clear line to the car it tracks
            using (var r = new CombatTestRig())
            {
                var t = r.H.Vehicle.transform;
                var target = VehicleFactory.Create(CombatTestRig.KiteDefinition(), null, CombatTestRig.DryAsphalt(), t.position + t.forward * 25f, t.rotation, false);
                target.Body.isKinematic = true;
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.transform.position = t.position + t.forward * 12f + Vector3.up * 1.5f;
                wall.transform.localScale = new Vector3(8f, 4f, 0.5f);
                try
                {
                    Physics.SyncTransforms();
                    r.Deploy();
                    r.Combat.ExtraTargets = new List<VehicleController> { target };
                    r.Combat.RequireClearShot = true;
                    r.Trigger.Fire = true;
                    r.Run(1f);
                    Assert.AreEqual(0, r.Combat.ShotsFired, "a wall in the way: not one shot");
                    Object.DestroyImmediate(wall);
                    Physics.SyncTransforms();
                    r.Run(1f);
                    Assert.Greater(r.Combat.ShotsFired, 0, "a clear line: it fires");
                    r.Combat.ExtraTargets = null;
                    r.Run(0.2f);   // the next target scan (10 Hz) drops it
                    int shots = r.Combat.ShotsFired;
                    r.Run(1f);
                    Assert.AreEqual(shots, r.Combat.ShotsFired, "nothing tracked: no blind fire");
                }
                finally
                {
                    if (wall != null) Object.DestroyImmediate(wall);
                    Object.DestroyImmediate(target.gameObject);
                }
            }
        }

        [Test]
        public void OffScreenArrows_SitOnTheEdge_TowardTheHostile()
        {
            Vector2 right = HudController.EdgeMarker(new Vector3(3000f, 450f, 10f), 1600f, 900f, 70f, out float a);
            Assert.AreEqual(1600f - 70f, right.x, 1f, "a hostile far right: on the right edge");
            Assert.AreEqual(90f, a, 1f, "pointing right");
            HudController.EdgeMarker(new Vector3(800f, 1200f, -10f), 1600f, 900f, 70f, out float behind);
            Assert.AreEqual(180f, Mathf.Abs(behind), 1f, "a hostile behind (projected above, mirrored): pointing down");
        }
    }
}
