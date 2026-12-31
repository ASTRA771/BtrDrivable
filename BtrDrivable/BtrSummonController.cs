using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Audio.Vehicles.BTR;
using Comfort.Common;
using EFT;
using EFT.Airdrop;
using EFT.Vehicle;
using EFT.Communications;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.SynchronizableObjects;
using UnityEngine;
using UnityEngine.AI;

namespace BtrDrivable
{
    internal sealed class BtrSummonController : MonoBehaviour
    {
        public BtrSummonController(IntPtr pointer) : base(pointer) { }
        internal static BtrSummonController Instance;
        internal const string DropMarker = "btr_drivable_airdrop_drop_v1";
        private static GameObject _prebuiltVisual;

        // Pre-instantiate the hanging drop model at raid start so releasing the drop does not hitch.
        internal static void PrebuildDropVisual()
        {
            try
            {
                if (_prebuiltVisual != null) return;
                var cfg = BtrDrivablePlugin.Cfg;
                string skin = cfg != null ? cfg.Skin.Value : "Cleare";
                var prefab = BtrDrivableManager.LoadPrefab(ref skin);
                if (prefab == null) return;
                _prebuiltVisual = Instantiate(prefab);
                _prebuiltVisual.name = "BtrDrivable_DropVisual_Prebuilt";
                _prebuiltVisual.SetActive(false);
                Log("drop visual prebuilt for airdrop");
            }
            catch (Exception e) { LogOnce("prebuild-visual", e); }
        }

        private enum Phase { Idle, Waiting, PlaneFlying, DropFalling }

        private Phase _phase = Phase.Idle;
        private float _timer;
        private Vector3 _flarePos;
        private Vector3 _dropSpot;
        private float _dropYaw;
        private AirdropSynchronizableObject _btrDrop;
        private GameObject _dropVisual;
        private bool _dropConfigTried;
        private float _landedTimer = -1f;
        private bool _summonedThisRaid;
        private float _lastFlareAcceptedTime = -100f;
        private float _lastRejectNoticeTime = -100f;

        private Transform _parachuteRig;
        private GameObject _paraOrig;
        private LootableContainer _airdropLoot;
        private BoxCollider _airdropLootCollider;
        private Animator _paraOrigAnim;
        private Transform _paraOrigParent;
        private Vector3 _paraOrigLocalPos;
        private Vector3 _paraOrigLocalScale;
        private Quaternion _paraOrigLocalRot;
        private readonly List<GameObject> _canopyClones = new List<GameObject>();
        private readonly List<Animator> _paraCloneAnims = new List<Animator>();

        internal static void Ensure()
        {
            if (Instance != null) return;
            var go = new GameObject("BtrDrivableSummon");
            UnityEngine.Object.DontDestroyOnLoad(go);
            Instance = go.AddComponent<BtrSummonController>();
        }

        private void Awake()
        {
            Instance = this;
        }

