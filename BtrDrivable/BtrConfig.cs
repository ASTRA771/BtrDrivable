using BepInEx.Configuration;
using UnityEngine;

namespace BtrDrivable
{
    internal sealed class FixedValue<T>
    {
        public readonly T Value;
        public FixedValue(T value) { Value = value; }
    }

    internal sealed class BtrConfig
    {
        // Keys (configurable)
        public readonly ConfigEntry<KeyCode> HeadlightsKey;
        public readonly ConfigEntry<KeyCode> HornKey;
        public readonly ConfigEntry<KeyCode> RefuelKey;
        public readonly ConfigEntry<KeyCode> RepairKey;
        public readonly ConfigEntry<KeyCode> ExtractKey;
        public readonly ConfigEntry<KeyCode> VisionKey;
        public readonly ConfigEntry<KeyCode> HandbrakeKey;
        public readonly ConfigEntry<KeyCode> TurretLeftKey;
        public readonly ConfigEntry<KeyCode> TurretRightKey;
        public readonly ConfigEntry<KeyCode> TurretUpKey;
        public readonly ConfigEntry<KeyCode> TurretDownKey;

        // Crosshair (configurable)
        public readonly ConfigEntry<bool> ShowCrosshair;
        public readonly ConfigEntry<string> CrosshairColor;
        public readonly ConfigEntry<float> CrosshairOpacity;
        public readonly ConfigEntry<float> CrosshairZeroDistance;

        // Camera (configurable)
        public readonly ConfigEntry<float> CameraDistance;
        public readonly ConfigEntry<float> CameraHeight;
        public readonly ConfigEntry<float> CameraFov;

        // HUD (configurable)
        public readonly ConfigEntry<bool> ShowHud;
        public readonly ConfigEntry<float> HudPosX;
        public readonly ConfigEntry<float> HudPosY;

        // Gameplay (configurable)
        public readonly ConfigEntry<bool> HardcoreMode;

        // Internal fixed vehicle stats (not exposed in the F12 menu; tuned through garage upgrades)
        public readonly FixedValue<float> VehicleHealth = new FixedValue<float>(1000f);
        public readonly FixedValue<float> FuelCapacity = new FixedValue<float>(300f);
        public readonly FixedValue<int> AgsAmmoLimit = new FixedValue<int>(50);
        public readonly FixedValue<int> MgAmmoLimit = new FixedValue<int>(500);
        public readonly FixedValue<float> TurretElevation = new FixedValue<float>(30f);
        public readonly FixedValue<float> TurretDepression = new FixedValue<float>(6f);

        // Internal fixed values (not exposed in config)
        public readonly FixedValue<string> Skin = new FixedValue<string>("Cleare");
        public readonly FixedValue<float> MaxSpeedKmh = new FixedValue<float>(42f);
        public readonly FixedValue<float> ReverseSpeedKmh = new FixedValue<float>(14f);
        public readonly FixedValue<float> Acceleration = new FixedValue<float>(2.8f);
        public readonly FixedValue<float> BrakeDeceleration = new FixedValue<float>(8.5f);
        public readonly FixedValue<float> Drag = new FixedValue<float>(0.6f);
        public readonly FixedValue<float> SpeedDrag = new FixedValue<float>(0.012f);
        public readonly FixedValue<float> SteeringLow = new FixedValue<float>(33f);
        public readonly FixedValue<float> SteeringHigh = new FixedValue<float>(12.5f);
        public readonly FixedValue<float> SteeringSpeed = new FixedValue<float>(180f);
        public readonly FixedValue<float> SteeringInertia = new FixedValue<float>(0.25f);
        public readonly FixedValue<float> WheelBase = new FixedValue<float>(4.0f);
        public readonly FixedValue<float> SlopeFactor = new FixedValue<float>(0.85f);
        public readonly FixedValue<float> GroundAlignSpeed = new FixedValue<float>(6f);
        public readonly FixedValue<float> SuspensionSmoothTime = new FixedValue<float>(0.07f);
        public readonly FixedValue<float> SuspensionSpringTime = new FixedValue<float>(0.16f);
        public readonly FixedValue<float> SuspensionTiltScale = new FixedValue<float>(0.85f);
        public readonly FixedValue<float> SuspensionMaxTilt = new FixedValue<float>(35f);
        public readonly FixedValue<float> MaxClimbHeight = new FixedValue<float>(0.55f);

