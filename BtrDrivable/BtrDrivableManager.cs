using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.Vehicle;
using UnityEngine;

namespace BtrDrivable
{
    internal sealed class BtrDrivableManager : MonoBehaviour
    {
        public BtrDrivableManager(IntPtr pointer) : base(pointer) { }
        internal static BtrDrivableManager Active;

        private DrivableBtr _vehicle;
        private bool _loggedActive;
        private bool _preloadStarted;
        private float _uiaTimer = 1f;
        private bool _uiaRegistered;

        internal DrivableBtr Vehicle => _vehicle;

        private void Awake()
        {
            Active = this;
        }

        private void Update()
        {
            if (Active != this) return;

            if (!_uiaRegistered)
            {
                _uiaTimer -= Time.unscaledDeltaTime;
                if (_uiaTimer <= 0f)
                {
                    _uiaTimer = 1f;
                    try { _uiaRegistered = BtrSummonController.TryRegisterWithUseItemsAnywhere(); } catch { }
                }
            }

            if (!Singleton<GameWorld>.Instantiated)
            {
                if (_vehicle != null) ReleaseVehicle();
                _loggedActive = false;
                _preloadStarted = false;
                return;
            }

            if (!_loggedActive)
            {
                _loggedActive = true;
                var world = Singleton<GameWorld>.Instance;
                BtrDrivablePlugin.Log.LogInfo($"[Btr] manager active in raid (location={world.LocationId})");
            }

            if (!_preloadStarted)
            {
                _preloadStarted = true;
                try { StartCoroutine(PreloadVehicleRoutine()); } catch { }
            }
        }

        // Raid-start preload: instantiate and fully set up the BTR while the raid loads, keep it inactive,
        // and simply redeploy it when the airdrop lands (no Instantiate / Setup hitch on the landing frame).
        private System.Collections.IEnumerator PreloadVehicleRoutine()
        {
            var log = BtrDrivablePlugin.Log;
            float waited = 0f;
            while (waited < 30f)
            {
                waited += Time.unscaledDeltaTime;
                GameWorld w = null;
                try { w = Singleton<GameWorld>.Instance; } catch { }
                if (w != null && w.MainPlayer != null) break;
                yield return null;
            }
            for (int i = 0; i < 30; i++) yield return null;
            if (!Singleton<GameWorld>.Instantiated || _vehicle != null) yield break;
            DrivableBtr db = null;
            try { db = CreatePreloadedVehicle(); }
            catch (Exception e) { if (log != null) log.LogWarning("[Btr] preload failed: " + e.Message); }
            if (db == null) yield break;
            _vehicle = db;
            log.LogInfo("[Btr] BTR preloaded at raid start");
            float t = 0f;
            while (t < 2.0f && db != null && !db.DeferredInitDone) { t += Time.unscaledDeltaTime; yield return null; }
            if (db != null && db.IsPreloaded && db.gameObject != null)
            {
                db.gameObject.SetActive(false);
                log.LogInfo("[Btr] preloaded BTR parked (inactive) until airdrop");
            }
            try { BtrSummonController.PrebuildDropVisual(); } catch { }
        }

        private DrivableBtr CreatePreloadedVehicle()
        {
            var cfg = BtrDrivablePlugin.Cfg;
            if (cfg == null) return null;
            string skin = cfg.Skin.Value;
            var prefab = LoadPrefab(ref skin);
            if (prefab == null) return null;
            var go = Instantiate(prefab, new Vector3(0f, -2000f, 0f), Quaternion.identity);
            go.name = "DrivableBTR_Preload";
            var view = go.GetComponent<BTRView>();
            if (view == null) { Destroy(go); return null; }
            var db = go.AddComponent<DrivableBtr>();
            db.Setup(view, cfg);
            db.MarkPreloaded();
            return db;
        }

