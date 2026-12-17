using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace BtrDrivable
{
    [BepInPlugin(Guid, "BTR Drivable", Version)]
    public class BtrDrivablePlugin : BaseUnityPlugin
    {
        public const string Guid = "com.astra.btrdrivable";
        public const string Version = "1.1.2";

        internal static BtrDrivablePlugin Instance;
        internal static ManualLogSource Log;
        internal static BtrConfig Cfg;

        private static readonly HashSet<string> LoggedOnce = new HashSet<string>();

        private bool _uiaRegistered;
        private float _uiaTimer;

        internal static void LogOnce(string key, Exception e)
        {
            if (Log == null) return;
            lock (LoggedOnce)
            {
                if (!LoggedOnce.Add(key)) return;
            }
            Log.LogWarning($"[Btr] {key}: {e}");
        }

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            Cfg = new BtrConfig(Config);

            try
            {
                var harmony = new Harmony(Guid);
                harmony.PatchAll(typeof(BtrDrivablePlugin).Assembly);
                Logger.LogInfo("Harmony patches applied.");
            }
            catch (Exception e)
            {
                Logger.LogError("Harmony patch failed: " + e);
            }

            var go = new GameObject("BtrDrivableManager");
            DontDestroyOnLoad(go);
            go.AddComponent<BtrDrivableManager>();
            BtrSummonController.Ensure();

            Logger.LogInfo("BTR Drivable v" + Version + " loaded.");
        }

        private void Update()
        {
            if (_uiaRegistered) return;
            _uiaTimer -= Time.unscaledDeltaTime;
            if (_uiaTimer > 0f) return;
            _uiaTimer = 1f;
            if (BtrSummonController.TryRegisterWithUseItemsAnywhere()) _uiaRegistered = true;
        }
    }
}












