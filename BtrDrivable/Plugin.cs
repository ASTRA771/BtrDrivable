using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace BtrDrivable
{
    [BepInPlugin(Guid, "BTR Drivable", Version)]
    public class BtrDrivablePlugin : BasePlugin
    {
        public const string Guid = "com.astra.btrdrivable";
        public const string Version = "1.2.0";

        internal static BtrDrivablePlugin Instance;
        internal static ManualLogSource Log;
        internal static BtrConfig Cfg;

        private static readonly HashSet<string> LoggedOnce = new HashSet<string>();

        internal static void LogOnce(string key, Exception e)
        {
            if (Log == null) return;
            lock (LoggedOnce)
            {
                if (!LoggedOnce.Add(key)) return;
            }
            Log.LogWarning($"[Btr] {key}: {e}");
        }

        public override void Load()
        {
            Instance = this;
            Log = base.Log;
            Cfg = new BtrConfig(Config);

            try
            {
                ClassInjector.RegisterTypeInIl2Cpp<BtrDrivableManager>();
                ClassInjector.RegisterTypeInIl2Cpp<DrivableBtr>();
                ClassInjector.RegisterTypeInIl2Cpp<BtrSummonController>();
                ClassInjector.RegisterTypeInIl2Cpp<BtrChaseCameraState>();
                ClassInjector.RegisterTypeInIl2Cpp<BtrGarageTicker>();
            }
            catch (Exception e)
            {
                Log.LogError("[Btr] type injection failed: " + e);
            }

            try
            {
                var harmony = new Harmony(Guid);
                harmony.PatchAll(typeof(BtrDrivablePlugin).Assembly);
                Log.LogInfo("[Btr] Harmony patches applied.");
            }
            catch (Exception e)
            {
                Log.LogError("[Btr] Harmony patch failed: " + e);
            }

            try
            {
                var go = new GameObject("BtrDrivableManager");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<BtrDrivableManager>();
                go.AddComponent<BtrGarageTicker>();
                BtrSummonController.Ensure();
                DrivableBtr.EnsureChaseCameraHook();
            }
            catch (Exception e)
            {
                Log.LogError("[Btr] manager create failed: " + e);
            }

            Log.LogInfo("BTR Drivable v" + Version + " loaded.");
        }
    }
}