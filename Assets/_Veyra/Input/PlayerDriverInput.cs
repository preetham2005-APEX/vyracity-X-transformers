using System;
using UnityEngine;
using UnityEngine.InputSystem;
using VeyraCity.Core;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Input
{
    /// <summary>
    /// Player driving input through the Unity Input System (keyboard, mouse and gamepad together).
    /// Produces <see cref="DriverIntent"/> and <see cref="CombatIntent"/>; never touches the vehicle directly.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class PlayerDriverInput : MonoBehaviour, IDriverIntentSource, ICombatIntentSource
    {
        public enum DeviceKind { Keyboard, Gamepad }

        InputActionAsset asset;
        InputAction steer, throttle, brake, handbrake, nitro, lookBack, cameraCycle, shiftUp, shiftDown, reset, pause;
        InputAction transformToggle, fireWeapon;
        InputAction aim, lockTarget, prevTarget, nextTarget;   // C3: the turret's free aim and the lock keys
        InputAction telemetry, nextVehicle, toggleAssists, recordTelemetry;
        readonly DriverInputFilter filter = new DriverInputFilter();

        float throttleOut, brakeOut, handbrakeOut;
        bool nitroHeld, pendingShiftUp, pendingShiftDown, pendingTransform;
        Vector2 aimDelta;   // C3: degrees, gathered until the combat system reads it
        bool pendingLock;
        int pendingCycle;

        /// <summary>C3: turret aim speed: degrees per mouse count, and degrees per second at full right-stick deflection (the pitch turns at half).
        /// The mouse aims and never steers.</summary>
        public float MouseAimDegPerCount = 0.12f, StickAimDegPerSec = 200f;

        public DriverInputFilter Filter => filter;
        public InputActionAsset Actions => asset;
        public DeviceKind LastDevice { get; private set; } = DeviceKind.Keyboard;
        public bool LookBackHeld { get; private set; }
        /// <summary>The reset key (R / gamepad) is down: GameFlow resets after a short hold, so a brush of the key does not teleport the car (P4).</summary>
        public bool ResetHeld => reset != null && reset.IsPressed();
        /// <summary>The weapon trigger is held this frame (keyboard F, left mouse button, gamepad West).</summary>
        public bool FireHeld { get; private set; }
        public float Steer => filter.Steer;
        public float Throttle => throttleOut;
        public float Brake => brakeOut;

        public event Action CameraCyclePressed, ResetPressed, PausePressed;
        /// <summary>The transformation toggle was pressed (keyboard X, gamepad D-pad down). For prompts and audio;
        /// the combat system reads the toggle through <see cref="ReadCombatIntent"/>.</summary>
        public event Action TransformPressed;
        public event Action TelemetryPressed, NextVehiclePressed, ToggleAssistsPressed, RecordTelemetryPressed;
        public event Action<DeviceKind> DeviceChanged;

        public static InputActionAsset CreateDefaultActions() => InputActionAsset.FromJson(VeyraControlsJson.Json);

        void Awake()
        {
            asset = CreateDefaultActions();
            var d = asset.FindActionMap("Driving", true);
            steer = d.FindAction("Steer", true);
            throttle = d.FindAction("Throttle", true);
            brake = d.FindAction("Brake", true);
            handbrake = d.FindAction("Handbrake", true);
            nitro = d.FindAction("Nitro", true);
            lookBack = d.FindAction("LookBack", true);
            cameraCycle = d.FindAction("CameraCycle", true);
            shiftUp = d.FindAction("ShiftUp", true);
            shiftDown = d.FindAction("ShiftDown", true);
            reset = d.FindAction("Reset", true);
            pause = d.FindAction("Pause", true);
            transformToggle = d.FindAction("Transform", true);
            fireWeapon = d.FindAction("FireWeapon", true);
            aim = d.FindAction("Aim", true);
            lockTarget = d.FindAction("LockTarget", true);
            prevTarget = d.FindAction("PrevTarget", true);
            nextTarget = d.FindAction("NextTarget", true);
            var dbg = asset.FindActionMap("Debug", true);
            telemetry = dbg.FindAction("Telemetry", true);
            nextVehicle = dbg.FindAction("NextVehicle", true);
            toggleAssists = dbg.FindAction("ToggleAssists", true);
            recordTelemetry = dbg.FindAction("RecordTelemetry", true);
        }

        void OnEnable() => asset?.Enable();
        void OnDisable() => asset?.Disable();
        void OnDestroy() { if (asset != null) Destroy(asset); }

        static bool IsDigital(InputAction a) => a.activeControl == null || a.activeControl.device is Keyboard;

        void TrackDevice(InputAction a)
        {
            var dev = a.activeControl?.device;
            if (dev == null) return;
            var kind = dev is Gamepad ? DeviceKind.Gamepad : DeviceKind.Keyboard;
            if (kind != LastDevice) { LastDevice = kind; DeviceChanged?.Invoke(kind); }
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            TrackDevice(steer); TrackDevice(throttle); TrackDevice(brake);

            filter.UpdateSteer(steer.ReadValue<float>(), IsDigital(steer), dt);
            throttleOut = filter.UpdatePedal(throttleOut, throttle.ReadValue<float>(), IsDigital(throttle), dt);
            brakeOut = filter.UpdatePedal(brakeOut, brake.ReadValue<float>(), IsDigital(brake), dt);
            handbrakeOut = handbrake.IsPressed() ? 1f : 0f;
            nitroHeld = nitro.IsPressed();
            LookBackHeld = lookBack.IsPressed();
            FireHeld = fireWeapon.IsPressed();
            if (FireHeld) TrackDevice(fireWeapon);
            if (transformToggle.WasPressedThisFrame())
            {
                pendingTransform = true;
                TrackDevice(transformToggle);
                TransformPressed?.Invoke();
            }

            // C3: the mouse (a movement) or the right stick (a rate) turns the turret's aim; T / L3 lock the nearest target, Z / B (D-pad left /
            // right) cycle round the car
            Vector2 a = aim.ReadValue<Vector2>();
            if (a != Vector2.zero)
            {
                bool stick = aim.activeControl != null && aim.activeControl.device is Gamepad;
                aimDelta += stick ? new Vector2(a.x, a.y * 0.5f) * (StickAimDegPerSec * dt) : a * MouseAimDegPerCount;
                aimDelta = Vector2.ClampMagnitude(aimDelta, 180f);
                if (stick) TrackDevice(aim);
            }
            if (lockTarget.WasPressedThisFrame()) pendingLock = true;
            if (prevTarget.WasPressedThisFrame()) pendingCycle = -1;
            if (nextTarget.WasPressedThisFrame()) pendingCycle = 1;

            if (shiftUp.WasPressedThisFrame()) pendingShiftUp = true;
            if (shiftDown.WasPressedThisFrame()) pendingShiftDown = true;
            if (cameraCycle.WasPressedThisFrame()) CameraCyclePressed?.Invoke();
            if (reset.WasPressedThisFrame()) ResetPressed?.Invoke();
            if (pause.WasPressedThisFrame()) PausePressed?.Invoke();
            if (telemetry.WasPressedThisFrame()) TelemetryPressed?.Invoke();
            if (nextVehicle.WasPressedThisFrame()) NextVehiclePressed?.Invoke();
            if (toggleAssists.WasPressedThisFrame()) ToggleAssistsPressed?.Invoke();
            if (recordTelemetry.WasPressedThisFrame()) RecordTelemetryPressed?.Invoke();
        }

        public DriverIntent ReadIntent()
        {
            var intent = new DriverIntent
            {
                Steer = filter.Steer,
                Throttle = throttleOut,
                Brake = brakeOut,
                Handbrake = handbrakeOut,
                Nitro = nitroHeld,
                ShiftUp = pendingShiftUp,
                ShiftDown = pendingShiftDown,
            };
            pendingShiftUp = pendingShiftDown = false;
            return intent;
        }

        public CombatIntent ReadCombatIntent()
        {
            var intent = new CombatIntent { ToggleTransform = pendingTransform, Fire = FireHeld, AimDelta = aimDelta, LockNearest = pendingLock, CycleTarget = pendingCycle };
            pendingTransform = pendingLock = false;
            pendingCycle = 0;
            aimDelta = Vector2.zero;
            return intent;
        }
    }
}
