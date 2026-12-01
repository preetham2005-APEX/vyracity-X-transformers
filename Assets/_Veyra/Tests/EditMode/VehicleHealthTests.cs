using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VeyraCity.AI;
using VeyraCity.Assists;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>
    /// CB11: vehicle health. Hits take a car through Damaged and Critical (less power) to Destroyed (no throttle, brakes on); the
    /// destruction is bounded (CoM rise ≤ 1 m, spin ≤ 1.5 rad/s); a traffic car is disabled by its health with no lift; crashes
    /// damage only above the Δv threshold; the respawn shield blocks damage; a pooled car comes back whole.
    /// </summary>
    public class VehicleHealthTests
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
        public void Hits_TakeACar_ThroughDamagedAndCritical_ToDestroyed_AndTheControlsFollow()
        {
            using var h = Make();
            var p = ScriptableObject.CreateInstance<VehicleDurabilityProfile>();
            p.CarWeaponHitDamage = 20f;   // a drivable car (T6): 80 Healthy, 60 Healthy, 40 Damaged, 20 Critical, 0 Destroyed
            try
            {
                var health = h.Vehicle.gameObject.AddComponent<VehicleHealth>();
                health.Bind(p, VehicleHealth.Kind.Car, h.Driver);
                var seen = new List<VehicleHealth.State>();
                health.Changed += (_, s) => seen.Add(s);
                h.Script.Policy = v => new DriverIntent { Throttle = 1f, Steer = 0.5f };
                Vector3 at = h.Vehicle.transform.position;
                health.TakeHit(at); health.TakeHit(at);
                Assert.AreEqual(VehicleHealth.State.Healthy, health.Condition, "60 % is still healthy");
                health.TakeHit(at);
                Assert.AreEqual(VehicleHealth.State.Damaged, health.Condition);
                Assert.IsFalse(health.TakeHit(at), "not destroyed yet");
                Assert.AreEqual(VehicleHealth.State.Critical, health.Condition);
                h.Step();
                Assert.AreEqual(p.CriticalPower, h.Driver.LastControls.TorqueScale, 1e-3f, "critical: less power");
                Assert.Greater(h.Driver.LastControls.Throttle, 0.5f, "but the driver still drives");
                Assert.IsTrue(health.TakeHit(at), "the hit that destroys it says so");
                Assert.AreEqual(VehicleHealth.State.Destroyed, health.Condition);
                h.Step();
                var c = h.Driver.LastControls;
                Assert.AreEqual(0f, c.Throttle, "destroyed: no throttle");
                Assert.AreEqual(0f, c.Steer, "no steering");
                Assert.AreEqual(1f, c.Brake, "brakes on");
                Assert.AreEqual(1f, c.Handbrake, "handbrake on");
                CollectionAssert.AreEqual(new[] { VehicleHealth.State.Damaged, VehicleHealth.State.Critical, VehicleHealth.State.Destroyed }, seen);
                Assert.IsFalse(health.TakeHit(at), "a destroyed car takes no more damage");
            }
            finally { Object.DestroyImmediate(p); }
        }

        [Test]
        public void Destruction_IsOneBoundedExplosion()
        {
            using var h = Make();
            var p = ScriptableObject.CreateInstance<VehicleDurabilityProfile>();
            p.CarWeaponHitDamage = 100f;
            try
            {
                var health = h.Vehicle.gameObject.AddComponent<VehicleHealth>();
                health.Bind(p, VehicleHealth.Kind.Car, h.Driver);
                var rb = h.Vehicle.Body;
                float y0 = rb.worldCenterOfMass.y, rise = 0f, spin = 0f;
                Assert.IsTrue(health.TakeHit(h.Vehicle.transform.position));
                for (int i = 0; i < h.StepsFor(2f); i++)
                {
                    h.Step();
                    rise = Mathf.Max(rise, rb.worldCenterOfMass.y - y0);
                    spin = Mathf.Max(spin, rb.angularVelocity.magnitude);
                }
                Debug.Log($"[CB11] destruction: centre of mass rose {rise:0.00} m, max spin {spin:0.00} rad/s");
                Assert.Greater(rise, 0.1f, "it does hop");
                Assert.LessOrEqual(rise, 1.0f, "centre of mass rise bounded (brief: <= 1 m)");
                Assert.LessOrEqual(spin, p.ExplosionSpin + 0.05f, "spin bounded (brief: <= 1.5 rad/s)");
            }
            finally { Object.DestroyImmediate(p); }
        }

        [Test]
        public void TrafficCar_IsDisabledByItsHealth_WithNoLift()
        {
            var go = new GameObject("TrafficCar");
            go.transform.position = new Vector3(700f, 0.7f, 0f);
            var col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(1.8f, 1.4f, 4.4f);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 1300f;
            rb.isKinematic = true;
            var car = go.AddComponent<TrafficCar>();
            var p = ScriptableObject.CreateInstance<VehicleDurabilityProfile>();
            var mode = Physics.simulationMode;
            try
            {
                var health = go.AddComponent<VehicleHealth>();
                health.Bind(p, VehicleHealth.Kind.Traffic);
                Physics.SyncTransforms();
                var hit = new LaserImpact { Point = go.transform.position, Normal = Vector3.back, Direction = Vector3.forward, Collider = col, Body = rb };
                for (int i = 0; i < 3; i++) Assert.AreEqual(ImpactKind.Traffic, LaserImpacts.Apply(hit, null));
                Assert.IsFalse(car.Crashed, "three hits: still in its lane");
                Assert.AreEqual(ImpactKind.Wreck, LaserImpacts.Apply(hit, null), "the fourth (4 x 25) destroys it");
                Assert.IsTrue(car.Wrecked && car.Crashed, "disabled: out of its lane, panic-braking");
                Physics.simulationMode = SimulationMode.Script;
                Physics.Simulate(0.01f);
                Assert.Less(rb.linearVelocity.y, 0.05f, "no lift");
            }
            finally
            {
                Physics.simulationMode = mode;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(p);
            }
        }

        [Test]
        public void Crashes_DamageOnlyAboveTheThreshold()
        {
            // OnCollisionEnter passes the contact's velocity change to TakeCrash (EditMode runs no collision messages: the call is tested here,
            // the wiring by the game's event log, "health ... crash")
            var go = new GameObject("Car");
            go.AddComponent<BoxCollider>();
            go.AddComponent<Rigidbody>().mass = 1500f;
            var p = ScriptableObject.CreateInstance<VehicleDurabilityProfile>();
            try
            {
                var health = go.AddComponent<VehicleHealth>();
                health.Bind(p, VehicleHealth.Kind.Car);
                Assert.IsFalse(health.IsPlayer, "no GameFlow: not the player's car");
                Vector3 at = go.transform.position;
                Assert.IsFalse(health.TakeCrash(6f, at, 1f));
                Assert.AreEqual(health.Max, health.Health, "a 6 m/s bump is below the 7 m/s threshold (T5)");
                Assert.AreEqual(6f, health.LastCrashDv, 1e-4f, "the bump is still measured");
                health.TakeCrash(10f, at, 2f);
                float one = (10f - p.CrashDamageDv) * p.CrashDamagePerDv;
                Assert.AreEqual(health.Max - one, health.Health, 1e-3f, "a 10 m/s crash: 5 per m/s above 7");
                health.TakeCrash(10f, at, 2.01f);
                Assert.AreEqual(health.Max - one, health.Health, 1e-3f, "BUG-250: the same crash's second contact (another collider) takes nothing more");
                health.TakeCrash(12f, at, 2.1f);
                Assert.AreEqual(health.Max - (12f - p.CrashDamageDv) * p.CrashDamagePerDv, health.Health, 1e-3f, "a harder contact in the window: only the difference");
                float before = health.Health;
                Assert.IsFalse(health.TakeCrash(40f, at, 5f), "one crash takes at most the cap: a healthy car survives it");
                Assert.AreEqual(before - p.CrashDamageCap, health.Health, 1e-3f, "capped");
                Assert.IsTrue(health.TakeCrash(40f, at, 9f), "a second one destroys it");
                Assert.AreEqual(40f, health.MaxCrashDv, 1e-4f);
                Assert.AreEqual(VehicleHealth.CrashDamage(p, 12f, false) * p.PlayerCrashScale, VehicleHealth.CrashDamage(p, 12f, true), 1e-4f, "the player takes less");
                Assert.Less(VehicleHealth.CrashDamage(p, 12f, true), VehicleHealth.CrashDamage(p, 12f, false));
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(p);
            }
        }

        [Test]
        public void Destruction_BurnsThePaint_AndRestorePutsTheLiveryBack()
        {
            // the paint slot keeps its own property block (a traffic livery colour); destruction tints it, restore puts that block back
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var paint = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "M_Paint_Test" };
            var glass = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "M_Glass_Test" };
            var p = ScriptableObject.CreateInstance<VehicleDurabilityProfile>();
            p.WeaponHitDamage = 100f;
            try
            {
                var rend = go.GetComponent<MeshRenderer>();
                rend.sharedMaterials = new[] { paint, glass };
                var livery = new MaterialPropertyBlock();
                livery.SetColor("_BaseColor", Color.red);
                rend.SetPropertyBlock(livery, 0);
                go.AddComponent<Rigidbody>().isKinematic = true;
                var health = go.AddComponent<VehicleHealth>();
                health.Bind(p, VehicleHealth.Kind.Parked);
                health.TakeHit(go.transform.position);
                var read = new MaterialPropertyBlock();
                // a property block stores colours in linear space: compare within a rounding tolerance
                void Same(Color want, Color got, string what) { Assert.AreEqual(want.r, got.r, 1e-3f, what); Assert.AreEqual(want.g, got.g, 1e-3f, what); Assert.AreEqual(want.b, got.b, 1e-3f, what); }
                rend.GetPropertyBlock(read, 0);
                Same(p.BurntTint, read.GetColor("_BaseColor"), "the paint is burnt");
                rend.GetPropertyBlock(read, 1);
                Assert.IsTrue(read.isEmpty, "glass is left alone (it stays on the SRP Batcher)");
                health.Restore(0f);
                rend.GetPropertyBlock(read, 0);
                Same(Color.red, read.GetColor("_BaseColor"), "the livery is back exactly");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(paint);
                Object.DestroyImmediate(glass);
                Object.DestroyImmediate(p);
            }
        }

        [Test]
        public void TheRespawnShield_BlocksDamage()
        {
            var go = new GameObject("ParkedCar");
            go.AddComponent<BoxCollider>();
            go.AddComponent<Rigidbody>().isKinematic = true;
            var p = ScriptableObject.CreateInstance<VehicleDurabilityProfile>();
            try
            {
                var health = go.AddComponent<VehicleHealth>();
                health.Bind(p, VehicleHealth.Kind.Parked);
                health.Restore(2f);
                health.TakeHit(go.transform.position);
                Assert.AreEqual(health.Max, health.Health, "shielded after a respawn");
                health.Restore(0f);
                health.TakeHit(go.transform.position);
                Assert.AreEqual(health.Max - p.WeaponHitDamage, health.Health, "then it takes damage");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(p);
            }
        }
    }
}