        internal bool SpawnAt(Vector3 pos, float yawDegrees, string source)
        {
            var cfg = BtrDrivablePlugin.Cfg;
            var log = BtrDrivablePlugin.Log;
            if (cfg == null) return false;

            if (_vehicle != null && _vehicle.IsPreloaded)
            {
                if (TryGround(pos, out float pgy)) pos.y = pgy + 0.02f;
                if (_vehicle.RedeployAt(pos, yawDegrees))
                {
                    log.LogInfo($"[Btr] redeployed preloaded BTR at {pos} yaw={yawDegrees:0} via {source}");
                    return true;
                }
            }

            string skin = cfg.Skin.Value;
            var prefab = LoadPrefab(ref skin);
            if (prefab == null)
            {
                log.LogError("[Btr] BTR prefab not found (Resources: BTRTemplates/Client/BTRView/Variants/{skin}/BTRView{skin})");
                return false;
            }

            if (TryGround(pos, out float gy)) pos.y = gy + 0.02f;
            Quaternion rot = Quaternion.Euler(0f, yawDegrees, 0f);
            return CreateVehicle(prefab, pos, rot, skin, source);
        }

        private bool CreateVehicle(GameObject prefab, Vector3 pos, Quaternion rot, string skin, string source)
        {
            var cfg = BtrDrivablePlugin.Cfg;
            var log = BtrDrivablePlugin.Log;

            if (_vehicle != null)
            {
                var old = _vehicle.gameObject;
                old.SetActive(false);
                Destroy(old);
                _vehicle = null;
            }

            GameObject go;
            try
            {
                go = Instantiate(prefab, pos, rot);
            }
            catch (Exception e)
            {
                log.LogError("[Btr] instantiate failed: " + e);
                return false;
            }
            go.name = "DrivableBTR";

            var view = go.GetComponent<BTRView>();
            if (view == null)
            {
                log.LogError("[Btr] prefab has no BTRView component");
                Destroy(go);
                return false;
            }

            DrivableBtr db = null;
            try
            {
                db = go.AddComponent<DrivableBtr>();
                db.Setup(view, cfg);
            }
            catch (Exception e)
            {
                log.LogError("[Btr] setup failed: " + e);
                if (db != null) Destroy(go);
                return false;
            }

            _vehicle = db;
            log.LogInfo($"[Btr] spawned BTR ({skin}) at {pos} yaw={rot.eulerAngles.y:0} via {source}");
            return true;
        }

        private void ReleaseVehicle()
        {
            var v = _vehicle;
            _vehicle = null;
            if (v == null) return;
            try { v.HandleRaidEnd(); } catch { }
            if (v != null) Destroy(v.gameObject);
        }

        internal static GameObject LoadPrefab(ref string skin)
        {
            try
            {
                var chosen = BtrGarage.SelectedPrefab;
                if (chosen != null && chosen.GetComponent<BTRView>() != null)
                {
                    skin = BtrGarage.SelectedName ?? skin;
                    return chosen;
                }
            }
            catch { }
            string[] known = { "Cleare", "HeavyDirt", "Tarcola", "Dirt" };
            string want = string.IsNullOrEmpty(skin) ? "Cleare" : skin.Trim();
            var order = new List<string> { want };
            foreach (var k in known)
                if (!order.Contains(k)) order.Add(k);

            foreach (var s in order)
            {
                var p = Resources.Load<GameObject>("BTRTemplates/Client/BTRView/Variants/" + s + "/BTRView" + s);
                if (p != null)
                {
                    if (s != want)
                        BtrDrivablePlugin.Log.LogWarning($"[Btr] skin '{want}' not found, using '{s}'");
                    skin = s;
                    return p;
                }
            }
            return null;
        }

        private static bool TryGround(Vector3 around, out float groundY)
        {
            groundY = around.y;
            try
            {
                int mask = EFTHardSettings.Instance.MOVEMENT_MASK.value;
                mask |= LayersMaskController.HighPolyWithTerrainMask.value;
                mask |= LayersMaskController.TerrainLowPoly.value;
                mask |= LayersMaskController.DefaultLayerMask.value;
                mask &= ~LayersMaskController.PlayerMask.value;
                Vector3 origin = around + Vector3.up * 1.0f;
                if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 30f,
                        mask, QueryTriggerInteraction.Ignore))
                {
                    groundY = hit.point.y;
                    return true;
                }
                if (Physics.Raycast(origin, Vector3.down, out hit, 30f,
                        EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore))
                {
                    groundY = hit.point.y;
                    return true;
                }
            }
            catch { }
            return false;
        }
    }
}
