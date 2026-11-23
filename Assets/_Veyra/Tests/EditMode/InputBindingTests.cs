using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using VeyraCity.Input;

namespace VeyraCity.Tests
{
    /// <summary>
    /// The default control map (<see cref="VeyraControlsJson"/>): the combat actions exist with keyboard, mouse and
    /// gamepad bindings, every driving action works on both devices, no two actions share a control (nor take the
    /// interact button GameFlow reads directly: Enter / D-pad Up), ids are unique
    /// and fixed (saved rebinding overrides refer to them), and the keyboard scheme takes an optional mouse.
    /// </summary>
    public class InputBindingTests
    {
        InputActionAsset asset;

        [OneTimeSetUp] public void Load() => asset = PlayerDriverInput.CreateDefaultActions();
        [OneTimeTearDown] public void Unload() { if (asset != null) Object.DestroyImmediate(asset); }

        static List<string> Paths(InputAction a) => a.bindings.Where(b => !b.isComposite).Select(b => b.path).ToList();

        [Test]
        public void Driving_HasTheCombatActions()
        {
            var map = asset.FindActionMap("Driving", true);
            var transform = map.FindAction("Transform", true);
            var fire = map.FindAction("FireWeapon", true);
            Assert.AreEqual(InputActionType.Button, transform.type);
            Assert.AreEqual(InputActionType.Button, fire.type);
            CollectionAssert.AreEquivalent(new[] { "<Keyboard>/x", "<Gamepad>/dpad/down" }, Paths(transform));
            CollectionAssert.AreEquivalent(new[] { "<Keyboard>/f", "<Mouse>/leftButton", "<Gamepad>/buttonWest" }, Paths(fire));
        }

        [Test]
        public void EveryDrivingAction_HasAKeyboardAndAGamepadBinding()
        {
            foreach (var a in asset.FindActionMap("Driving", true).actions)
            {
                Assert.IsTrue(a.bindings.Any(b => b.groups != null && b.groups.Contains("Keyboard")), a.name + " has no keyboard binding");
                Assert.IsTrue(a.bindings.Any(b => b.groups != null && b.groups.Contains("Gamepad")), a.name + " has no gamepad binding");
            }
        }

        [Test]
        public void NoTwoActions_ShareAControl()
        {
            // Read directly by GameFlow.InteractPressed to start an event at a marker while driving.
            var owner = new Dictionary<string, string>
            {
                { "<Keyboard>/enter", "GameFlow interact" },
                { "<Keyboard>/numpadEnter", "GameFlow interact" },
                { "<Gamepad>/dpad/up", "GameFlow interact" },
            };
            foreach (var map in asset.actionMaps)
                foreach (var b in map.bindings)
                {
                    if (b.isComposite) continue;
                    if (owner.TryGetValue(b.path, out var other) && other != b.action)
                        Assert.Fail($"{b.path} is bound to both {other} and {b.action}");
                    owner[b.path] = b.action;
                }
        }

        [Test]
        public void ActionAndBindingIds_AreUniqueAndFixed()
        {
            var ids = new HashSet<string>();
            foreach (var map in asset.actionMaps)
            {
                foreach (var a in map.actions) Assert.IsTrue(ids.Add(a.id.ToString()), "duplicate action id: " + a.name);
                foreach (var b in map.bindings) Assert.IsTrue(ids.Add(b.id.ToString()), "duplicate binding id: " + b.path);
            }
            Assert.AreEqual("b6b0c026-75a8-5c12-880b-5cf70dc6819e", asset.FindAction("Driving/Transform", true).id.ToString());
            Assert.AreEqual("c3d5078f-810e-5fa6-ac6f-21f054dc3103", asset.FindAction("Driving/FireWeapon", true).id.ToString());
        }

        [Test]
        public void KeyboardScheme_AcceptsAnOptionalMouse()
        {
            var scheme = asset.FindControlScheme("Keyboard");
            Assert.IsTrue(scheme.HasValue, "keyboard scheme missing");
            var mouse = scheme.Value.deviceRequirements.FirstOrDefault(r => r.controlPath == "<Mouse>");
            Assert.AreEqual("<Mouse>", mouse.controlPath, "the keyboard scheme lists the mouse");
            Assert.IsTrue(mouse.isOptional, "the mouse is optional, so keyboard-only players keep working");
        }
    }
}