        public readonly FixedValue<float> SeatOffsetX = new FixedValue<float>(0f);
        public readonly FixedValue<float> SeatOffsetY = new FixedValue<float>(0.95f);
        public readonly FixedValue<float> SeatOffsetZ = new FixedValue<float>(1.15f);

        public readonly FixedValue<float> CameraAimHeight = new FixedValue<float>(2.3f);
        public readonly FixedValue<float> CameraPitch = new FixedValue<float>(8f);
        public readonly FixedValue<float> CameraPosSmooth = new FixedValue<float>(12f);
        public readonly FixedValue<float> CameraMouseSensitivity = new FixedValue<float>(2.2f);
        public readonly FixedValue<bool> ZoomEnabled = new FixedValue<bool>(true);
        public readonly FixedValue<float> ZoomFactorMin = new FixedValue<float>(0.08f);
        public readonly FixedValue<float> ZoomStep = new FixedValue<float>(0.1f);
        public readonly FixedValue<float> ZoomSensitivityScale = new FixedValue<float>(1f);
        public readonly FixedValue<float> CameraPitchMin = new FixedValue<float>(-22f);
        public readonly FixedValue<float> CameraPitchMax = new FixedValue<float>(10f);
        public readonly FixedValue<float> TurretYawSpeed = new FixedValue<float>(60f);
        public readonly FixedValue<float> TurretPitchSpeed = new FixedValue<float>(40f);
        public readonly FixedValue<string> ExitLookMode = new FixedValue<string>("Native");

        public readonly FixedValue<float> EngineVolume = new FixedValue<float>(1f);
        public readonly FixedValue<bool> VerboseLog = new FixedValue<bool>(false);

        public readonly FixedValue<bool> MgWeaponEnabled = new FixedValue<bool>(true);
        public readonly FixedValue<bool> AgsWeaponEnabled = new FixedValue<bool>(true);
        public readonly FixedValue<float> MgFireRateRpm = new FixedValue<float>(650f);
        public readonly FixedValue<float> AgsFireRateRpm = new FixedValue<float>(425f);
        public readonly FixedValue<string> MgAmmoTemplateId = new FixedValue<string>("560d61e84bdc2da74d8b4571");
        public readonly FixedValue<string> AgsAmmoTemplateId = new FixedValue<string>("5d70e500a4b9364de70d38ce");
        public readonly FixedValue<string> MgWeaponTemplateId = new FixedValue<string>("657857faeff4c850222dff1b");
        public readonly FixedValue<string> AgsWeaponTemplateId = new FixedValue<string>("5d52cc5ba4b9367408500062");
        public readonly FixedValue<bool> WeaponSoundEnabled = new FixedValue<bool>(true);
        public readonly FixedValue<bool> MuzzleFlashEnabled = new FixedValue<bool>(true);
        public readonly FixedValue<bool> TracersEnabled = new FixedValue<bool>(true);
        public readonly FixedValue<float> GunVolume = new FixedValue<float>(1f);
        public readonly FixedValue<float> MgVolumeScale = new FixedValue<float>(0.45f);
        public readonly FixedValue<float> AgsVolumeScale = new FixedValue<float>(1.3f);
        public readonly FixedValue<float> AgsMuzzleVerticalOffset = new FixedValue<float>(-0.8f);

