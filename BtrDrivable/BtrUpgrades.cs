using System;

namespace BtrDrivable
{
    /// <summary>
    /// Garage component upgrades. Ownership is persisted by BtrGarage (garage prefs file);
    /// DrivableBtr reads the multipliers/unlocks from here.
    /// </summary>
    internal static class BtrUpgrades
    {
        public const string Engine = "engine";
        public const string Transmission = "transmission";
        public const string Armor = "armor";
        public const string FuelTank = "fueltank";
        public const string Repair = "repair";
        public const string Traverse = "traverse";
        public const string Elevation = "elevation";
        public const string Rangefinder = "rangefinder";
        public const string NightVision = "nightvision";
        public const string Thermal = "thermal";
        public const string TerrainMap = "terrainmap";

        public const float EngineSpeedBonus = 0.20f;      // +20% forward / reverse top speed
        public const float SteeringBonus = 0.20f;         // +20% steering angle / steering rate
        public const float ArmorHealthBonus = 0.50f;      // +50% hull durability
        public const float FuelCapacityBonus = 0.50f;     // +50% fuel capacity
        public const float TurretYawBonus = 0.40f;        // +40% turret traverse speed
        public const float ElevationBonus = 15f;          // +15° turret elevation
        public const float DepressionBonus = 3f;          // +3° turret depression

        public const float RepairHoldSeconds = 5f;
        public const float RepairCooldownSeconds = 30f;
        public const float RepairHealFraction = 0.25f;
        public const float ExtractHoldSeconds = 5f;

        private static bool Owned(string key)
        {
            try { return BtrGarage.UpgradeOwned(key); }
            catch { return false; }
        }

        public static float EngineSpeedMul => Owned(Engine) ? 1f + EngineSpeedBonus : 1f;
        public static float SteeringMul => Owned(Transmission) ? 1f + SteeringBonus : 1f;
        public static float ArmorHealthMul => Owned(Armor) ? 1f + ArmorHealthBonus : 1f;
        public static float FuelCapacityMul => Owned(FuelTank) ? 1f + FuelCapacityBonus : 1f;
        public static float TurretYawMul => Owned(Traverse) ? 1f + TurretYawBonus : 1f;
        public static float ElevationAdd => Owned(Elevation) ? ElevationBonus : 0f;
        public static float DepressionAdd => Owned(Elevation) ? DepressionBonus : 0f;
        public static bool RepairUnlocked => Owned(Repair);
        // The laser rangefinder is a standard fitting now (no upgrade required).
        public static bool RangefinderUnlocked => true;
        public static bool NightVisionUnlocked => Owned(NightVision);
        public static bool ThermalUnlocked => Owned(Thermal);
        public static bool TerrainMapUnlocked => Owned(TerrainMap);
    }
}