        internal static bool IsBtrFlareAmmo(AmmoTemplate ammo)
        {
            try
            {
                if (ammo == null) return false;
                var cfg = BtrDrivablePlugin.Cfg;
                if (cfg == null || !cfg.SummonEnabled.Value) return false;
                string id = ammo._id.ToString();
                return string.Equals(id, cfg.StickAmmoTemplateId.Value, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(id, cfg.CartridgeTemplateId.Value, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        internal static void OnBtrFlare(AmmoTemplate ammo, Vector3 flarePosition)
        {
            Ensure();
            if (Instance != null) Instance.HandleFlare(flarePosition);
        }

        // Local fallback trigger: called from the FirearmController flare-shot hooks so the summon
        // works even if the vanilla FlareSuccess network event is not dispatched in a local raid.
        internal static void OnLocalFlareShot(Ammo flareItem, Vector3 shotPosition)
        {
            try
            {
                if (flareItem == null) return;
                var tmpl = flareItem.AmmoTemplate;
                if (!IsBtrFlareAmmo(tmpl)) return;
                Ensure();
                if (Instance == null) return;
                string id = tmpl._id.ToString();
                Log($"BTR flare shot detected locally (ammo={id}, pos={shotPosition})");
                Instance.HandleFlare(shotPosition);
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("flare-shot-local", e); }
        }

        internal static void OnDropContainerTaken(AirdropSynchronizableObject drop)
        {
            Ensure();
            if (Instance != null) Instance.BindDrop(drop);
        }

        internal static bool IsDropMarker(string lootTemplateId)
        {
            return string.Equals(lootTemplateId, DropMarker, StringComparison.Ordinal);
        }

        private const string BtrStickTemplateId = "62b7a100b7c0f1e2a3d40001";
        private static bool _uiaChecked;

        internal static bool TryRegisterWithUseItemsAnywhere()
        {
            if (_uiaChecked) return true;
            try
            {
                Type cfgType = null;
                var asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length; i++)
                {
                    try { cfgType = asms[i].GetType("UseItemsAnywhere.Configuration", false); }
                    catch { cfgType = null; }
                    if (cfgType != null) break;
                }
                if (cfgType == null) return false;
                _uiaChecked = true;

                var fld = cfgType.GetField("FlareIds", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                object setObj = fld != null ? fld.GetValue(null) : null;
                if (setObj == null)
                {
                    if (BtrDrivablePlugin.Log != null)
                        BtrDrivablePlugin.Log.LogWarning("[Btr] Use Items Anywhere: Configuration.FlareIds not found; BTR signal stick binding may not be available");
                    return true;
                }

                var cfg = BtrDrivablePlugin.Cfg;
                var ids = new List<string> { BtrStickTemplateId };
                if (cfg != null)
                {
                    ids.Add(cfg.StickAmmoTemplateId.Value);
                    ids.Add(cfg.CartridgeTemplateId.Value);
                }

                int added = 0;
                if (setObj is HashSet<string> strSet)
                {
                    // Use Items Anywhere 3.x: static readonly HashSet<string> FlareIds
                    foreach (var id in ids)
                        if (!string.IsNullOrEmpty(id) && id.Length == 24 && strSet.Add(id)) added++;
                }
                else if (setObj is HashSet<MongoID> mongoSet)
                {
                    // Use Items Anywhere 2.x: HashSet<MongoID>
                    foreach (var id in ids)
                    {
                        if (string.IsNullOrEmpty(id) || id.Length != 24) continue;
                        try { if (mongoSet.Add(new MongoID(id))) added++; } catch { }
                    }
                }
                else
                {
                    var t = setObj.GetType();
                    var mStr = t.GetMethod("Add", new[] { typeof(string) });
                    var mMongo = t.GetMethod("Add", new[] { typeof(MongoID) });
                    foreach (var id in ids)
                    {
                        if (string.IsNullOrEmpty(id) || id.Length != 24) continue;
                        try
                        {
                            bool r = false;
                            if (mStr != null) r = (bool)mStr.Invoke(setObj, new object[] { id });
                            else if (mMongo != null) r = (bool)mMongo.Invoke(setObj, new object[] { new MongoID(id) });
                            if (r) added++;
                        }
                        catch { }
                    }
                }
                if (BtrDrivablePlugin.Log != null)
                    BtrDrivablePlugin.Log.LogInfo($"[Btr] Use Items Anywhere: FlareIds type={setObj.GetType().FullName}, registered {added} BTR signal id(s) as flares (pockets special slot binding allowed)");
                return true;
            }
            catch (Exception e)
            {
                BtrDrivablePlugin.LogOnce("uia-flareids", e);
                _uiaChecked = true;
                return true;
            }
        }

        private void HandleFlare(Vector3 flarePos)
        {
            var cfg = BtrDrivablePlugin.Cfg;
            if (cfg == null) return;
            float now = Time.time;
            if (_summonedThisRaid)
            {
                if (now - _lastFlareAcceptedTime < 10f) return;
                if (now - _lastRejectNoticeTime < 4f) return;
                _lastRejectNoticeTime = now;
                Log("BTR flare rejected: the one allowed BTR delivery for this raid was already requested");
                Notify("请求被拒绝：本局已呼叫过 BTR 支援，单局仅可呼叫一次", "Request denied: BTR support has already been called in this raid. Only one request is allowed per raid.");
                return;
            }
            if (_phase != Phase.Idle)
            {
                Log("BTR flare rejected: a BTR delivery is already in progress");
                Notify("请求被拒绝：BTR 投送正在进行中", "Request denied: a BTR delivery is already in progress.");
                return;
            }
            _summonedThisRaid = true;
            _lastFlareAcceptedTime = now;
            _flarePos = flarePos;
            _timer = Mathf.Max(1f, cfg.SummonDelaySeconds.Value);
            _phase = Phase.Waiting;
            _btrDrop = null;
            _dropConfigTried = false;
            _landedTimer = -1f;
            Log($"BTR flare fired at {flarePos}; transport plane requested, ETA {_timer:0}s");
            Notify($"BTR-82A 支援已呼叫：运输机预计 {Mathf.RoundToInt(_timer)} 秒后抵达投放区域", $"BTR-82A support requested: the transport aircraft is expected to reach the drop zone in {Mathf.RoundToInt(_timer)} seconds.");
        }

        private void BindDrop(AirdropSynchronizableObject drop)
        {
            if (drop == null) return;
            _btrDrop = drop;
            _dropConfigTried = false;
            _landedTimer = -1f;
            Log($"BTR airdrop container reserved for the plane: {drop.name} objectId={drop.ObjectId}");
        }

        private void Update()
        {
            if (Instance != this) Instance = this;
            try
            {
                if (!Singleton<GameWorld>.Instantiated)
                {
                    _summonedThisRaid = false;
                    _lastFlareAcceptedTime = -100f;
                    _lastRejectNoticeTime = -100f;
                    if (_phase != Phase.Idle) ResetAll();
                    return;
                }
                var world = Singleton<GameWorld>.Instance;
                if (world == null || world.LocationId == "hideout")
                {
                    _summonedThisRaid = false;
                    _lastFlareAcceptedTime = -100f;
                    _lastRejectNoticeTime = -100f;
                    if (_phase != Phase.Idle) ResetAll();
                    return;
                }
                var cfg = BtrDrivablePlugin.Cfg;
                if (cfg == null) return;
                float dt = Time.deltaTime;
                SyncParachutes();

                switch (_phase)
                {
                    case Phase.Waiting:
                        _timer -= dt;
                        if (_timer <= 0f) StartPlane();
                        break;

                    case Phase.PlaneFlying:
                        _timer += dt;

                        if (_btrDrop != null && _btrDrop.IsInited && _btrDrop.gameObject != null && _btrDrop.gameObject.activeInHierarchy)
                        {
                            _phase = Phase.DropFalling;
                            _dropConfigTried = false;
                            _landedTimer = -1f;
                            Log("BTR drop released from the plane, waiting for parachute landing");
                        }
                        else if (_timer > 300f)
                        {
                            Log("BTR delivery timed out waiting for the plane to reach the drop point");
                            ResetAll();
                        }
                        break;

                    case Phase.DropFalling:
                        if (_btrDrop == null)
                        {
                            ResetAll();
                            break;
                        }
                        if (!_dropConfigTried)
                        {
                            _dropConfigTried = true;
                            ApplyFastDropSettings(_btrDrop);
                            ConfigureDropVisuals(_btrDrop);
                        }
                        UpdateDropStage(dt);
                        break;
                }
            }
            catch (Exception e)
            {
                BtrDrivablePlugin.LogOnce("summon-update", e);
            }
        }

        private void StartPlane()
        {
            var cfg = BtrDrivablePlugin.Cfg;
            if (!TryFindDropSpot(_flarePos, out Vector3 spot, out float yaw))
            {
                Log("no valid BTR drop spot found near the flare; delivery aborted");
                Notify("未能在信号弹附近找到合适的 BTR 投放点", "No suitable BTR drop site could be found near the signal flare.");
                ResetAll();
                return;
            }
            _dropSpot = spot;
            _dropYaw = yaw;

            try
            {
                var cw = Singleton<GameWorld>.Instance as ClientGameWorld;
                var proc = cw != null ? cw.ClientSynchronizableObjectLogicProcessor : null;
                if (proc == null)
                {
                    Log("ClientSynchronizableObjectLogicProcessor unavailable; delivery aborted");
                    ResetAll();
                    return;
                }

                SynchronizableObject planeObj = proc.TakeFromPool(SynchronizableObjectType.AirPlane);
                if (planeObj == null)
                {
                    Log("TakeFromPool(AirPlane) returned null; delivery aborted");
                    ResetAll();
                    return;
                }

                _btrDrop = null;
                _dropConfigTried = false;
                _landedTimer = -1f;
                _timer = 0f;
                var cap = planeObj.Logic as ClientAirPlane;
                if (cap != null && cap.OfflineServerLogic != null)
                    cap.OfflineServerLogic.ContainerTemplateId = DropMarker;
                else
                    Log("warning: ClientAirPlane.OfflineServerLogic is null (offline ServerPlane missing)");

                proc.InitSyncObject(planeObj, spot, Vector3.zero);
                _phase = Phase.PlaneFlying;
                Log($"BTR drop spot chosen: {spot} yaw={yaw:0} (flare {_flarePos}); transport plane spawned");
                Notify("运输机已起飞，正在前往 BTR 投放点", "The transport aircraft is airborne and heading for the BTR drop site.");
            }
            catch (Exception e)
            {
                LogOnce("start-plane", e);
                ResetAll();
            }
        }

        private void UpdateDropStage(float dt)
        {
            var drop = _btrDrop;
            if (drop == null || drop.gameObject == null)
            {
                ResetAll();
                return;
            }

            var logic = drop.Logic as ClientAirDrop;
            EAirdropFallingStage stage = logic != null ? logic._fallingStage : EAirdropFallingStage.None;
            EAirdropFallingStage serverStage = logic != null && logic.OfflineServerLogic != null
                ? logic.OfflineServerLogic._fallingStage
                : EAirdropFallingStage.None;
            bool landed = stage == EAirdropFallingStage.Landed
                          || serverStage == EAirdropFallingStage.Landed
                          || drop.IsStatic;

            if (!landed)
            {
                _landedTimer = -1f;
                return;
            }

            if (_landedTimer < 0f)
            {
                _landedTimer = 2.0f;
                Log($"BTR drop landed at {drop.transform.position}");
            }
            _landedTimer -= dt;
            if (_landedTimer <= 0f) FinalizeDrop();
        }

        private void FinalizeDrop()
        {
            var drop = _btrDrop;
            _btrDrop = null;
            _landedTimer = -1f;
            if (drop == null)
            {
                _phase = Phase.Idle;
                return;
            }

            Vector3 pos = drop.transform.position;
            float yaw = drop.transform.eulerAngles.y;
            if (TryGroundAt(pos.x, pos.z, pos.y, out float gy, 2.5f)) pos.y = gy + 0.02f;

            bool ok = false;
            try
            {
                var mgr = BtrDrivableManager.Active;
                if (mgr != null) ok = mgr.SpawnAt(pos, yaw, "airdrop");
            }
            catch (Exception e) { LogOnce("drop-spawn", e); }

            if (_dropVisual != null)
            {
                try { Destroy(_dropVisual); } catch { }
                _dropVisual = null;
            }
            RestoreParachutes();

            try
            {
                var cw = Singleton<GameWorld>.Instance as ClientGameWorld;
                var proc = cw != null ? cw.ClientSynchronizableObjectLogicProcessor : null;
                if (proc != null)
                {
                    var logic = drop.Logic as ClientAirDrop;
                    try { logic?.ReleaseSoundSource(); } catch { }
                    RemoveFromStaticList(proc, drop);
                    proc.ReturnToPool(drop);
                }
            }
            catch (Exception e) { LogOnce("drop-cleanup", e); }

            if (ok)
            {
                Log($"BTR delivered at {pos} yaw={yaw:0}");
            }
            else
            {
                Log("BTR drop landed but spawning the drivable vehicle failed");
            }
            _phase = Phase.Idle;
        }

        private void ResetAll()
        {
            _phase = Phase.Idle;
            _timer = 0f;
            _landedTimer = -1f;
            _btrDrop = null;
            _dropConfigTried = false;
            if (_dropVisual != null)
            {
                try { Destroy(_dropVisual); } catch { }
                _dropVisual = null;
            }
            RestoreParachutes();
        }

        private static void RemoveFromStaticList(SynchronizableObjectLogicProcessor proc, SynchronizableObject drop)
        {
            try
            {
                if (proc == null || drop == null) return;
                var list = proc._staticSynchronizableObjects;
                if (list != null && list.Contains(drop)) list.Remove(drop);
            }
            catch { }
        }

        private void ApplyFastDropSettings(AirdropSynchronizableObject drop)
        {
            try
            {
                var logic = drop != null ? drop.Logic as ClientAirDrop : null;
                var srv = logic != null ? logic.OfflineServerLogic : null;
                if (srv == null || srv._airdropSettings == null) return;
                var settings = srv._airdropSettings;
                settings.ParachuteStartOpenHeight = 70;
                settings.ParachuteEndOpenHeight = 50;
                settings.PlaneAirdropDuration = 6;
                srv._airdropSettings = settings;
                float speed = (float)settings.ParachuteEndOpenHeight / Mathf.Max(1, settings.PlaneAirdropDuration);
                Log($"BTR drop speed tuned: open {settings.ParachuteStartOpenHeight}-{settings.ParachuteEndOpenHeight}m, duration {settings.PlaneAirdropDuration}s, speed {speed:0.##}m/s");
            }
            catch (Exception e) { LogOnce("fast-drop", e); }
        }

        private void StartHangingEngine(GameObject visual)
        {
            try
            {
                var view = visual != null ? visual.GetComponent<BTRView>() : null;
                var sound = view != null ? view._soundController : null;
                if (view == null || sound == null) return;
                view.BtrState = EBtrState.Stop;
                sound.enabled = true;
                if (sound._indoorSoundContext != null) sound._indoorSoundContext.enabled = true;
                if (sound._outdoorSoundContext != null) sound._outdoorSoundContext.enabled = true;
                sound.Initialize(view, view._goInDurationMs, view._goOutDurationMs);
                DrivableBtr.SilenceSoundPhrases(sound);
                try
                {
                    var act = sound._unsubscribeOnDestroy;
                    if (act != null) { act.Invoke(); sound._unsubscribeOnDestroy = null; }
                }
                catch { }
                DrivableBtr.StartEngineSound(sound, view);
                Log("hanging engine sound started");
            }
            catch (Exception e) { LogOnce("hanging-engine", e); }
        }

        private void ConfigureDropVisuals(AirdropSynchronizableObject sync)
        {
            try
            {
                Transform dropT = sync.transform;
                Transform paraT = sync.Parachute != null ? sync.Parachute.transform : null;
                Transform flareT = sync.AirdropFlare != null ? sync.AirdropFlare.transform : null;
                Transform dustT = sync.AirdropDust != null ? sync.AirdropDust.transform : null;

                foreach (var r in sync.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    Transform t = r.transform;
                    if (paraT != null && t.IsChildOf(paraT)) continue;
                    if (flareT != null && t.IsChildOf(flareT)) continue;
                    if (dustT != null && t.IsChildOf(dustT)) continue;
                    r.enabled = false;
                }
                if (sync.DecalRenderers != null)
                    foreach (var dr in sync.DecalRenderers) { if (dr != null) dr.enabled = false; }

                try
                {
                    var loot = sync.GetComponentInChildren<LootableContainer>(true);
                    if (loot != null)
                    {
                        loot.enabled = false;
                        _airdropLoot = loot;
                        var lc = loot.GetComponentInChildren<BoxCollider>(true);
                        if (lc != null && lc != sync.CollisionCollider)
                        {
                            lc.enabled = false;
                            _airdropLootCollider = lc;
                        }
                    }
                }
                catch { }

                if (paraT != null) SetupTriParachutes(sync, dropT, paraT);

                var cfg = BtrDrivablePlugin.Cfg;
                string skin = cfg != null ? cfg.Skin.Value : "Cleare";
                GameObject prefab = BtrDrivableManager.LoadPrefab(ref skin);
                if (prefab == null)
                {
                    Log("BTR prefab not found for drop visual; dropping without hanging model");
                    return;
                }

                GameObject visual = null;
                if (_prebuiltVisual != null)
                {
                    visual = _prebuiltVisual;
                    _prebuiltVisual = null;
                }
                if (visual == null) visual = Instantiate(prefab);
                visual.name = "BtrDrivable_DropVisual";
                visual.SetActive(false);

                Vector3 localBottom = Vector3.zero;
                BoxCollider col = sync.CollisionCollider;
                if (col != null)
                {
                    Bounds b = col.bounds;
                    Vector3 worldBottom = new Vector3(b.center.x, b.min.y, b.center.z);
                    Vector3 lb = dropT.InverseTransformPoint(worldBottom);
                    localBottom = new Vector3(0f, lb.y, 0f);
                }

                visual.transform.SetParent(dropT, false);
                visual.transform.localPosition = localBottom + Vector3.up * 0.03f;
                visual.transform.localRotation = Quaternion.identity;

                foreach (var mb in visual.GetComponentsInChildren<MonoBehaviour>(true)) { if (mb != null) mb.enabled = false; }
                foreach (var c in visual.GetComponentsInChildren<Collider>(true)) { if (c != null) c.enabled = false; }
                foreach (var rb in visual.GetComponentsInChildren<Rigidbody>(true)) { if (rb != null) { rb.isKinematic = true; rb.useGravity = false; } }
                foreach (var l in visual.GetComponentsInChildren<Light>(true)) { if (l != null) l.enabled = false; }

                visual.SetActive(true);
                _dropVisual = visual;
                StartHangingEngine(visual);
                if (DrivableBtr.IsGameNight())
                {
                    DrivableBtr.CreateHangingHeadlights(visual.transform);
                    Log("night drop: headlights enabled");
                }
                Log("BTR hanging model attached under the airdrop parachute");
            }
            catch (Exception e)
            {
                LogOnce("drop-visual", e);
            }
        }

        private const int CanopyCount = 3;
        private const float CanopyScale = 1.35f;
        private const float CanopyTiltDegrees = 30f;
        private const float CanopyRootRadius = 0.85f;
        private const float CanopyFirstAngleDeg = 90f;

        private void SetupTriParachutes(AirdropSynchronizableObject sync, Transform dropT, Transform paraT)
        {
            _paraOrig = paraT.gameObject;
            _paraOrigParent = paraT.parent;
            _paraOrigLocalPos = paraT.localPosition;
            _paraOrigLocalRot = paraT.localRotation;
            _paraOrigLocalScale = paraT.localScale;

            Vector3 baseDropLocal = dropT.InverseTransformPoint(paraT.position);
            var rigGo = new GameObject("BtrDrivable_TriParachutes");
            _parachuteRig = rigGo.transform;
            _parachuteRig.SetParent(dropT, false);
            _parachuteRig.localPosition = baseDropLocal;
            _parachuteRig.localRotation = Quaternion.identity;
            _parachuteRig.localScale = Vector3.one;

            Material sharedMat = null;
            var origRenderer = paraT.GetComponentInChildren<Renderer>(true);
            if (origRenderer != null) sharedMat = origRenderer.sharedMaterial;

            for (int i = 0; i < CanopyCount; i++)
            {
                GameObject canopy;
                if (i == 0) canopy = _paraOrig;
                else
                {
                    canopy = Instantiate(_paraOrig, _parachuteRig, false);
                    canopy.name = "BtrDrivable_Canopy" + i;
                }
                Transform t = canopy.transform;
                t.SetParent(_parachuteRig, false);

                float a = (CanopyFirstAngleDeg + i * (360f / CanopyCount)) * Mathf.Deg2Rad;
                Vector3 radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 tangent = Vector3.Cross(Vector3.up, radial);
                t.localPosition = radial * CanopyRootRadius;
                t.localRotation = Quaternion.AngleAxis(CanopyTiltDegrees, tangent);
                t.localScale = _paraOrigLocalScale * CanopyScale;

                if (i > 0)
                {
                    if (sharedMat != null)
                    {
                        foreach (var r in canopy.GetComponentsInChildren<Renderer>(true))
                            if (r != null) r.sharedMaterial = sharedMat;
                    }
                    _canopyClones.Add(canopy);
                    var anim = canopy.GetComponent<Animator>();
                    if (anim == null) anim = canopy.GetComponentInChildren<Animator>(true);
                    if (anim != null) _paraCloneAnims.Add(anim);
                    canopy.SetActive(_paraOrig.activeSelf);
                }
            }

            _paraOrigAnim = _paraOrig.GetComponent<Animator>();
            if (_paraOrigAnim == null) _paraOrigAnim = _paraOrig.GetComponentInChildren<Animator>(true);
            Log($"triple parachute rig built: {CanopyCount} canopies, tilt {CanopyTiltDegrees:0} deg, root radius {CanopyRootRadius:0.##} m");
        }

        private void SyncParachutes()
        {
            if (_paraOrig == null || _canopyClones.Count == 0) return;
            bool active = _paraOrig.activeSelf;
            bool origAnimOk = _paraOrigAnim != null && _paraOrigAnim.isActiveAndEnabled && _paraOrigAnim.runtimeAnimatorController != null;
            bool collision = false;
            if (active && origAnimOk)
            {
                try { collision = _paraOrigAnim.GetBool("collision"); } catch { origAnimOk = false; }
            }
            for (int i = 0; i < _canopyClones.Count; i++)
            {
                var c = _canopyClones[i];
                if (c == null) continue;
                if (c.activeSelf != active) c.SetActive(active);
                if (!active || i >= _paraCloneAnims.Count) continue;
                var ca = _paraCloneAnims[i];
                if (ca == null || !ca.isActiveAndEnabled || ca.runtimeAnimatorController == null) continue;
                try
                {
                    if (origAnimOk && ca.GetBool("collision") != collision) ca.SetBool("collision", collision);
                }
                catch { }
            }
        }

        private void RestoreParachutes()
        {
            try
            {
                if (_airdropLoot != null) _airdropLoot.enabled = true;
                if (_airdropLootCollider != null) _airdropLootCollider.enabled = true;
            }
            catch { }
            _airdropLoot = null;
            _airdropLootCollider = null;

            try
            {
                for (int i = 0; i < _canopyClones.Count; i++)
                    if (_canopyClones[i] != null) Destroy(_canopyClones[i]);
            }
            catch { }
            _canopyClones.Clear();
            _paraCloneAnims.Clear();
            if (_paraOrig != null && _paraOrigParent != null)
            {
                try
                {
                    _paraOrig.transform.SetParent(_paraOrigParent, false);
                    _paraOrig.transform.localPosition = _paraOrigLocalPos;
                    _paraOrig.transform.localRotation = _paraOrigLocalRot;
                    _paraOrig.transform.localScale = _paraOrigLocalScale;
                }
                catch { }
            }
            if (_parachuteRig != null)
            {
                try { Destroy(_parachuteRig.gameObject); } catch { }
                _parachuteRig = null;
            }
            _paraOrig = null;
            _paraOrigAnim = null;
            _paraOrigParent = null;
        }

        private const float FootprintHalfWidth = 1.45f;
        private const float FootprintHalfLength = 3.9f;
        private const float DropMapMargin = 2.0f;
        private readonly List<ConcaveBorder> _dropMapBorders = new List<ConcaveBorder>();
        private bool _dropNavValid;
        private Vector3 _dropNavOrigin;
        private readonly NavMeshPath _dropNavPath = new NavMeshPath();

        private void RefreshDropMapBorders()
        {
            _dropMapBorders.Clear();
            try
            {
                var borders = UnityEngine.Object.FindObjectsOfType<LevelBorder>(true);
                if (borders == null) return;
                for (int i = 0; i < borders.Length; i++)
                {
                    var b = borders[i];
                    if (b == null || b.Points == null || b.Points.Length < 2) continue;
                    try
                    {
                        var poly = b.CreateConcaveBorder();
                        if (poly != null) _dropMapBorders.Add(poly);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private bool IsDropSpotReachable(Vector3 center)
        {
            if (!_dropNavValid) return true;
            try
            {
                if (!NavMesh.SamplePosition(new Vector3(center.x, center.y + 1f, center.z), out NavMeshHit hit, 10f, NavMesh.AllAreas)) return false;
                if (!NavMesh.CalculatePath(_dropNavOrigin, hit.position, NavMesh.AllAreas, _dropNavPath)) return false;
                return _dropNavPath.status == NavMeshPathStatus.PathComplete;
            }
            catch { return true; }
        }

        private bool IsInsideDropMap(Vector3 center, float yaw)
        {
            if (_dropMapBorders.Count == 0) return true;
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            float hw = FootprintHalfWidth + DropMapMargin;
            float hl = FootprintHalfLength + DropMapMargin;
            Vector3[] offsets =
            {
                Vector3.zero,
                new Vector3(-hw, 0f, -hl), new Vector3(0f, 0f, -hl), new Vector3(hw, 0f, -hl),
                new Vector3(-hw, 0f, 0f), new Vector3(hw, 0f, 0f),
                new Vector3(-hw, 0f, hl), new Vector3(0f, 0f, hl), new Vector3(hw, 0f, hl)
            };
            for (int bi = 0; bi < _dropMapBorders.Count; bi++)
            {
                var poly = _dropMapBorders[bi];
                bool ok = true;
                for (int i = 0; i < offsets.Length; i++)
                {
                    Vector3 p = center + rot * offsets[i];
                    if (!poly.Contains(p.x, p.z)) { ok = false; break; }
                }
                if (ok) return true;
            }
            return false;
        }

        private bool TryFindDropSpot(Vector3 flare, out Vector3 spot, out float yaw)
        {
            RefreshDropMapBorders();
            if (_dropMapBorders.Count == 0) Log("map border not found for drop validation");
            var cfg = BtrDrivablePlugin.Cfg;
            float minR = Mathf.Clamp(cfg.DropSearchMinDistance.Value, 5f, 300f);
            float maxR = Mathf.Max(minR + 5f, Mathf.Clamp(cfg.DropSearchMaxDistance.Value, minR + 5f, 400f));
            float maxDiff = Mathf.Max(0.1f, cfg.DropMaxGroundHeightDiff.Value);
            float clearR = Mathf.Max(1f, cfg.DropObstacleClearanceRadius.Value);

            float anchorY;
            if (!TryGroundAt(flare.x, flare.z, flare.y, out anchorY, 100f)) anchorY = flare.y;
            _dropNavValid = false;
            try
            {
                if (NavMesh.SamplePosition(new Vector3(flare.x, anchorY + 1f, flare.z), out NavMeshHit navHit, 18f, NavMesh.AllAreas))
                {
                    _dropNavOrigin = navHit.position;
                    _dropNavValid = true;
                }
            }
            catch { }

            spot = new Vector3(flare.x, anchorY, flare.z);
            yaw = 0f;
            float best = float.MaxValue;
            bool found = false;

            const int angles = 24;
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1 && found) break;
                float rStart = pass == 0 ? minR : 8f;
                float rEnd = pass == 0 ? maxR : minR;
                if (rEnd + 0.01f < rStart) continue;
                int rings = pass == 0 ? 10 : 4;
                for (int ri = 0; ri < rings; ri++)
                {
                    float r = rings > 1 ? Mathf.Lerp(rStart, rEnd, ri / (float)(rings - 1)) : rStart;
                    for (int ai = 0; ai < angles; ai++)
                    {
                        float a = (ai + (ri & 1) * 0.5f) * (Mathf.PI * 2f / angles);
                        float cx = flare.x + Mathf.Cos(a) * r;
                        float cz = flare.z + Mathf.Sin(a) * r;
                        if (!TryGroundAt(cx, cz, flare.y, out float gy, 100f)) continue;

                        Vector3 c = new Vector3(cx, gy, cz);
                        float dx = flare.x - cx;
                        float dz = flare.z - cz;
                        float cyaw = (dx * dx + dz * dz) > 0.01f ? Mathf.Atan2(dx, dz) * Mathf.Rad2Deg : 0f;

                        if (!EvaluateSpot(c, cyaw, maxDiff, clearR, out float diff)) continue;

                        float score = diff * 10f + r * 0.05f + Mathf.Abs(gy - anchorY) * 0.15f;
                        if (score < best)
                        {
                            best = score;
                            spot = c;
                            yaw = cyaw;
                            found = true;
                        }
                    }
                }
            }

            if (!found)
            {
                if (TryGroundAt(flare.x, flare.z, flare.y, out float fy, 100f))
                {
                    Vector3 fallback = new Vector3(flare.x, fy, flare.z);
                    if (IsInsideDropMap(fallback, 0f) && IsDropSpotReachable(fallback))
                    {
                        Log("drop spot search found no fully clear spot; falling back to the flare ground position");
                        spot = fallback;
                        yaw = 0f;
                        return true;
                    }
                }
                Log("no reachable in-map BTR drop spot found near the flare; delivery aborted");
                return false;
            }
            return true;
        }

        private bool EvaluateSpot(Vector3 c, float yaw, float maxDiff, float radius, out float diff)
        {
            diff = 0f;
            if (!IsInsideDropMap(c, yaw)) return false;
            if (!IsDropSpotReachable(c)) return false;
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            float min = c.y, max = c.y;
            int ok = 0;
            for (int ix = -1; ix <= 1; ix += 2)
            {
                for (int iz = -1; iz <= 1; iz += 2)
                {
                    Vector3 p = c + rot * new Vector3(ix * FootprintHalfWidth, 0f, iz * FootprintHalfLength);
                    if (!TryGroundAt(p.x, p.z, c.y, out float h, 25f)) return false;
                    if (h < min) min = h;
                    if (h > max) max = h;
                    ok++;
                }
            }
            if (ok < 4) return false;
            diff = max - min;
            if (diff > maxDiff) return false;

            try
            {
                if (Physics.Raycast(new Vector3(c.x, c.y + 40f, c.z), Vector3.down, out RaycastHit wh, 80f,
                        LayersMaskController.WaterLayer, QueryTriggerInteraction.Collide))
                {
                    if (wh.point.y > c.y + 0.15f) return false;
                }
            }
            catch { }

            Vector3 fwd = rot * Vector3.forward;
            for (int i = -1; i <= 1; i++)
            {
                Vector3 p = c + fwd * (i * 2.3f);
                Vector3 a = p + Vector3.up * (radius + 0.45f);
                Vector3 b = p + Vector3.up * (radius + 2.1f);
                if (Physics.CheckCapsule(a, b, radius, ~0, QueryTriggerInteraction.Ignore)) return false;
            }
            if (Physics.CheckSphere(c + Vector3.up * 7.5f, radius + 0.8f, ~0, QueryTriggerInteraction.Ignore)) return false;
            return true;
        }

        private static bool TryGroundAt(float x, float z, float refY, out float groundY, float up = 80f)
        {
            groundY = refY;
            Vector3 origin = new Vector3(x, refY + up, z);
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, up + 140f,
                    LayersMaskController.TerrainLowPoly, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y < 0.5f) return false;
                groundY = hit.point.y;
                return true;
            }
            return false;
        }

        private static void Log(string msg)
        {
            if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogInfo("[Btr] summon: " + msg);
        }

        internal static bool IsChineseLocale()
        {
            try
            {
                var lm = LocalizationManager.Instance;
                if (lm != null && !string.IsNullOrEmpty(lm.Culture))
                {
                    string c = lm.Culture;
                    return c.Equals("ch", StringComparison.OrdinalIgnoreCase) || c.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { }
            try
            {
                var lang = Application.systemLanguage;
                return lang == SystemLanguage.Chinese || lang == SystemLanguage.ChineseSimplified || lang == SystemLanguage.ChineseTraditional;
            }
            catch { return false; }
        }

        private static void Notify(string zh, string en)
        {
            try
            {
                string text = IsChineseLocale() ? zh : en;
                NotificationManager.DisplayNotification(new CustomNotification(text));
            }
            catch { }
        }

        private static void LogOnce(string key, Exception e)
        {
            BtrDrivablePlugin.LogOnce("summon-" + key, e);
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(ClientGameWorld), "FlareSuccessEventHandler")]
    internal static class BtrFlareInterceptPatch
    {
        [HarmonyLib.HarmonyPrefix]
        private static bool Prefix(string profileId, Vector3 flarePosition, AmmoTemplate ammoTemplate)
        {
            try
            {
                if (BtrSummonController.IsBtrFlareAmmo(ammoTemplate))
                {
                    BtrSummonController.OnBtrFlare(ammoTemplate, flarePosition);
                    return false;
                }
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("flare-intercept", e); }
            return true;
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(Player.FirearmController), "LaunchFlareGunShot")]
    internal static class BtrFlareLaunchGunShotPatch
    {
        [HarmonyLib.HarmonyPrefix]
        private static void Prefix(Ammo flareItem)
        {
            try
            {
                Vector3 pos = Vector3.zero;
                try
                {
                    var w = Singleton<GameWorld>.Instance;
                    var pl = w != null ? w.MainPlayer : null;
                    if (pl != null) pos = pl.Position;
                }
                catch { }
                BtrSummonController.OnLocalFlareShot(flareItem, pos);
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("flare-launchgunshot", e); }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(Player.FirearmController), "InitiateFlare")]
    internal static class BtrFlareInitiatePatch
    {
        [HarmonyLib.HarmonyPrefix]
        private static void Prefix(Ammo flareItem, Vector3 shotPosition)
        {
            try { BtrSummonController.OnLocalFlareShot(flareItem, shotPosition); }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("flare-initiate", e); }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(ClientFirearmController), "CreateFlareShot")]
    internal static class BtrFlareCreateShotPatch
    {
        [HarmonyLib.HarmonyPrefix]
        private static void Prefix(Ammo ammo, Vector3 shotPosition)
        {
            try { BtrSummonController.OnLocalFlareShot(ammo, shotPosition); }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("flare-createshot", e); }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(ServerAirdropManager), "InitContainerLoot")]
    internal static class BtrDropContainerPatch
    {
        [HarmonyLib.HarmonyPrefix]
        private static bool Prefix(AirdropSynchronizableObject container, string lootTemplateId, ref Il2CppSystem.Threading.Tasks.Task<bool> __result)
        {
            try
            {
                if (BtrSummonController.IsDropMarker(lootTemplateId))
                {
                    BtrSummonController.OnDropContainerTaken(container);
                    __result = Il2CppSystem.Threading.Tasks.Task.FromResult(true);
                    return false;
                }
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("drop-container", e); }
            return true;
        }
    }
}
