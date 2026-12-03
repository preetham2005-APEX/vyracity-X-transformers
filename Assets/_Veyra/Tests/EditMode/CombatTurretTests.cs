using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VeyraCity.Gameplay;
using VeyraCity.VehiclePhysics;
using Object = UnityEngine.Object;

namespace VeyraCity.Tests
{
    /// <summary>C3: the 360 degree roof turret with free aim: yaw and traverse, the hull guard, and the auto-aim cone and lock keys round the aim.</summary>
    public sealed class CombatTurretTests
    {
        static float Heading(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

        /// <summary>Turns the aim (once) so it points <paramref name="yawDeg"/> from the car's nose, <paramref name="raiseDeg"/> up.</summary>
        static void AimAt(CombatTestRig r, float yawDeg, float raiseDeg = 0f)
        {
            float want = Heading(r.H.Vehicle.transform.forward) + yawDeg;
            r.Trigger.AimDelta = new Vector2(Mathf.DeltaAngle(Heading(r.Combat.AimDirection), want), raiseDeg);
        }

        [Test]
        public void Turret_GoesAllTheWayRound_AtTheTraverseRate_AndBackToTheNose()
        {
            using (var r = new CombatTestRig())
            {
                r.Deploy();
                var p = r.Profile;
                Assert.GreaterOrEqual(p.MaxYawDeg, 180f, "no yaw limit");
                AimAt(r, 170f);
                r.Run(0.25f);
                Assert.AreEqual(p.SlewDegPerSec * 0.25f, r.Combat.TurretYaw, 6f, "it traverses at the profile's rate");
                r.Run(1f);
                Assert.AreEqual(170f, r.Combat.TurretYaw, 1f, "round to 170 degrees, near straight behind");
                Assert.IsTrue(r.Combat.Aiming, "the player's aim, not the nose");
                AimAt(r, -170f);   // 20 degrees on, past straight behind
                r.Run(0.2f);
                Assert.AreEqual(-170f, r.Combat.TurretYaw, 1f, "on through straight behind, the short way, not back across the front");
                r.Run(VehicleCombatSystem.AimHoldSeconds + 0.1f);
                Assert.IsFalse(r.Combat.Aiming, "no aim input, no trigger, no lock: the aim goes back to the nose");
                r.Run(1f);
                Assert.AreEqual(0f, r.Combat.TurretYaw, 1f, "and the turret with it");
            }
        }

        [Test]
        public void Barrels_NeverFireThroughTheCarsOwnBody_AtAnyYaw()
        {
            using (var r = new CombatTestRig())
            {
                r.Deploy();
                var turret = r.Form.Turret;
                var own = r.H.Vehicle.GetComponentsInChildren<Collider>();
                int raised = 0;
                for (int yaw = 0; yaw < 360; yaw += 15)
                {
                    AimAt(r, yaw, -30f);   // the barrels pushed down to the depression limit
                    r.Run(1.2f);   // trigger off while it turns: the cell refills (a held trigger empties it in a few seconds)
                    r.Trigger.Fire = true;
                    float rel = Mathf.DeltaAngle(0f, yaw);
                    Assert.AreEqual(rel, r.Combat.TurretYaw, 2f, $"the turret reached {yaw} degrees");
                    float pitch = turret.Pitch.localEulerAngles.x;
                    if (Mathf.DeltaAngle(0f, pitch) < r.Profile.MaxDepressionDeg - 0.5f) raised++;
                    int shots = r.Combat.ShotsFired;
                    r.Run(0.3f);
                    r.Trigger.Fire = false;
                    bool fired = r.Combat.ShotsFired > shots;
                    for (int b = 0; b < 2; b++)
                    {
                        var ray = new Ray(turret.Barrel(b).position, turret.Muzzle.forward);
                        foreach (var c in own)
                            if (c.enabled && !c.isTrigger)
                                Assert.IsFalse(fired && c.Raycast(ray, out _, 8f), $"at {yaw} degrees barrel {b} fires through the car's {c.name}");
                    }
                    Assert.IsTrue(fired || !r.Combat.HullClearNow, $"at {yaw} degrees it fires unless the hull is in the way");
                }
                Debug.Log($"[C3] hull guard: the barrels rose clear of the hull at {raised} of 24 yaws with the barrels pushed down");
            }
        }

        [Test]
        public void AutoAimCone_FollowsTheAim_SoACarBehindIsShot()
        {
            using (var r = new CombatTestRig())
            {
                var t = r.H.Vehicle.transform;
                var behind = VehicleFactory.Create(CombatTestRig.KiteDefinition(), null, CombatTestRig.DryAsphalt(), t.position - t.forward * 25f, t.rotation, false);
                behind.Body.isKinematic = true;
                try
                {
                    Physics.SyncTransforms();
                    r.Deploy();
                    r.Combat.ExtraTargets = new List<VehicleController> { behind };
                    r.Run(0.5f);
                    Assert.IsNull(r.Combat.Target, "aiming ahead: a car straight behind is outside the cone");
                    AimAt(r, 180f);
                    r.Run(1.2f);
                    Assert.AreEqual(behind.Body, r.Combat.Target, "aiming behind: the cone is round the aim, so it is tracked");
                    Assert.Greater(Mathf.Abs(r.Combat.TurretYaw), 170f, "the turret turned round to it");
                    int shots = r.Combat.ShotsFired;
                    r.Trigger.Fire = true;
                    r.Run(0.3f);
                    r.Trigger.Fire = false;
                    Assert.Greater(r.Combat.ShotsFired, shots, "it fires behind");
                    Assert.Less(Vector3.Dot(r.Form.Turret.Muzzle.forward, t.forward), -0.95f, "the barrels, and the flash and recoil with them, point back");
                }
                finally
                {
                    Object.DestroyImmediate(behind.gameObject);
                }
            }
        }

        [Test]
        public void LockKeys_TakeTheNearestCarInAnyDirection_AndCycleRoundTheCar()
        {
            using (var r = new CombatTestRig())
            {
                var t = r.H.Vehicle.transform;
                var right = VehicleFactory.Create(CombatTestRig.KiteDefinition(), null, CombatTestRig.DryAsphalt(), t.position + t.right * 20f, t.rotation, false);
                var behind = VehicleFactory.Create(CombatTestRig.KiteDefinition(), null, CombatTestRig.DryAsphalt(), t.position - t.forward * 30f, t.rotation, false);
                right.Body.isKinematic = behind.Body.isKinematic = true;
                try
                {
                    Physics.SyncTransforms();
                    r.Deploy();
                    r.Combat.ExtraTargets = new List<VehicleController> { right, behind };
                    r.Trigger.Lock = true;
                    r.Run(1f);
                    Assert.AreEqual(right.Body, r.Combat.LockedTarget, "the lock key takes the nearest car, beside the car (20 m)");
                    Assert.AreEqual(right.Body, r.Combat.Target, "and the turret tracks it");
                    Assert.AreEqual(90f, r.Combat.TurretYaw, 6f, "round to the right");
                    Assert.IsTrue(r.Combat.Aiming, "a lock is the player's aim: the camera follows it");
                    r.Trigger.Cycle = 1;
                    r.Run(1.2f);
                    Assert.AreEqual(behind.Body, r.Combat.LockedTarget, "next clockwise from the right: the car behind");
                    Assert.Greater(Mathf.Abs(r.Combat.TurretYaw), 170f, "the turret follows it round");
                    r.Trigger.Cycle = 1;
                    r.Run(0.1f);
                    Assert.AreEqual(right.Body, r.Combat.LockedTarget, "and on round to the right again");
                    r.Trigger.Lock = true;
                    r.Run(0.1f);
                    Assert.IsNull(r.Combat.LockedTarget, "the lock key again releases it");
                }
                finally
                {
                    Object.DestroyImmediate(right.gameObject);
                    Object.DestroyImmediate(behind.gameObject);
                }
            }
        }
    }
}