        public readonly FixedValue<bool> SummonEnabled = new FixedValue<bool>(true);
        public readonly FixedValue<string> StickAmmoTemplateId = new FixedValue<string>("62b7a100b7c0f1e2a3d40002");
        public readonly FixedValue<string> CartridgeTemplateId = new FixedValue<string>("62b7a100b7c0f1e2a3d40003");
        public readonly FixedValue<float> SummonDelaySeconds = new FixedValue<float>(5f);
        public readonly FixedValue<float> DropSearchMinDistance = new FixedValue<float>(25f);
        public readonly FixedValue<float> DropSearchMaxDistance = new FixedValue<float>(85f);
        public readonly FixedValue<float> DropMaxGroundHeightDiff = new FixedValue<float>(0.75f);
        public readonly FixedValue<float> DropObstacleClearanceRadius = new FixedValue<float>(2.0f);

        /// <summary>Human-readable key name for HUD / garage text (localised for common non-letter keys).</summary>
        internal static string KeyLabel(KeyCode key, bool zh)
        {
            switch (key)
            {
                case KeyCode.Mouse0: return zh ? "鼠标左键" : "LMB";
                case KeyCode.Mouse1: return zh ? "鼠标右键" : "RMB";
                case KeyCode.Mouse2: return zh ? "鼠标中键" : "MMB";
                case KeyCode.Mouse3: return zh ? "鼠标侧键4" : "Mouse 3";
                case KeyCode.Mouse4: return zh ? "鼠标侧键5" : "Mouse 4";
                case KeyCode.Mouse5: return zh ? "鼠标侧键6" : "Mouse 5";
                case KeyCode.Mouse6: return zh ? "鼠标侧键7" : "Mouse 6";
                case KeyCode.Space: return zh ? "空格" : "Space";
                case KeyCode.LeftShift: return zh ? "左Shift" : "LShift";
                case KeyCode.RightShift: return zh ? "右Shift" : "RShift";
                case KeyCode.LeftControl: return zh ? "左Ctrl" : "LCtrl";
                case KeyCode.RightControl: return zh ? "右Ctrl" : "RCtrl";
                case KeyCode.LeftAlt: return zh ? "左Alt" : "LAlt";
                case KeyCode.RightAlt: return zh ? "右Alt" : "RAlt";
                case KeyCode.UpArrow: return zh ? "↑" : "Up";
                case KeyCode.DownArrow: return zh ? "↓" : "Down";
                case KeyCode.LeftArrow: return zh ? "←" : "Left";
                case KeyCode.RightArrow: return zh ? "→" : "Right";
                case KeyCode.Return: return "Enter";
                case KeyCode.Escape: return "Esc";
                case KeyCode.BackQuote: return "`";
                case KeyCode.Minus: return "-";
                case KeyCode.Equals: return "=";
                case KeyCode.Comma: return ",";
                case KeyCode.Period: return ".";
                case KeyCode.Slash: return "/";
                case KeyCode.Backslash: return "\\";
                case KeyCode.Semicolon: return ";";
                case KeyCode.Quote: return "'";
                case KeyCode.LeftBracket: return "[";
                case KeyCode.RightBracket: return "]";
            }
            string s = key.ToString();
            if (s.Length == 6 && s.StartsWith("Alpha")) return s.Substring(5);
            if (s.Length == 7 && s.StartsWith("Keypad")) return (zh ? "小键盘" : "Num ") + s.Substring(6);
            return s;
        }

        public BtrConfig(ConfigFile f)
        {
            const string k = "1. Keys";
            HeadlightsKey = f.Bind(k, "HeadlightsKey", KeyCode.L, "Toggle the headlights while driving.");
            HornKey = f.Bind(k, "HornKey", KeyCode.H, "Sound the BTR air horn.");
            RefuelKey = f.Bind(k, "RefuelKey", KeyCode.R, "Hold to refuel from fuel canisters in your inventory.");
            RepairKey = f.Bind(k, "RepairKey", KeyCode.G, "Hold to perform emergency repairs (requires the Emergency Repair upgrade).");
            ExtractKey = f.Bind(k, "ExtractKey", KeyCode.E, "Hold to extract from the raid with the Terrain Map (requires the Terrain Map upgrade).");
            VisionKey = f.Bind(k, "VisionKey", KeyCode.N, "Cycle the optics: Off -> Night vision -> Thermal imaging -> Off (effective only while scoped).");
            HandbrakeKey = f.Bind(k, "HandbrakeKey", KeyCode.Space, "Hold to brake hard.");
            TurretLeftKey = f.Bind(k, "TurretLeftKey", KeyCode.LeftArrow, "Nudge the view / turret left.");
            TurretRightKey = f.Bind(k, "TurretRightKey", KeyCode.RightArrow, "Nudge the view / turret right.");
            TurretUpKey = f.Bind(k, "TurretUpKey", KeyCode.UpArrow, "Nudge the view / turret up.");
            TurretDownKey = f.Bind(k, "TurretDownKey", KeyCode.DownArrow, "Nudge the view / turret down.");

            const string c = "2. Crosshair";
            ShowCrosshair = f.Bind(c, "ShowCrosshair", true, "Show the turret crosshair while driving.");
            CrosshairColor = f.Bind(c, "CrosshairColor", "55FF8C", "Crosshair colour as hex RGB (e.g. 55FF8C) or RGBA.");
            CrosshairOpacity = f.Bind(c, "CrosshairOpacity", 0.9f, "Crosshair opacity (0..1).");
            CrosshairZeroDistance = f.Bind(c, "CrosshairZeroDistance", 50f, "Crosshair zero distance in metres.");

            const string cam = "3. Camera";
            CameraDistance = f.Bind(cam, "CameraDistance", 6f, new ConfigDescription(
                "Chase camera distance behind the BTR in metres.",
                new AcceptableValueRange<float>(4.5f, 16f)));
            CameraHeight = f.Bind(cam, "CameraHeight", 4.6f, new ConfigDescription(
                "Chase camera height above the BTR in metres.",
                new AcceptableValueRange<float>(1.5f, 12f)));
            CameraFov = f.Bind(cam, "CameraFov", 60f, new ConfigDescription(
                "Chase camera field of view in degrees.",
                new AcceptableValueRange<float>(35f, 110f)));

            const string hud = "4. HUD";
            ShowHud = f.Bind(hud, "ShowHud", true, "Show the vehicle status HUD independently of HardcoreMode.");
            HudPosX = f.Bind(hud, "HudPosX", 100f, new ConfigDescription(
                "HUD horizontal position in percent of screen width (0 = left edge, 100 = right edge).",
                new AcceptableValueRange<float>(0f, 100f)));
            HudPosY = f.Bind(hud, "HudPosY", 100f, new ConfigDescription(
                "HUD vertical position in percent of screen height (0 = top edge, 100 = bottom edge).",
                new AcceptableValueRange<float>(0f, 100f)));

            const string gp = "5. Gameplay";
            HardcoreMode = f.Bind(gp, "HardcoreMode", true,
                "Enable vehicle health, fuel and ammo limits. When off, health, fuel and ammo are infinite (the HUD is controlled separately by ShowHud).");

            // Vehicle stats (health / fuel / ammo limits) and turret pitch limits are no longer configurable:
            // they are fixed values driven by the garage upgrades. Remove the old keys so they disappear
            // from the F12 (ConfigurationManager) menu.
            const string turret = "6. Turret";
            try
            {
                f.Remove(new ConfigDefinition(gp, "VehicleHealth"));
                f.Remove(new ConfigDefinition(gp, "FuelCapacity"));
                f.Remove(new ConfigDefinition(gp, "MainGunAmmo"));
                f.Remove(new ConfigDefinition(gp, "MachineGunAmmo"));
                f.Remove(new ConfigDefinition(turret, "TurretElevation"));
                f.Remove(new ConfigDefinition(turret, "TurretDepression"));
                f.Save();
            }
            catch { }
        }
    }
}
