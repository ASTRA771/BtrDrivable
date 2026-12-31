using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Audio.NPC.BtrDriver;
using BSG.CameraEffects;
using Audio.Vehicles;
using Audio.Vehicles.BTR;
using Comfort.Common;
using EFT;
using Diz.Resources;
using EFT.Ballistics;
using EFT.CameraControl;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.RocketLauncher.Explosion;
using EFT.Vehicle;
using EFT.Vehicle.Vehicles;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine.AI;

namespace BtrDrivable
{
    public enum BtrMode
    {
        Parked,
        Entering,
        Occupied,
        Exiting
    }

    public partial class DrivableBtr : MonoBehaviour
    {
        public DrivableBtr(IntPtr pointer) : base(pointer) { }
        private const float WheelDiameter = 57.5f;
        private const float WheelHeight = 0.65f;
        private const float WheelHeightOffset = -0.075f;
        private const float WheelHeightMax = 0.8f;
        private const float WheelHeightMin = 0.46f;
        private const float WheelSnapSpeed = 0.2f;
        private const float WheelSurfaceTimer = 0.3f;
        private const float GroundOffset = 0.02f;
        private const float HullHalfWidth = 1.46f;
        private const float HullHalfLength = 3.78f;
        private const float HullCenterZ = 0.10f;
        private const float HullCenterY = 1.93f;
        private const float HullHalfHeight = 1.32f;
        private const float HullCornerRadius = 0.50f;
        private const float HullLowerCornerRadius = 0.44f;
        private const float HullBottomY = HullCenterY - HullHalfHeight;
        private const float HullTopY = HullCenterY + HullHalfHeight - 0.40f;
        private const float HullMidTopY = 2.55f;
        private const float HullTopHalfWidth = 1.12f;
        private const float HullTopHalfLength = 3.58f;
        private const float HullTopCornerRadius = 0.32f;
        private const float TreeCapsuleRadiusScale = 0.55f;
        private const float FrontSlopeRun = 1.50f;
        private const float FrontSlopeRise = 0.90f;
        private const float HullFrontSplitY = HullBottomY + FrontSlopeRise;
        private const float FrontSlopeThickness = 0.55f;
        private const float HullCoreHalfWidth = HullHalfWidth - HullCornerRadius;
        private const float HullCoreHalfLength = HullHalfLength - HullCornerRadius;
        private const float WalkableNormalY = 0.78f;
        private const float GlancingMaxInto = 0.42f;        // sin(~25 deg): only shallow wall scrapes deflect
        private const float CrashFeedbackMinSpeed = 5.0f;   // m/s (~18 km/h)
        private const float CrashFeedbackMaxSpeed = 11.5f;  // m/s (~41 km/h)

        private float MaxVehicleHealth => (_cfg != null ? Mathf.Max(1f, _cfg.VehicleHealth.Value) : 1000f) * BtrUpgrades.ArmorHealthMul;
        private float MaxFuelLiters => (_cfg != null ? Mathf.Max(1f, _cfg.FuelCapacity.Value) : 300f) * BtrUpgrades.FuelCapacityMul;
        private const float FuelPerResourceUnit = 3f;
        private const float RefuelRateLitersPerSec = 25f;
        private const float BtrArmorClass = 5;
        private const float BtrArmorPenThreshold = BtrArmorClass * 10f; // class 5 resistance: only penetration above 50 can damage
        private const float BallisticDamageScale = 0.35f;
        private const float ExplosionDamageScale = 2.4f;
        private const float RearFireHealthThreshold = 0.3f;
        private const float RearFireFadeOutSeconds = 2.5f;
        private const float RearFireMaxScale = 2.0f;
        private const float DefaultAimZoom = 0.45f;
        private const float ScopeCameraForwardOffset = 0.8f;
        private const float ScopeCameraHeightAboveBarrel = 0.35f;
        private const float DestroyedExplosionDelay = 20f;
        private const float PostExplosionFireFadeDelay = 30f;
        private const float PostExplosionFireFadeDuration = 10f;
        private const float WreckSkinDarken = 0.45f;
        // Base-game RShG-2 rocket launcher (EFT 0.16): rocket ammo patron_725 and launcher weapon.
        private const string RocketAmmoTemplateId = "67446fdd752be02c220f27b3";
        private const string RocketLauncherTemplateId = "676bf44c5539167c3603e869";
        private const string FuelTankTemplateId = "5d1b36a186f7742523398433";
        private const string JerrycanTemplateId = "5d1b371186f774253763a656";
        private sealed class HullProbeRing
        {
            public float height;
            public Vector2[] points;
        }

        private static readonly HullProbeRing[] HullRotationProbes = BuildHullRotationProbes();

        private static HullProbeRing[] BuildHullRotationProbes()
        {
            float[] heights = { 0.85f, 1.75f, 2.65f };
            var rings = new HullProbeRing[heights.Length];
            for (int i = 0; i < heights.Length; i++)
            {
                float h = heights[i];
                bool topBand = h >= HullMidTopY;
                float halfWidth = topBand ? HullTopHalfWidth : HullHalfWidth;
                float rearZ = HullCenterZ - (topBand ? HullTopHalfLength : HullHalfLength);
                float frontZ = topBand ? HullCenterZ + HullTopHalfLength : HullFrontAtHeight(h);
                float radius = topBand ? HullTopCornerRadius : HullCornerRadius;
                rings[i] = new HullProbeRing
                {
                    height = h,
                    points = BuildRoundedPerimeter(halfWidth, frontZ, rearZ, radius)
                };
            }
            return rings;
        }

        private static float HullFrontAtHeight(float h)
        {
            float frontZ = HullCenterZ + HullHalfLength;
            if (h >= HullFrontSplitY) return frontZ;
            float t = Mathf.InverseLerp(HullBottomY, HullFrontSplitY, h);
            return frontZ - FrontSlopeRun * (1f - t);
        }

        private static Vector2[] BuildRoundedPerimeter(float halfWidth, float frontZ, float rearZ, float radius)
        {
            float cz = (frontZ + rearZ) * 0.5f;
            float halfLen = (frontZ - rearZ) * 0.5f;
            radius = Mathf.Min(radius, Mathf.Min(halfWidth, halfLen) - 0.01f);
            float cw = halfWidth - radius;
            float cl = halfLen - radius;
            float d = radius * 0.7071f;
            return new[]
            {
                new Vector2(-cw, frontZ),
                new Vector2(0f, frontZ),
                new Vector2(cw, frontZ),
                new Vector2(cw + d, cz + cl + d),
                new Vector2(halfWidth, cz + cl),
                new Vector2(halfWidth, cz),
                new Vector2(halfWidth, cz - cl),
                new Vector2(cw + d, cz - cl - d),
                new Vector2(cw, rearZ),
                new Vector2(0f, rearZ),
                new Vector2(-cw, rearZ),
                new Vector2(-cw - d, cz - cl - d),
                new Vector2(-halfWidth, cz - cl),
                new Vector2(-halfWidth, cz),
                new Vector2(-halfWidth, cz + cl),
                new Vector2(-cw - d, cz + cl + d)
            };
        }

        private const KeyCode ExitKey = KeyCode.F;

        private const float DefaultTurretElevation = 30f;
        private const float DefaultTurretDepression = 6f;

        private static readonly Vector3[] GroundPts =
        {
            new Vector3(-1.3f, 0f, 2.3f),
            new Vector3(1.3f, 0f, 2.3f),
            new Vector3(-1.3f, 0f, -2.7f),
            new Vector3(1.3f, 0f, -2.7f),
            new Vector3(0f, 0f, 0f)
        };

        private BtrConfig _cfg;
        private BTRView _view;
        private BtrSoundController _sound;
        private Transform _seatAnchor;
        private AudioSource _hornSource;
        private Light _lightL, _lightR;
        private Light _tailL, _tailR;
        private Renderer _glowHeadL, _glowHeadR, _glowTailL, _glowTailR;

        private Player _player;
        private BTRSide _side;
        private BtrMode _mode = BtrMode.Parked;

        private float _speed;
        private float _steerAngle;
        private float _yawRate;
        private float _yaw;
        private bool _lightsOn;
        private bool _soundRunning;
        private float _turretYaw, _turretPitch;
        private Vector3 _lastWheelPos;
        private float _hornCooldown;
        private float _repairHold;
        private float _repairCooldown;
        private bool _repairHolding;
        private AudioSource _repairSource;
        private static AudioClip _repairClipCache;
        private ParticleSystem[] _rearFireSystems;
        private float[] _rearFireBaseAlpha;
        private float _rearFireFadeOutStart = -1f;
        private Il2CppStructArray<ParticleSystem.Particle> _fireFadeBuf;
        private bool _extractionCountdownShown;
        private float _extractHold;
        private bool _extractHolding;
        private bool _extracting;
        private int _visionMode;

        private bool _visionSnapValid;
        private float _nvSnapIntensity, _nvSnapMaskSize, _nvSnapNoiseIntensity, _nvSnapNoiseScale;
        private Color _nvSnapColor;
        private Texture _nvSnapMask;
        private ThermalVisionComponent.SelectablePalette _tvSnapPalette;
        private float _tvSnapDepthFade, _tvSnapMainCoef, _tvSnapMinTemp, _tvSnapRampShift, _tvSnapNoiseIntensity, _tvSnapUnsharpRadius, _tvSnapUnsharpBias;
        private bool _tvSnapNoisy, _tvSnapGlitch, _tvSnapMotion, _tvSnapFps, _tvSnapPixel;
        private Texture _tvSnapMask;
        private float _tvSnapMaskSize;
        private Color _tvSnapTextureMaskColor = Color.white;
        private static Texture2D _thermalFullMask;
        private static IThermalVisionComponentTemplate _t7Template;
        private static bool _t7TemplateTried;
        private static INightVisionComponentTemplate _nvTemplate;
        private static bool _nvTemplateTried;
        private static bool _visionDiagLogged;
        private bool _preBtrNvActive, _preBtrThermalActive;

        private Ammo _ammoMg, _ammoAgs;
        private Item _itemMgWeapon, _itemAgsWeapon;
        private int _mgAmmo;
        private int _agsAmmo;
        private IBallisticsCalculator _calculator;
        private int _agsShotIndex;
        private bool _agsSelected = true;
        private float _mgTimer, _agsTimer;
        private bool _weaponsReadyLogged;

        private AudioSource _mgLoopSrc, _mgTailSrc, _agsLoopSrc, _agsTailSrc;
        private bool _mgWasFiring, _agsWasFiring;
        private Transform _agsMuzzleT;
        private const float BarrelLength = 1.9537f;
        private Renderer _muzzleGlow;
        private Light _muzzleLight;
        private float _muzzleTimer;
        private float _muzzleBaseIntensity = 2.2f;

        private sealed class TracerInstance
        {
            public Transform t;
            public Renderer r;
            public bool active;
            public Vector3 pos;
            public Vector3 vel;
            public float traveled;
            public float maxDist;
            public float length;
            public float thickness;
        }
        private sealed class GameMuzzleFlash
        {
            public Transform root;
            public Renderer renderer;
            public Material mat;
            public float shotStart;
            public float shotLength = 0.12f;
            public bool active;
            public bool fallback;
            public bool cannonFallback;
            public MeshFilter meshFilter;
            public float scale = 1f;
        }
        private GameMuzzleFlash _mgGameFlash, _agsGameFlash;
        private static AssetBundle _gameMfTemplateBundle, _gameMfMatBundle;
        private static Material _gameMfBaseMat;
        private static MuzzleJet _gameMfJetTemplate;
        private static bool _gameMfTried;
        private static AnimationCurve _mfMoveCurve, _mfJetLightCurve;
        private static readonly int _shotValsProp = Shader.PropertyToID("_ShotVals");
        private static Mesh _fallbackFlashMesh;
        private static Mesh[] _fallbackFlashMeshes;
        private static Texture2D _fallbackFlashTex;
        private static Texture2D _fallbackCannonTex;
        private static Mesh _fallbackCannonMesh;
        private static Shader _fallbackFlashShader;
        private readonly List<TracerInstance> _mgTracers = new List<TracerInstance>();
        private readonly List<TracerInstance> _agsTracers = new List<TracerInstance>();
        private Transform _tracerRoot;
        private readonly Il2CppStructArray<RaycastHit> _tracerHitBuf = new Il2CppStructArray<RaycastHit>(16);

        private float _camYaw;
        private float _camPitch;
        private bool _aiming;
        private bool _scopeViewActive;
        private bool _scopeFadeIn;
        private float _scopeFade;
        private Vector3 _camPos;
        private bool _camPosInit;
        private float _zoom;
        private float _baseFov;
        private float _currentFov;
        private float _nativeFov;
        private static Camera.CameraCallback _preCullCallback;
        private static bool _preCullHookReady;
        private static bool _cameraHookDiagLogged;
        private static bool _lateHookDiagLogged;
        private static bool _renderStackHookDiagLogged;
        private static int _lastChaseFrame = -1;
        private bool _chaseCacheValid;
        private Vector3 _chaseCachePos;
        private Quaternion _chaseCacheRot;
        private Transform _chaseCacheCam;
        private Transform _fovCamTrans;
        private Camera _fovCamComp;
        private long _perfT0;
        private double _perfMsSum;
        private double _perfMsMax;
        private int _perfFrames;
        private float _perfLogAt;

        private bool _useLookFallback;
        private bool _mouseAxisBroken;
        private float _mouseAxisZeroTimer;
        private float _lookYawPrev, _lookPitchPrev;
        private bool _lookPrevInit;

        private float _suspVelY;
        private bool _suspPhysicsInit;
        private readonly float[] _suspCornerH = new float[4];
        private readonly float[] _suspRawH = new float[4];
        private readonly bool[] _suspCornerValid = new bool[4];
        private float _suspPitch, _suspRoll, _suspPitchVel, _suspRollVel;
        private float _impactShake;
        private float _lastImpactTime = -10f;
        private bool _airborne;
        private AudioSource _crashSource;
        private AudioClip[] _crashClips;
        private bool _crashSoundLogged;
        private float _health = 1000f;
        private float _fuel = 300f;
        private bool _destroyed;
        private bool _refuelActive;
        private bool _fuelEmptyLogged;
        private Transform _rearFireRoot;
        private Light _rearFireLight;
        private AudioSource _burnSource;
        private bool _rearFireActive;
        private float _lastExplosionDamageTime = -10f;
        private static RocketSettings _rocketExplosionPrefabSettings;
        private static AssetBundle _rocketExplosionBundle;
        private static bool _rocketExplosionSettingsTried;
        private static Texture2D _fireballTexCache, _fireSmokeTexCache;
        private static AudioClip _burningLoopClipCache;
        private Item _rocketExplosionAmmoItem;
        private Item _rocketExplosionWeaponItem;
        private ExplosionModel _activeRocketExplosion;
        private RocketSoundPlayer _activeRocketSound;
        private float _destroyedAtTime = -1f;
        private bool _destroyedExplosionTriggered;
        private float _destroyedExplosionAtTime = -1f;
        private bool _rearFireFadeLogged;
        private bool _wreckSkinApplied;
        private readonly List<Material> _wreckClonedMaterials = new List<Material>();
        private readonly List<Texture2D> _wreckClonedTextures = new List<Texture2D>();

        private sealed class PitCompanionState
        {
            public object Follower;
            public BotOwner Bot;
            public Player Player;
            public bool Boarded;
            public bool Entering;
            public bool Exiting;
            public bool CancelEnter;
            public Coroutine Routine;
            public int Slot = -1;
            public int ApproachIndex;
            public float NextOrderAt;
            public float StartedAt;
            public Vector3 LastTarget;
            public Transform SeatAnchor;
            public IHealthController ProtectedHc;
            public float SavedDamageCoeff;
            public bool HasProtection;
            public readonly List<Renderer> HiddenRenderers = new List<Renderer>();
            public readonly List<Collider> DisabledColliders = new List<Collider>();
        }

        private static readonly Vector3[] CompanionSeatLocal =
        {
            new Vector3(-0.55f, 1.65f, -0.25f), new Vector3(0.55f, 1.65f, -0.25f),
            new Vector3(-0.55f, 1.65f, -1.15f), new Vector3(0.55f, 1.65f, -1.15f),
            new Vector3(-0.55f, 1.65f, -2.05f), new Vector3(0.55f, 1.65f, -2.05f),
            new Vector3(0f, 1.65f, -2.75f), new Vector3(0f, 1.65f, -1.65f)
        };
        private const float CompanionBoardDistance = 4.0f;
        private readonly List<PitCompanionState> _pitCompanions = new List<PitCompanionState>();
        private readonly Il2CppSystem.Collections.Generic.List<Renderer> _companionRendererBuf = new Il2CppSystem.Collections.Generic.List<Renderer>();
        private Transform _companionSeatRoot;
        private Transform[] _companionSeats;
        private float _nextPitScanAt;
        private bool _pitDoorOpened;
        private int _pitApproachCounter;
        private int _pitExitingCount;
        private bool _pitExitInProgress;

        private bool _hardcoreLast = true;
        private float _maxHealthLast = 1000f;
        private float _maxFuelLast = 300f;
        private int _agsMaxLast = 50;
        private int _mgMaxLast = 500;
        private IObserverToPlayerBridge _runOverBridge;
        private readonly float[] _hsBuf = new float[8];
        private readonly Vector3[] _nsBuf = new Vector3[8];
        private readonly float[] _hsSort = new float[8];

        private int _wheelCount;
        private float _wheelMountY = WheelHeight;
        private readonly Vector3[] _wheelLocal = new Vector3[8];
        private readonly float[] _wheelRadius = new float[8];
        private readonly bool[] _wheelHit = new bool[8];
        private readonly float[] _wheelGroundY = new float[8];
        private readonly float[] _wheelCompPrev = new float[8];
        private readonly bool[] _wheelHadContact = new bool[8];
        private readonly bool[] _suspensionWheel = new bool[8];
        private int _suspensionWheelCount = 8;
        private readonly Il2CppStructArray<RaycastHit> _rayBuf = new Il2CppStructArray<RaycastHit>(32);
        private readonly Il2CppStructArray<RaycastHit> _boxHitBuf = new Il2CppStructArray<RaycastHit>(32);
        private readonly Il2CppReferenceArray<Collider> _treeOverlapBuf = new Il2CppReferenceArray<Collider>(128);
        private int _hullMask;
        private struct TreeCapInfo { public Vector3 center; public float radius; public float minY; public float maxY; }
        private readonly List<TreeCapInfo> _treeCaps = new List<TreeCapInfo>();
        private int _treeCacheFrame = -1;
        private Vector3 _treeCacheRoot;
        private float _nextRestTerrainAt;
        private readonly float[] _wheelRimBonus = new float[8];
        // Tank-track style ground contact: two continuous strips (left / right). Each strip is sampled
        // along its length and yields one support contact for its front half and one for its rear half.
        private const int TrackSideSamples = 6;
        private readonly float[] _trackSideX = new float[2];
        private readonly float[] _trackMinZ = new float[2];
        private readonly float[] _trackMaxZ = new float[2];
        private readonly Vector3[] _trackLocal = new Vector3[4];
        private readonly bool[] _trackHit = new bool[4];
        private readonly float[] _trackGroundY = new float[4];
        private readonly float[] _trackCompPrev = new float[4];
        private readonly bool[] _trackHadContact = new bool[4];
        private bool _trackInit;
        private int _nearCacheFrame = -1;
        private bool _nearCacheAny;
        private long _perfDrvTicks;
        private long _perfTerrTicks;
        private long _perfBlockTicks;
        private long _perfCamTicks;
        internal bool IsPreloaded;
        private bool _deferredInitDone;
        internal bool DeferredInitDone => _deferredInitDone;


        private IHealthController _protectedHc;
        private float _savedDamageCoeff;
        private bool _protected;
        private readonly List<Renderer> _hiddenRenderers = new List<Renderer>();
        private readonly Il2CppSystem.Collections.Generic.List<Renderer> _rendererScanBuf = new Il2CppSystem.Collections.Generic.List<Renderer>();
        private readonly List<Collider> _disabledHitColliders = new List<Collider>();
        private float _hideScanTimer;

        private Vector3 _seatOffset;

        private Vector3 _exitAnchor;
        private bool _exitAnchorValid;

        private float _dbgNextTime;

        private readonly HashSet<string> _loggedOnce = new HashSet<string>();

        public BtrMode Mode => _mode;
        public bool IsParked => _mode == BtrMode.Parked;
        public bool IsOccupied => _mode == BtrMode.Occupied;
        public bool IsDestroyed => _destroyed;
        public bool IsHardcore => _cfg == null || _cfg.HardcoreMode.Value;
        public Player Occupant => _player;
        internal bool IsScopeThermalActive => _scopeViewActive && _visionMode == 2;

        internal BTRSide CurrentSide => _side;

        private float MaxSpeedMps => _cfg.MaxSpeedKmh.Value / 3.6f * BtrUpgrades.EngineSpeedMul;

        private static bool IsUiCursorActive => Cursor.visible && Cursor.lockState != CursorLockMode.Locked;

        internal bool OwnsSide(BTRSide side)
        {
            if (side == null || _view == null) return false;
            if (side.BtrView == _view) return true;
            return side.GetComponentInParent<BTRView>() == _view;
        }

        internal void Setup(BTRView btrView, BtrConfig cfg)
        {
            _view = btrView;
            _cfg = cfg;
            _health = MaxVehicleHealth;
            _fuel = MaxFuelLiters;
            _destroyed = false;
            _destroyedAtTime = -1f;
            _destroyedExplosionTriggered = false;
            _destroyedExplosionAtTime = -1f;
            _rearFireFadeLogged = false;
            _refuelActive = false;
            _fuelEmptyLogged = false;
            _mgAmmo = Mathf.Max(0, cfg.MgAmmoLimit.Value);
            _agsAmmo = Mathf.Max(0, cfg.AgsAmmoLimit.Value);
            _hardcoreLast = cfg.HardcoreMode.Value;
            _maxHealthLast = MaxVehicleHealth;
            _maxFuelLast = MaxFuelLiters;
            _agsMaxLast = Mathf.Max(0, cfg.AgsAmmoLimit.Value);
            _mgMaxLast = Mathf.Max(0, cfg.MgAmmoLimit.Value);
            _runOverBridge = null;

            _view.enabled = false;

            try
            {
                if (_view._btrSides != null)
                {
                    foreach (var s in _view._btrSides)
                        if (s != null) s.Init(_view);
                }
            }
            catch (Exception e) { Log("sides init: " + e.Message); }

            try
            {
                var exhaust = GetComponentInChildren<BTRExhaustSmokeController>(true);
                if (exhaust != null) exhaust.enabled = false;
            }
            catch (Exception e) { Log("exhaust disable: " + e.Message); }

            try
            {
                foreach (var crb in GetComponentsInChildren<Rigidbody>(true))
                {
                    if (crb == null) continue;
                    crb.isKinematic = true;
                    crb.useGravity = false;
                }
                try
                {
                    foreach (var beh in GetComponentsInChildren<Behaviour>(true))
                    {
                        if (beh == null) continue;
                        string tn = beh.GetType().Name;
                        if (tn == "WheelCollider" || tn == "ArticulationBody") beh.enabled = false;
                    }
                }
                catch { }
                if (_view.suspension != null)
                {
                    _view.suspension.SuspensionOff();
                    foreach (var sp in _view.suspension.GetComponentsInChildren<VehicleSuspensionSpring>(true))
                    {
                        sp.enabled = false;
                        sp.gameObject.SetActive(false);
                    }
                }
                if (_view.PhysicsRoot != null)
                {
                    var prb = _view.PhysicsRoot.GetComponent<Rigidbody>();
                    if (prb != null) { prb.isKinematic = true; prb.useGravity = false; }
                }
            }
            catch (Exception e) { Log("physics neutralise: " + e.Message); }

            foreach (var w in AllWheels())
            {
                if (w == null) continue;
                w.SetWheelSettings(WheelDiameter, WheelHeight, WheelHeightOffset, WheelHeightMax, WheelHeightMin,
                    WheelSnapSpeed, WheelSurfaceTimer);
            }

            try
            {
                foreach (var t in GetComponentsInChildren<Transform>(true)) t.tag = "Vehicle";
            }
            catch { }

            _seatOffset = new Vector3(cfg.SeatOffsetX.Value, cfg.SeatOffsetY.Value, cfg.SeatOffsetZ.Value);
            var anchorGo = new GameObject("BtrDrivable_SeatAnchor");
            _seatAnchor = anchorGo.transform;
            _seatAnchor.SetParent(_view.PhysicsRoot != null ? _view.PhysicsRoot : transform, false);
            _seatAnchor.localPosition = _seatOffset;
            _seatAnchor.localRotation = Quaternion.identity;

            _sound = _view._soundController;
            if (_sound != null)
            {
                try
                {
                    _sound.Initialize(_view, _view._goInDurationMs, _view._goOutDurationMs);
                    ApplyEngineVolume();
                    UnsubscribeGlobalBtrEvents();
                }
                catch (Exception e) { Log("sound init failed: " + e); }
                SilenceDriverVoice();
                StartEngineSound(_sound, _view);
                _soundRunning = true;
            }
            else Log("BTRView._soundController is null");

            _view.MoveSpeed = MaxSpeedMps;
            _view.CurrentSpeed = 0f;
            _view.enableSyncPosition = false;
            _view.VehicleMoveDirection = EVehicleMoveDirection.Forward;
            _view.TargetRotation = transform.rotation;

            _view.BtrState = EBtrState.Stop;

            CreateLights();
            if (IsGameNight()) SetLightsEnabled(true);
            CreateHorn();
            CreateWeaponEffects();

            _yaw = transform.eulerAngles.y;
            _yawRate = 0f;
            _lastWheelPos = transform.position;
            _suspPhysicsInit = false;
            _airborne = false;
            _suspVelY = 0f;
            _suspPitch = 0f;
            _suspRoll = 0f;
            _suspPitchVel = 0f;
            _suspRollVel = 0f;
            _impactShake = 0f;
            _camPitch = cfg.CameraPitch.Value;
            _aiming = false;
            _scopeViewActive = false;
            _scopeFadeIn = false;
            _scopeFade = 0f;
            _zoom = DefaultAimZoom;
            _agsShotIndex = 0;
            _agsSelected = true;

            BuildWheelAnchors();
            SnapChassisToGround();

            // Heavy asset loads (tracer pool, embedded textures, audio clips, rocket explosion bundle)
            // are spread over several frames so the spawn / landing frame does not hitch.
            try { StartCoroutine(DeferredSpawnInitRoutine()); } catch { PreloadDamageAssets(); }
            Log($"setup done: wheels={AllWheels().Count} anchors={_wheelCount} mountY={_wheelMountY:0.###} seat=({_seatOffset.x:0.##},{_seatOffset.y:0.##},{_seatOffset.z:0.##})");
        }

        private IEnumerator DeferredSpawnInitRoutine()
        {
            yield return null;
            try { if (_mgTracers.Count == 0 && _agsTracers.Count == 0) CreateTracers(); } catch { }
            yield return null;
            try { if (_fireballTexCache == null) _fireballTexCache = LoadEmbeddedTexture("fireball.png"); } catch { }
            yield return null;
            try { if (_fireSmokeTexCache == null) _fireSmokeTexCache = LoadEmbeddedTexture("fire_smoke.png"); } catch { }
            yield return null;
            try { if (_burningLoopClipCache == null) _burningLoopClipCache = LoadOriginalClip("burning_loop.wav"); } catch { }
            yield return null;
            try { if (_repairClipCache == null) _repairClipCache = LoadOriginalClip("repair_loop.wav"); } catch { }
            yield return null;
            try { EnsureRocketExplosionSettings(); } catch { }
            yield return null;
            try { EnsureWeapons(); } catch { }
            _deferredInitDone = true;
        }

        internal void MarkPreloaded() { IsPreloaded = true; }

        // Reuse the vehicle that was preloaded at raid start: move it to the drop position, reset motion state
        // and activate it. Avoids the Instantiate + Setup hitch on the landing frame.
        internal bool RedeployAt(Vector3 pos, float yawDegrees)
        {
            try
            {
                IsPreloaded = false;
                gameObject.SetActive(true);
                transform.position = pos;
                transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
                _mode = BtrMode.Parked;
                _yaw = yawDegrees;
                _yawRate = 0f;
                _speed = 0f;
                _steerAngle = 0f;
                _suspVelY = 0f; _suspPitchVel = 0f; _suspRollVel = 0f;
                _suspPitch = 0f; _suspRoll = 0f;
                _suspPhysicsInit = false;
                _airborne = false;
                _impactShake = 0f;
                _lastWheelPos = transform.position;
                _camYaw = yawDegrees;
                _camPitch = _cfg != null ? _cfg.CameraPitch.Value : 8f;
                _camPosInit = false;
                _aiming = false;
                _scopeViewActive = false;
                _scopeFade = 0f;
                _zoom = DefaultAimZoom;
                _destroyed = false;
                _destroyedAtTime = -1f;
                _destroyedExplosionTriggered = false;
                _destroyedExplosionAtTime = -1f;
                _health = MaxVehicleHealth;
                _fuel = MaxFuelLiters;
                _mgAmmo = Mathf.Max(0, _cfg != null ? _cfg.MgAmmoLimit.Value : 500);
                _agsAmmo = Mathf.Max(0, _cfg != null ? _cfg.AgsAmmoLimit.Value : 50);
                _soundRunning = false;
                for (int i = 0; i < 4; i++) { _trackHadContact[i] = false; _trackHit[i] = false; _trackCompPrev[i] = 0f; }
                for (int i = 0; i < 8; i++) { _wheelHadContact[i] = false; _wheelCompPrev[i] = 0f; }
                if (_view != null) _view.BtrState = EBtrState.Stop;
                SnapChassisToGround();
                return true;
            }
            catch (Exception e) { LogOnce("redeploy", e); return false; }
        }

        private void PreloadDamageAssets()
        {
            // Decode the burn textures / clip and load the rocket explosion settings up-front so the
            // first burning frame / destruction explosion does not stall on file loads.
            try { if (_fireballTexCache == null) _fireballTexCache = LoadEmbeddedTexture("fireball.png"); } catch { }
            try { if (_fireSmokeTexCache == null) _fireSmokeTexCache = LoadEmbeddedTexture("fire_smoke.png"); } catch { }
            try { if (_burningLoopClipCache == null) _burningLoopClipCache = LoadOriginalClip("burning_loop.wav"); } catch { }
            try { if (_repairClipCache == null) _repairClipCache = LoadOriginalClip("repair_loop.wav"); } catch { }
            try { EnsureRocketExplosionSettings(); } catch { }
        }

        private void SilenceDriverVoice()
        {
            SilenceSoundPhrases(_sound);
        }

        internal static void SilenceSoundPhrases(BtrSoundController sound)
        {
            try
            {
                if (sound == null) return;
                var old = sound._phraseController;
                sound._phraseController = NoopPhraseController.Instance;
                try { old?.Dispose(); } catch { }
            }
            catch { }
        }

        internal static void StartEngineSound(BtrSoundController sound, BTRView view)
        {
            if (sound == null) return;
            try
            {
                sound.enabled = true;
                if (sound._indoorSoundContext != null) sound._indoorSoundContext.enabled = true;
                if (sound._outdoorSoundContext != null) sound._outdoorSoundContext.enabled = true;
            }
            catch { }
            try { sound.TransitToEnvironment(EnvironmentType.Outdoor, true); } catch { }
            try
            {
                if (sound._indoorSoundContext != null) sound._indoorSoundContext.RunState(EVehicleMovementStatus.Running);
                if (sound._outdoorSoundContext != null) sound._outdoorSoundContext.RunState(EVehicleMovementStatus.Running);
            }
            catch { }
            ForcePlayEngineLoops(sound._indoorSoundContext);
            ForcePlayEngineLoops(sound._outdoorSoundContext);
        }

        private static void ForcePlayEngineLoops(VehicleMovementSoundContext ctx)
        {
            if (ctx == null) return;
            try
            {
                AutoPlayLoop(ctx._lowEngineRpmLoopSource);
                AutoPlayLoop(ctx._highEngineRpmLoopSource);
                AutoPlayLoop(ctx._lowSpeedMovementLoopSource);
                AutoPlayLoop(ctx._highSpeedMovementLoopSource);
            }
            catch { }
        }

        private static void AutoPlayLoop(AudioSource src)
        {
            try { if (src != null && src.clip != null && !src.isPlaying) src.Play(); } catch { }
        }

        private sealed class NoopPhraseController : IPhraseController
        {
            internal static readonly NoopPhraseController Instance = new NoopPhraseController();
            public void ManualUpdate(float dt = 0f) { }
            public void Dispose() { }
        }

        private List<VehicleWheelsBase> AllWheels()
        {
            var list = new List<VehicleWheelsBase>(8);
            if (_view == null) return list;
            if (_view.leftWheel1 != null) list.Add(_view.leftWheel1);
            if (_view.leftWheel2 != null) list.Add(_view.leftWheel2);
            if (_view.leftWheel3 != null) list.Add(_view.leftWheel3);
            if (_view.leftWheel4 != null) list.Add(_view.leftWheel4);
            if (_view.rightWheel1 != null) list.Add(_view.rightWheel1);
            if (_view.rightWheel2 != null) list.Add(_view.rightWheel2);
            if (_view.rightWheel3 != null) list.Add(_view.rightWheel3);
            if (_view.rightWheel4 != null) list.Add(_view.rightWheel4);
            return list;
        }

        private void ApplyEngineVolume()
        {
            if (_sound == null || _cfg == null) return;
            float v = Mathf.Clamp01(_cfg.EngineVolume.Value);
            bool hardcore = IsHardcore;
            if (_destroyed || (hardcore && _fuel <= 0.001f)) v = 0f;
            else if (hardcore && _health < MaxVehicleHealth * 0.3f) v *= 0.85f;
            if (_sound._indoorSoundContext != null) _sound._indoorSoundContext.OverallVolume = v;
            if (_sound._outdoorSoundContext != null) _sound._outdoorSoundContext.OverallVolume = v;
        }

        private void Update()
        {
            if (_view == null || _cfg == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (dt > 0.05f) dt = 0.05f;
            _perfT0 = System.Diagnostics.Stopwatch.GetTimestamp();

            CheckPlayerState();
            if (_hornCooldown > 0f) _hornCooldown -= dt;

            if (_muzzleTimer > 0f)
            {
                _muzzleTimer -= dt;
                if (_muzzleTimer <= 0f) SetMuzzleFlashActive(false);
            }
            UpdateGameMuzzleFlashes();


            if (_player != null && (_mode == BtrMode.Entering || _mode == BtrMode.Exiting) && _side != null &&
                _side._startPoint != null && (_player.BtrState == EPlayerBtrState.GoIn || _player.BtrState == EPlayerBtrState.GoOut))
            {
                Vector3 anchor = _exitAnchorValid ? _exitAnchor : _side._startPoint.position;
                _player.Teleport(anchor);
                if (_player.BtrState == EPlayerBtrState.GoOut && !IsNativeExitLook())
                    ApplyLevelExitLook(_player, _side);
                else if (_side._goInPoint != null)
                    ApplyBtrLook(_player, _side._goInPoint.position, _side._startPoint.position);
            }

            bool occupied = _mode == BtrMode.Occupied;
            float throttle = 0f, steer = 0f;
            bool handbrake = false;

            if (occupied)
            {
                if (Input.GetKey(KeyCode.W)) throttle += 1f;
                if (Input.GetKey(KeyCode.S)) throttle -= 1f;
                if (Input.GetKey(KeyCode.D)) steer += 1f;
                if (Input.GetKey(KeyCode.A)) steer -= 1f;
                handbrake = Input.GetKey(_cfg.HandbrakeKey.Value);

                UpdateDriverExtras(dt);
                UpdateMouseControl(dt);
                UpdateWeapons(dt);
                UpdateSeatTuning();
                SyncPlayerOrientationToCamera(_player);

                if (_mode == BtrMode.Occupied && Input.GetKeyDown(ExitKey))
                {
                    Log("exit key pressed");
                    BeginExit();
                    occupied = false;
                }

                if (_mode == BtrMode.Occupied)
                {
                    _hideScanTimer -= dt;
                    if (_hideScanTimer <= 0f)
                    {
                        _hideScanTimer = 0.5f;
                        HidePlayerBody(_player);
                        DisablePlayerHitColliders(_player);
                    }
                }

                if (_cfg.VerboseLog.Value && Time.time >= _dbgNextTime)
                {
                    _dbgNextTime = Time.time + 1f;
                    LogTurretDebug();
                }
            }

            UpdateScopeTransition(dt);
            bool parkedRest = !occupied && _mode == BtrMode.Parked && Mathf.Abs(_speed) < 0.01f && _suspPhysicsInit;
            if (!parkedRest || Time.time >= _nextRestTerrainAt)
            {
                if (parkedRest) _nextRestTerrainAt = Time.time + 0.1f;
                long drvT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                UpdateDriving(dt, throttle, steer, handbrake, occupied);
                _perfDrvTicks += System.Diagnostics.Stopwatch.GetTimestamp() - drvT0;
            }
            UpdateVehicleSystems(dt, occupied, throttle);
            UpdateWheels();
            UpdatePitCompanions(dt);
            UpdatePedestrianHits();
            UpdateTracers(dt);
            UpdateAudioState(throttle, occupied);
            if (occupied)
            {
                long camT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                ApplyChaseCameraHook("update");
                _perfCamTicks += System.Diagnostics.Stopwatch.GetTimestamp() - camT0;
            }
            if (occupied && _scopeViewActive && _visionMode == 2) KeepThermalFullscreen();
            if (_perfT0 != 0L)
            {
                double perfElapsed = (System.Diagnostics.Stopwatch.GetTimestamp() - _perfT0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                _perfT0 = 0L;
                _perfMsSum += perfElapsed;
                if (perfElapsed > _perfMsMax) _perfMsMax = perfElapsed;
                _perfFrames++;
                if (Time.unscaledTime >= _perfLogAt)
                {
                    _perfLogAt = Time.unscaledTime + 10f;
                    if (_perfFrames > 0)
                    {
                        Log($"perf: Update avg={(_perfMsSum / _perfFrames):0.00}ms max={_perfMsMax:0.00}ms over {_perfFrames} frames (occupied={occupied}, speed={_speed:0.0}, parkedRest={parkedRest}) | drv={(_perfDrvTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _perfFrames):0.00} terr={(_perfTerrTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _perfFrames):0.00} block={(_perfBlockTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _perfFrames):0.00} cam={(_perfCamTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _perfFrames):0.00}ms");
                        _perfMsSum = 0.0; _perfMsMax = 0.0; _perfFrames = 0;
                        _perfDrvTicks = 0L; _perfTerrTicks = 0L; _perfBlockTicks = 0L; _perfCamTicks = 0L;
                    }
                }
            }
        }

        private static EmptyEffectController GetEmptyEffects(ICameraManager cm)
        {
            try
            {
                var fx = cm != null ? cm.EffectsController : null;
                return fx != null ? ((Il2CppObjectBase)fx).TryCast<EmptyEffectController>() : null;
            }
            catch { return null; }
        }

        private static INightVision GetNightVision(ICameraManager cm)
        {
            try
            {
                var fx = cm != null ? cm.EffectsController : null;
                var ee = GetEmptyEffects(cm);
                if (ee != null && ee._nightVisionController != null) return ee._nightVisionController;
                return fx != null ? fx.NightVision : null;
            }
            catch { return null; }
        }

        private static IThermalVision GetThermalVision(ICameraManager cm)
        {
            try
            {
                var fx = cm != null ? cm.EffectsController : null;
                var ee = GetEmptyEffects(cm);
                if (ee != null && ee._thermalVisionController != null) return ee._thermalVisionController;
                return fx != null ? fx.ThermalVision : null;
            }
            catch { return null; }
        }

        private static INightVisionComponentTemplate GetNightVisionTemplate()
        {
            if (_nvTemplate != null) return _nvTemplate;
            if (_nvTemplateTried) return _nvTemplate;
            _nvTemplateTried = true;
            try
            {
                var factory = Singleton<ItemFactory>.Instance;
                if (factory == null) return null;
                var item = factory.CreateItem(MongoID.Generate(), "5c0558060db834001b735271", null);
                var comp = item != null ? item.GetItemComponent<NightVisionComponent>() : null;
                if (comp != null) _nvTemplate = comp.Template;
            }
            catch { }
            return _nvTemplate;
        }
        private static Texture2D GetThermalFullMask()
        {
            if (_thermalFullMask == null)
            {
                var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false, false);
                tex.SetPixel(0, 0, Color.white);
                tex.Apply(false, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.name = "BtrThermalFullMask";
                _thermalFullMask = tex;
            }
            return _thermalFullMask;
        }

        private static NightVisionController AsNightController(INightVision nv)
        {
            try { return nv != null ? ((Il2CppObjectBase)nv).TryCast<NightVisionController>() : null; }
            catch { return null; }
        }

        private static ThermalVisionController AsThermalController(IThermalVision tv)
        {
            try { return tv != null ? ((Il2CppObjectBase)tv).TryCast<ThermalVisionController>() : null; }
            catch { return null; }
        }

        private static void SetNightImmediate(INightVision nv, bool on)
        {
            if (nv == null) return;
            try
            {
                var c = AsNightController(nv);
                if (c != null) { c.StartSwitch(on); c.FastForwardSwitch(); return; }
            }
            catch { }
            try { nv.StartSwitch(on); nv.FastForwardSwitch(); } catch { }
        }

        private static void SetThermalImmediate(IThermalVision tv, bool on)
        {
            if (tv == null) return;
            try
            {
                var c = AsThermalController(tv);
                if (c != null) { c.StartSwitch(on); c.FastForwardSwitch(); return; }
            }
            catch { }
            try { tv.StartSwitch(on); tv.FastForwardSwitch(); } catch { }
        }

        private static void ForceThermalFullMask(IThermalVision tv)
        {
            try
            {
                var c = AsThermalController(tv);
                var mask = c != null ? c._textureMaskEffect : null;
                if (mask == null) return;
                // TextureMask is the dark scope-mask overlay. Disabling it leaves the thermal image untouched
                // while removing the circular cutout; replacing its texture with white blacks the whole screen.
                try { if (mask.IsEnabled) mask.IsEnabled = false; } catch { }
            }
            catch { }
        }
        private void KeepThermalFullscreen()
        {
            try
            {
                var cm = CameraManager.Instance;
                var tv = GetThermalVision(cm);
                if (tv != null) ForceThermalFullMask(tv);
            }
            catch { }
        }

        private void LateUpdate()
        {
            if (_mode == BtrMode.Occupied && _scopeViewActive && _visionMode == 2) KeepThermalFullscreen();
            if (_player == null)
            {
                if (_mode == BtrMode.Occupied) ApplyChaseCameraHook("own-late");
                return;
            }
            if (_mode == BtrMode.Occupied && _player.BtrState == EPlayerBtrState.Inside && _seatAnchor != null)
            {
                var t = _player.Transform.Original;
                if (t.parent != _seatAnchor)
                {
                    t.parent = _seatAnchor;
                    t.localPosition = Vector3.zero;
                    t.localRotation = Quaternion.identity;
                }
                _player.Teleport(_seatAnchor.position);
                SyncPlayerOrientationToCamera(_player);
            }
            // Keep the camera sync AFTER seating/orientation so Player.CameraPosition matches the chase view
            // for systems that read it in their own LateUpdate (e.g. 3D sound indicators).
            if (_mode == BtrMode.Occupied) ApplyChaseCameraHook("own-late");
        }

        private void SyncPlayerOrientationToCamera(Player p)
        {
            if (p == null) return;
            try
            {
                float yaw = _camYaw;
                float pitch = Mathf.Clamp(_camPitch, -80f, 80f);
                var mc = p.MovementContext;
                if (mc != null) mc.Rotation = new Vector2(yaw, pitch);
                var t = p.Transform.Original;
                if (t != null) t.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }
            catch (Exception e) { LogOnce("sync-orientation", e); }
        }

        private void OnDestroy()
        {
            try { if (_tracerRoot != null) Destroy(_tracerRoot.gameObject); } catch { }
            try { if (_repairSource != null) _repairSource.Stop(); } catch { }
            try { ClearWreckClonedMaterials(); } catch { }
            try { if (_activeRocketSound != null) _activeRocketSound.Release(); } catch { }
            try { if (_activeRocketExplosion != null) _activeRocketExplosion.Dispose(); } catch { }
            _activeRocketSound = null;
            _activeRocketExplosion = null;
            if (_player != null) { try { HandleRaidEnd(); } catch { } }
        }

        private void UpdateDriving(float dt, float throttle, float steerIn, bool handbrake, bool occupied)
        {
            bool engineDead = _destroyed || _fuel <= 0.001f;
            float maxF = MaxSpeedMps;
            float maxR = _cfg.ReverseSpeedKmh.Value / 3.6f * BtrUpgrades.EngineSpeedMul;
            float accel = _cfg.Acceleration.Value;
            float brake = _cfg.BrakeDeceleration.Value;

            float cur = _speed;
            Vector3 fwd = transform.forward;
            float slopeA = -9.81f * fwd.y * _cfg.SlopeFactor.Value;
            if (_impactShake > 0f)
            {
                _impactShake *= Mathf.Exp(-7f * dt);
                if (_impactShake < 0.002f) _impactShake = 0f;
            }

            if (_airborne)
            {
                cur = Mathf.Clamp(cur, -maxR, maxF);
            }
            else if (occupied && !engineDead && !handbrake && Mathf.Abs(throttle) > 0.01f)
            {
                if (throttle > 0f)
                {
                    if (cur < -0.3f) cur += brake * dt;
                    else cur += accel * throttle * Mathf.Clamp01(1f - cur / maxF) * dt;
                }
                else
                {
                    if (cur > 0.3f) cur -= brake * dt;
                    else cur -= accel * 0.7f * (-throttle) * Mathf.Clamp01(1f - (-cur) / maxR) * dt;
                }
                cur += slopeA * dt * 0.85f;
            }
            else
            {
                float decel = _cfg.Drag.Value + _cfg.SpeedDrag.Value * cur * cur;
                if (handbrake || !occupied || engineDead) decel += brake * 1.5f;
                if (Mathf.Abs(cur) > 0.05f)
                {
                    cur = Mathf.MoveTowards(cur, 0f, decel * dt);
                    if (occupied && !engineDead && !handbrake) cur += slopeA * dt * 0.5f;
                }
                else
                {
                    cur = 0f;
                }
            }

            cur = Mathf.Clamp(cur, -maxR, maxF);
            _speed = cur;
            _view.CurrentSpeed = Mathf.Abs(cur);

            float speedFactor = Mathf.Clamp01(Mathf.Abs(cur) / Mathf.Max(1f, maxF));
            float maxAngle = Mathf.Lerp(_cfg.SteeringLow.Value, _cfg.SteeringHigh.Value, speedFactor) * BtrUpgrades.SteeringMul;
            _steerAngle = Mathf.MoveTowards(_steerAngle, steerIn * maxAngle, _cfg.SteeringSpeed.Value * BtrUpgrades.SteeringMul * dt);
            float desiredYawRate = 0f;
            if (!_airborne && Mathf.Abs(cur) > 0.05f)
                desiredYawRate = (cur / Mathf.Max(0.5f, _cfg.WheelBase.Value)) * Mathf.Tan(_steerAngle * Mathf.Deg2Rad) * Mathf.Rad2Deg;

            float steerInertia = Mathf.Max(0f, _cfg.SteeringInertia.Value);
            if (steerInertia <= 0.001f) _yawRate = desiredYawRate;
            else _yawRate = Mathf.Lerp(_yawRate, desiredYawRate, 1f - Mathf.Exp(-dt / steerInertia));
            float deltaYaw = _yawRate * dt;
            if (Mathf.Abs(deltaYaw) > 0.03f)
            {
                long rotT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                bool rotBlocked = RotationBlocked(deltaYaw);
                _perfBlockTicks += System.Diagnostics.Stopwatch.GetTimestamp() - rotT0;
                if (rotBlocked) { deltaYaw = 0f; _yawRate = 0f; }
            }
            _yaw += deltaYaw;
            if (_yaw > 360f) _yaw -= 360f;
            else if (_yaw < -360f) _yaw += 360f;

            Quaternion yawRot = Quaternion.Euler(0f, _yaw, 0f);
            Vector3 flatFwd = yawRot * Vector3.forward;
            Vector3 pos = transform.position;
            float step = cur * dt;

            if (Mathf.Abs(step) > 1e-6f)
            {
                Vector3 dir = step > 0f ? flatFwd : -flatFwd;
                float dist = Mathf.Abs(step);
                Quaternion bodyRot = yawRot * Quaternion.Euler(_suspPitch, 0f, _suspRoll);
                long moveT0 = System.Diagnostics.Stopwatch.GetTimestamp();
                bool blocked = !TryMoveOrSlide(ref pos, flatFwd, step, bodyRot, out float slideScale);
                _perfBlockTicks += System.Diagnostics.Stopwatch.GetTimestamp() - moveT0;
                if (!blocked && slideScale < 0.999f)
                {
                    _speed *= slideScale;
                    _view.CurrentSpeed = _speed;
                }
                if (blocked)
                {
                    float impact = Mathf.Abs(cur);
                    _speed = 0f;
                    _view.CurrentSpeed = 0f;
                    float now = Time.time;
                    if (impact > CrashFeedbackMinSpeed && now - _lastImpactTime > 0.3f)
                    {
                        _lastImpactTime = now;
                        float f = Mathf.Clamp01((impact - CrashFeedbackMinSpeed) / (CrashFeedbackMaxSpeed - CrashFeedbackMinSpeed));

                        _speed = -Mathf.Sign(cur) * Mathf.Min(impact * 0.16f, 2.4f);
                        _view.CurrentSpeed = Mathf.Abs(_speed);
                        float dirSign = Mathf.Sign(Vector3.Dot(dir, flatFwd));
                        _suspPitchVel += dirSign * Mathf.Lerp(25f, 70f, f);
                        _suspRollVel += UnityEngine.Random.Range(-1f, 1f) * Mathf.Lerp(10f, 30f, f);
                        _suspVelY -= f * 0.8f;
                        _impactShake = Mathf.Max(_impactShake, Mathf.Lerp(0.05f, 0.30f, f));
                        PlayCrashSound(f);
                        if (_cfg.VerboseLog.Value) Log($"impact: speed={impact:0.0} f={f:0.00}");
                    }

                }
            }

            long terrT0 = System.Diagnostics.Stopwatch.GetTimestamp();
            UpdateTerrainPhysics(dt, pos, yawRot, out Vector3 susPos, out Quaternion susRot);
            _perfTerrTicks += System.Diagnostics.Stopwatch.GetTimestamp() - terrT0;
            transform.position = susPos;
            transform.rotation = susRot;
        }

        private void BuildWheelAnchors()
        {
            _wheelCount = 0;
            float sumMountY = 0f;
            var wheels = AllWheels();
            for (int i = 0; i < wheels.Count && _wheelCount < 8; i++)
            {
                var w = wheels[i];
                if (w == null) continue;
                Vector3 lp = transform.InverseTransformPoint(w.transform.position);
                if (float.IsNaN(lp.x) || float.IsNaN(lp.z)) continue;
                _wheelLocal[_wheelCount] = new Vector3(lp.x, 0f, lp.z);
                // Model-matched wheel radius: the wheel AABB half-height equals the wheel circle radius.
                float rad = 0f;
                try
                {
                    var rs = w.GetComponentsInChildren<Renderer>(true);
                    if (rs != null)
                    {
                        for (int ri = 0; ri < rs.Length; ri++)
                        {
                            var rr = rs[ri];
                            if (rr == null) continue;
                            float ry = rr.bounds.extents.y;
                            if (ry > rad) rad = ry;
                        }
                    }
                }
                catch { }
                if (rad < 0.05f) rad = 0.5f;
                _wheelRadius[_wheelCount] = Mathf.Clamp(rad, 0.25f, 1.0f);
                sumMountY += lp.y;
                _wheelCount++;
            }

            if (_wheelCount == 0)
            {
                Vector3[] fallback =
                {
                    new Vector3(-1.334f, 0f, 2.25f), new Vector3(1.342f, 0f, 2.25f),
                    new Vector3(-1.307f, 0f, 0.7f), new Vector3(1.342f, 0f, 0.7f),
                    new Vector3(-1.334f, 0f, -1.224f), new Vector3(1.342f, 0f, -1.224f),
                    new Vector3(-1.307f, 0f, -2.737f), new Vector3(1.342f, 0f, -2.737f)
                };
                for (int i = 0; i < fallback.Length; i++) { _wheelLocal[i] = fallback[i]; _wheelRadius[i] = 0.5f; }
                _wheelCount = fallback.Length;
                _wheelMountY = WheelHeight;
            }
            else
            {
                _wheelMountY = Mathf.Clamp(sumMountY / _wheelCount, 0.45f, 0.9f);
            }

            for (int i = 0; i < 8; i++)
            {
                _wheelCompPrev[i] = 0f;
                _wheelHadContact[i] = false;
                _wheelHit[i] = false;
            }

            for (int i = 0; i < 8; i++) _suspensionWheel[i] = false;
            _suspensionWheelCount = 0;
            // All eight wheels take part in the suspension / ground detection (8x8 full-circle wheel casting).
            for (int i = 0; i < _wheelCount; i++)
            {
                _suspensionWheel[i] = true;
                _suspensionWheelCount++;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < _wheelCount; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append('(').Append(_wheelLocal[i].x.ToString("0.##")).Append(',').Append(_wheelLocal[i].z.ToString("0.##"))
                  .Append(",r").Append(_wheelRadius[i].ToString("0.##")).Append(')');
            }
            Log($"wheel anchors ({_suspensionWheelCount}/{_wheelCount} suspension): " + sb);
            BuildTrackStrips();
        }

        private void BuildTrackStrips()
        {
            _trackInit = true;
            int leftCount = 0, rightCount = 0;
            float lx = 0f, rx = 0f;
            float lMin = float.MaxValue, lMax = float.MinValue, rMin = float.MaxValue, rMax = float.MinValue;
            for (int i = 0; i < _wheelCount && i < 8; i++)
            {
                Vector3 w = _wheelLocal[i];
                if (w.x < 0f)
                {
                    lx += w.x; leftCount++;
                    if (w.z < lMin) lMin = w.z;
                    if (w.z > lMax) lMax = w.z;
                }
                else
                {
                    rx += w.x; rightCount++;
                    if (w.z < rMin) rMin = w.z;
                    if (w.z > rMax) rMax = w.z;
                }
            }
            if (leftCount == 0) { lx = -1.33f; lMin = -2.5f; lMax = 2.5f; leftCount = 1; }
            if (rightCount == 0) { rx = 1.34f; rMin = -2.5f; rMax = 2.5f; rightCount = 1; }
            _trackSideX[0] = lx / leftCount; _trackSideX[1] = rx / rightCount;
            // Extend the strip by one wheel radius past the outer wheels so the front / rear track tips count too.
            const float tip = 0.55f;
            _trackMinZ[0] = lMin - tip; _trackMaxZ[0] = lMax + tip;
            _trackMinZ[1] = rMin - tip; _trackMaxZ[1] = rMax + tip;
            for (int i = 0; i < 4; i++) { _trackHit[i] = false; _trackCompPrev[i] = 0f; _trackHadContact[i] = false; }
            Log($"track strips: L x={_trackSideX[0]:0.##} z=[{_trackMinZ[0]:0.##},{_trackMaxZ[0]:0.##}], R x={_trackSideX[1]:0.##} z=[{_trackMinZ[1]:0.##},{_trackMaxZ[1]:0.##}], samples={TrackSideSamples}x2");
        }

        private void SnapChassisToGround()
        {
            if (_wheelCount <= 0)
            {
                if (SampleGround(transform.position, _yaw, out float gy0, out _))
                    transform.position = new Vector3(transform.position.x, gy0 + GroundOffset, transform.position.z);
                return;
            }

            Quaternion yawRot = Quaternion.Euler(0f, _yaw, 0f);
            Vector3 basePos = transform.position;
            int n = 0;
            float sumX = 0f, sumZ = 0f, sumG = 0f;
            Vector3 snapFwd = yawRot * Vector3.forward;
            for (int i = 0; i < _wheelCount; i++)
            {
                if (!_suspensionWheel[i]) { _wheelHit[i] = false; continue; }
                Vector3 anchor = basePos + yawRot * _wheelLocal[i];
                float wRadius = _wheelRadius[i] > 0.05f ? _wheelRadius[i] : 0.5f;
                if (WheelGroundCast(anchor, basePos.y + 1.0f, snapFwd, wRadius, out float snapGy))
                {
                    _wheelHit[i] = true;
                    _wheelGroundY[i] = snapGy;
                    sumX += _wheelLocal[i].x;
                    sumZ += _wheelLocal[i].z;
                    sumG += snapGy;
                    n++;
                }
                else _wheelHit[i] = false;
            }

            if (n == 0)
            {
                if (SampleGround(basePos, _yaw, out float gy1, out _))
                    transform.position = new Vector3(basePos.x, gy1 + GroundOffset, basePos.z);
                return;
            }

            float mx = sumX / n, mz = sumZ / n, mg = sumG / n;
            float numX = 0f, denX = 0f, numZ = 0f, denZ = 0f;
            for (int i = 0; i < _wheelCount; i++)
            {
                if (!_wheelHit[i]) continue;
                float dx = _wheelLocal[i].x - mx;
                float dz = _wheelLocal[i].z - mz;
                float dg = _wheelGroundY[i] - mg;
                numX += dx * dg;
                denX += dx * dx;
                numZ += dz * dg;
                denZ += dz * dz;
            }
            float slopeX = denX > 0.01f ? numX / denX : 0f;
            float slopeZ = denZ > 0.01f ? numZ / denZ : 0f;
            float maxTilt = Mathf.Clamp(_cfg.SuspensionMaxTilt.Value, 10f, 45f);
            _suspPitch = Mathf.Clamp(-Mathf.Atan(slopeZ) * Mathf.Rad2Deg, -maxTilt, maxTilt);
            _suspRoll = Mathf.Clamp(Mathf.Atan(slopeX) * Mathf.Rad2Deg, -maxTilt, maxTilt);
            _suspVelY = 0f;
            _suspPitchVel = 0f;
            _suspRollVel = 0f;
            _airborne = false;
            _suspPhysicsInit = true;
            for (int i = 0; i < 8; i++) _wheelHadContact[i] = false;

            float planeAtOrigin = mg - slopeX * mx - slopeZ * mz;
            transform.position = new Vector3(basePos.x, planeAtOrigin + GroundOffset, basePos.z);
            transform.rotation = yawRot * Quaternion.Euler(_suspPitch, 0f, _suspRoll);
            if (_cfg.VerboseLog.Value)
                Log($"ground snap: n={n} y={transform.position.y:0.00} pitch={_suspPitch:0.0} roll={_suspRoll:0.0}");
        }

        private void UpdateTerrainPhysics(float dt, Vector3 pos, Quaternion yawRot, out Vector3 newPos, out Quaternion newRot)
        {
            if (!_suspPhysicsInit || float.IsNaN(_suspVelY) || float.IsNaN(_suspPitch) || float.IsNaN(_suspRoll))
            {
                _suspVelY = 0f;
                _suspPitchVel = 0f;
                _suspRollVel = 0f;
                _suspPitch = 0f;
                _suspRoll = 0f;
                _suspPhysicsInit = true;
                for (int i = 0; i < 8; i++) _wheelHadContact[i] = false;
                for (int i = 0; i < 4; i++) { _trackHadContact[i] = false; _trackHit[i] = false; _trackCompPrev[i] = 0f; }
            }

            if (_wheelCount <= 0)
            {
                newPos = new Vector3(pos.x, transform.position.y, pos.z);
                newRot = yawRot * Quaternion.Euler(_suspPitch, 0f, _suspRoll);
                return;
            }
            if (!_trackInit) BuildTrackStrips();

            const int contactCount = 4;
            int activeWheelCount = contactCount;
            float springTime = Mathf.Clamp(_cfg.SuspensionSpringTime.Value, 0.06f, 0.5f);
            float omega = 1.5f / springTime;
            const float mass = 2.8f;
            const float gravity = 13.5f;
            const float inertiaPitch = 12.5f;
            const float inertiaRoll = 3.3f;
            float k = omega * omega * mass / activeWheelCount;
            float c = 2f * 1.08f * omega * mass / activeWheelCount;
            float restCompression = mass * gravity / (activeWheelCount * k);
            float restDist = _wheelMountY + GroundOffset + restCompression;
            const float maxCompression = 1.0f;
            float maxTilt = Mathf.Clamp(_cfg.SuspensionMaxTilt.Value, 10f, 45f);

            Vector3 basePos = new Vector3(pos.x, transform.position.y, pos.z);
            Quaternion curRot = yawRot * Quaternion.Euler(_suspPitch, 0f, _suspRoll);
            Vector3 localRight = curRot * Vector3.right;
            Vector3 localForward = curRot * Vector3.forward;

            float totalForce = 0f, torquePitch = 0f, torqueRoll = 0f;
            int contacts = 0;
            bool anyGround = false;
            float prevVy = _suspVelY;

            // Track strips: per side, sample the strip along its length; the front half and the rear half
            // each keep only their highest support point (the track rides on top of whatever it spans).
            for (int side = 0; side < 2; side++)
            {
                float sx = _trackSideX[side];
                float z0 = _trackMinZ[side], z1 = _trackMaxZ[side];
                float midZ = (z0 + z1) * 0.5f;
                float fBestY = float.NegativeInfinity, rBestY = float.NegativeInfinity;
                bool fHit = false, rHit = false;
                for (int si = 0; si < TrackSideSamples; si++)
                {
                    float lz = Mathf.Lerp(z0, z1, si / (float)(TrackSideSamples - 1));
                    Vector3 anchorWorld = basePos + curRot * new Vector3(sx, 0f, lz);
                    Vector3 origin = new Vector3(anchorWorld.x, anchorWorld.y + _wheelMountY + 1.5f, anchorWorld.z);
                    if (!RaycastWorld(origin, Vector3.down, 12f, out RaycastHit stripHit, false, true)) continue;
                    if (lz >= midZ)
                    {
                        if (!fHit || stripHit.point.y > fBestY) { fBestY = stripHit.point.y; fHit = true; }
                    }
                    else
                    {
                        if (!rHit || stripHit.point.y > rBestY) { rBestY = stripHit.point.y; rHit = true; }
                    }
                }
                int fi = side * 2, ri = side * 2 + 1;
                // Symmetric contact arms inside each half so equal ground yields equal forces (no pitch bias).
                float fContactZ = (midZ + z1) * 0.5f;
                float rContactZ = (z0 + midZ) * 0.5f;
                _trackHit[fi] = fHit; _trackHit[ri] = rHit;
                if (fHit) { _trackGroundY[fi] = fBestY; _trackLocal[fi] = new Vector3(sx, 0f, fContactZ); }
                if (rHit) { _trackGroundY[ri] = rBestY; _trackLocal[ri] = new Vector3(sx, 0f, rContactZ); }
            }

            for (int i = 0; i < contactCount; i++)
            {
                if (!_trackHit[i])
                {
                    _trackHadContact[i] = false;
                    continue;
                }
                Vector3 local = _trackLocal[i];
                Vector3 mountWorld = basePos + curRot * new Vector3(local.x, _wheelMountY, local.z);
                float groundY = _trackGroundY[i];
                anyGround = true;
                float d = mountWorld.y - groundY;
                if (d > restDist + 0.05f)
                {
                    _trackHadContact[i] = false;
                    continue;
                }

                float comp = Mathf.Clamp(restDist - d, 0f, maxCompression);
                float compRate = 0f;
                if (_trackHadContact[i])
                {
                    compRate = Mathf.Clamp((comp - _trackCompPrev[i]) / dt, -5f, 5f);
                }
                _trackCompPrev[i] = comp;
                _trackHadContact[i] = true;
                contacts++;

                float force = k * comp + c * compRate;
                if (force <= 0f) continue;
                totalForce += force;

                Vector3 rWorld = curRot * new Vector3(local.x, 0f, local.z);
                Vector3 torque = Vector3.Cross(rWorld, Vector3.up * force);
                torquePitch += Vector3.Dot(torque, localRight);
                torqueRoll += Vector3.Dot(torque, localForward);
            }

            bool wasAirborne = _airborne;
            _airborne = contacts == 0;

            float ay = totalForce / mass - gravity;
            _suspVelY += ay * dt;
            _suspVelY = Mathf.Clamp(_suspVelY, -40f, contacts > 0 ? 4.5f : 10f);

            _suspPitchVel += (torquePitch / inertiaPitch) * Mathf.Rad2Deg * dt;
            _suspRollVel += (torqueRoll / inertiaRoll) * Mathf.Rad2Deg * dt;
            float angDamp = Mathf.Exp(-0.35f * dt);
            _suspPitchVel *= angDamp;
            _suspRollVel *= angDamp;
            _suspPitch += _suspPitchVel * dt;
            _suspRoll += _suspRollVel * dt;
            if (_suspPitch > maxTilt) { _suspPitch = maxTilt; if (_suspPitchVel > 0f) _suspPitchVel = 0f; }
            else if (_suspPitch < -maxTilt) { _suspPitch = -maxTilt; if (_suspPitchVel < 0f) _suspPitchVel = 0f; }
            if (_suspRoll > maxTilt) { _suspRoll = maxTilt; if (_suspRollVel > 0f) _suspRollVel = 0f; }
            else if (_suspRoll < -maxTilt) { _suspRoll = -maxTilt; if (_suspRollVel < 0f) _suspRollVel = 0f; }

            float newY = basePos.y + _suspVelY * dt;

            if (anyGround)
            {
                Quaternion checkRot = yawRot * Quaternion.Euler(_suspPitch, 0f, _suspRoll);
                float hardMinDist = Mathf.Max(0.02f, _wheelMountY + GroundOffset - 0.55f);
                float maxLift = 0f;
                for (int i = 0; i < contactCount; i++)
                {
                    if (!_trackHit[i]) continue;
                    Vector3 local = _trackLocal[i];
                    Vector3 mountNew = new Vector3(basePos.x, newY, basePos.z) + checkRot * new Vector3(local.x, _wheelMountY, local.z);
                    float dNew = mountNew.y - _trackGroundY[i];
                    if (dNew < hardMinDist) maxLift = Mathf.Max(maxLift, hardMinDist - dNew);
                }
                if (maxLift > 0f)
                {
                    newY += maxLift;
                    if (_suspVelY < 0f) _suspVelY = 0f;
                }
            }

            if (wasAirborne && contacts > 0)
            {
                float fallSpeed = Mathf.Max(0f, -prevVy);
                if (fallSpeed > CrashFeedbackMinSpeed)
                {
                    float lf = Mathf.Clamp01((fallSpeed - CrashFeedbackMinSpeed) / (16f - CrashFeedbackMinSpeed));
                    _impactShake = Mathf.Max(_impactShake, Mathf.Lerp(0.04f, 0.32f, lf));
                    PlayCrashSound(lf);
                    if (_cfg.VerboseLog.Value) Log($"landing: fallSpeed={fallSpeed:0.0} wheels={contacts}");
                }
            }

            if (contacts == 0 && !wasAirborne && _cfg.VerboseLog.Value)
                Log("airborne: no wheel contact");

            newPos = new Vector3(pos.x, newY, pos.z);
            newRot = yawRot * Quaternion.Euler(_suspPitch, 0f, _suspRoll);
        }

        private bool SampleGround(Vector3 around, float yawDeg, out float height, out Vector3 normal)
        {
            height = around.y;
            normal = Vector3.up;
            int n = 0;
            Quaternion yawRot = Quaternion.Euler(0f, yawDeg, 0f);
            int max = Mathf.Min(GroundPts.Length, _hsSort.Length);
            for (int i = 0; i < max; i++)
            {
                Vector3 w = around + yawRot * GroundPts[i];
                Vector3 origin = new Vector3(w.x, around.y + 2.5f, w.z);
                if (RaycastWorld(origin, Vector3.down, 12f, out RaycastHit hit))
                {
                    _hsBuf[n] = hit.point.y;
                    _nsBuf[n] = hit.normal;
                    _hsSort[n] = hit.point.y;
                    n++;
                }
            }
            if (n == 0) return false;

            for (int i = 1; i < n; i++)
            {
                float v = _hsSort[i];
                int j = i - 1;
                while (j >= 0 && _hsSort[j] > v) { _hsSort[j + 1] = _hsSort[j]; j--; }
                _hsSort[j + 1] = v;
            }
            float med = _hsSort[n / 2];

            const float heightTol = 0.22f;
            float sumY = 0f;
            Vector3 sumN = Vector3.zero;
            int cnt = 0;
            for (int i = 0; i < n; i++)
            {
                if (Mathf.Abs(_hsBuf[i] - med) > heightTol) continue;
                sumY += _hsBuf[i];
                sumN += _nsBuf[i];
                cnt++;
            }
            if (cnt == 0) { height = med; normal = Vector3.up; return true; }

            height = sumY / cnt;
            normal = sumN.sqrMagnitude > 1e-6f ? sumN.normalized : Vector3.up;
            if (normal.y < 0.4f) normal = Vector3.up;
            return true;
        }

        private int GetHullMask()
        {
            if (_hullMask == 0)
            {
                int mask = EFTHardSettings.Instance.MOVEMENT_MASK.value;
                mask |= LayersMaskController.HighPolyWithTerrainMask.value;
                mask |= LayersMaskController.TerrainLowPoly.value;
                mask |= LayersMaskController.DefaultLayerMask.value;
                mask |= 1 << LayersMaskController.DoorLayer;
                _hullMask = mask;
            }
            return _hullMask;
        }
        private static bool IsWalkableHit(RaycastHit h)
        {
            if (h.collider == null) return false;
            if (h.normal.y <= WalkableNormalY) return false;
            int layer = h.collider.gameObject.layer;
            return layer == LayersMaskController.TerrainLayer || layer == LayersMaskController.LowPolyColliderLayer;
        }

        private static CapsuleCollider AsCapsuleCollider(Collider c)
        {
            if (c == null) return null;
            try { return c.TryCast<CapsuleCollider>(); } catch { return null; }
        }

        private static bool IsTreeCapsule(Collider c)
        {
            // Unity terrain tree colliders are tall, thick capsules that are often larger than the visible trunk.
            var cap = AsCapsuleCollider(c);
            if (cap == null) return false;
            Bounds b = c.bounds;
            return b.size.y >= 4f && Mathf.Max(b.extents.x, b.extents.z) >= 0.22f;
        }

        private static float RoundedRectSignedDistance(float x, float z, float frontZ, float rearZ, float halfWidth, float radius)
        {
            float cz = (frontZ + rearZ) * 0.5f;
            float halfLen = (frontZ - rearZ) * 0.5f;
            radius = Mathf.Min(radius, Mathf.Min(halfWidth, halfLen) - 0.01f);
            float cw = halfWidth - radius;
            float cl = halfLen - radius;
            float nx = Mathf.Clamp(x, -cw, cw);
            float nz = Mathf.Clamp(z, cz - cl, cz + cl);
            float dx = x - nx;
            float dz = z - nz;
            return Mathf.Sqrt(dx * dx + dz * dz) - radius;
        }

        // Returns the smallest gap between any nearby tree trunk (using a shrunken, visual-sized capsule radius)
        // and the hull footprint. Negative means the shrunken trunk overlaps the hull.
        private float TreeCapsuleGap(Vector3 rootPos, Quaternion bodyRot, out RaycastHit hit)
        {
            hit = default;
            float bestGap = float.MaxValue;
            try
            {
                Vector3 center = rootPos + bodyRot * new Vector3(0f, HullCenterY, HullCenterZ);
                float queryRadius = HullHalfLength + HullCornerRadius + 3f;
                int frame = Time.frameCount;
                if (frame != _treeCacheFrame || (rootPos - _treeCacheRoot).sqrMagnitude > 0.25f)
                {
                    _treeCacheFrame = frame;
                    _treeCacheRoot = rootPos;
                    _treeCaps.Clear();
                    int count = Physics.OverlapSphereNonAlloc(center, queryRadius, _treeOverlapBuf, GetHullMask(), QueryTriggerInteraction.Ignore);
                    for (int i = 0; i < count; i++)
                    {
                        var col = _treeOverlapBuf[i];
                        if (col == null) continue;
                        var cap = AsCapsuleCollider(col);
                        if (cap == null) continue;
                        if (col.transform.IsChildOf(transform) || !IsTreeCapsule(col)) continue;
                        Bounds cb = col.bounds;
                        float scl = Mathf.Max(Mathf.Abs(col.transform.lossyScale.x), Mathf.Abs(col.transform.lossyScale.z));
                        float rawR = cap.radius * Mathf.Max(scl, 0.0001f);
                        _treeCaps.Add(new TreeCapInfo
                        {
                            center = new Vector3(cb.center.x, 0f, cb.center.z),
                            radius = Mathf.Clamp(rawR * TreeCapsuleRadiusScale, 0.15f, 0.50f),
                            minY = cb.min.y,
                            maxY = cb.max.y
                        });
                    }
                }
                if (_treeCaps.Count == 0) return bestGap;
                Quaternion invRot = Quaternion.Inverse(bodyRot);
                float rootY = rootPos.y;
                for (int i = 0; i < _treeCaps.Count; i++)
                {
                    var tc = _treeCaps[i];
                    float effR = tc.radius;
                    float colMinY = tc.minY;
                    float colMaxY = tc.maxY;
                    Vector3 local = invRot * (new Vector3(tc.center.x, rootY, tc.center.z) - rootPos);
                    float x = local.x;
                    float z = local.z;
                    // Three height bands: lower/tapered front, mid full hull, narrower roof band.
                    for (int band = 0; band < 3; band++)
                    {
                        float bandMinY, bandMaxY, halfW, frontZ, rearZ, radius;
                        if (band == 0)
                        {
                            bandMinY = HullBottomY; bandMaxY = HullFrontSplitY;
                            halfW = HullHalfWidth; frontZ = HullFrontAtHeight(0.85f); rearZ = HullCenterZ - HullHalfLength; radius = HullCornerRadius;
                        }
                        else if (band == 1)
                        {
                            bandMinY = HullFrontSplitY; bandMaxY = HullMidTopY;
                            halfW = HullHalfWidth; frontZ = HullCenterZ + HullHalfLength; rearZ = HullCenterZ - HullHalfLength; radius = HullCornerRadius;
                        }
                        else
                        {
                            bandMinY = HullMidTopY; bandMaxY = HullTopY;
                            halfW = HullTopHalfWidth; frontZ = HullCenterZ + HullTopHalfLength; rearZ = HullCenterZ - HullTopHalfLength; radius = HullTopCornerRadius;
                        }
                        if (colMaxY < rootY + bandMinY || colMinY > rootY + bandMaxY) continue;
                        float sdf = RoundedRectSignedDistance(x, z, frontZ, rearZ, halfW, radius);
                        float gap = sdf - effR;
                        if (gap >= bestGap) continue;
                        bestGap = gap;
                        // Closest point on the hull boundary in local space, then the obstacle->hull normal.
                        float cz = (frontZ + rearZ) * 0.5f;
                        float halfLen = (frontZ - rearZ) * 0.5f;
                        float r = Mathf.Min(radius, Mathf.Min(halfW, halfLen) - 0.01f);
                        float cw = halfW - r;
                        float cl = halfLen - r;
                        float nx = Mathf.Clamp(x, -cw, cw);
                        float nz = Mathf.Clamp(z, cz - cl, cz + cl);
                        float ddx = x - nx;
                        float ddz = z - nz;
                        float dl = Mathf.Sqrt(ddx * ddx + ddz * ddz);
                        Vector3 localN;
                        Vector3 localP;
                        if (dl > 0.0001f)
                        {
                            localN = new Vector3(-ddx / dl, 0f, -ddz / dl);
                            float s = r / dl;
                            localP = new Vector3(nx + ddx * s, HullCenterY, nz + ddz * s);
                        }
                        else
                        {
                            localN = new Vector3(-x, 0f, -z);
                            if (localN.sqrMagnitude < 0.0001f) localN = Vector3.forward;
                            localN.Normalize();
                            localP = new Vector3(x, HullCenterY, z);
                        }
                        hit = new RaycastHit
                        {
                            point = rootPos + bodyRot * localP,
                            normal = (bodyRot * localN).normalized,
                            distance = 0.01f
                        };
                    }
                }
            }
            catch { }
            return bestGap;
        }

        // Frame-cached broad phase: is there anything at all inside the hull volume inflated by ~1.2 m?
        // Shared by the movement (BoxBlocked) and rotation (RotationBlocked) checks.
        private bool AnyObstacleNear(Vector3 rootPos, Quaternion bodyRot)
        {
            int frame = Time.frameCount;
            if (frame == _nearCacheFrame) return _nearCacheAny;
            _nearCacheFrame = frame;
            bool any = false;
            try
            {
                float bBottom = HullBottomY + 0.30f;
                Vector3 bc = rootPos + bodyRot * new Vector3(0f, (bBottom + HullTopY) * 0.5f, HullCenterZ);
                float bh = Mathf.Max(0.1f, (HullTopY - bBottom) * 0.5f);
                Vector3 be = new Vector3(HullHalfWidth + 1.25f, bh, HullHalfLength + 1.25f);
                int n = Physics.OverlapBoxNonAlloc(bc, be, _treeOverlapBuf, bodyRot, GetHullMask(), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var c = _treeOverlapBuf[i];
                    if (c == null || c.transform.IsChildOf(transform)) continue;
                    any = true;
                    break;
                }
            }
            catch { any = true; }
            _nearCacheAny = any;
            return any;
        }

        private bool TreeCapsuleBlocked(Vector3 rootPos, Quaternion bodyRot, Vector3 dir, float dist, out RaycastHit hit)
        {
            hit = default;
            float curGap = TreeCapsuleGap(rootPos, bodyRot, out _);
            if (curGap == float.MaxValue) return false;
            float bestGap = float.MaxValue;
            float midDist = dist * 0.5f + 0.06f;
            float endDist = dist + 0.06f;
            float g1 = TreeCapsuleGap(rootPos + dir * midDist, bodyRot, out RaycastHit h1);
            if (g1 < bestGap) { bestGap = g1; hit = h1; }
            float g2 = TreeCapsuleGap(rootPos + dir * endDist, bodyRot, out RaycastHit h2);
            if (g2 < bestGap) { bestGap = g2; hit = h2; }
            // Block when the shrunken trunk is actually reached and the move is not escaping an existing overlap.
            return bestGap <= 0f && bestGap <= curGap + 0.001f;
        }

        private bool IsLowObstacleHit(RaycastHit h)
        {
            if (h.collider == null) return false;
            float climb = _cfg != null ? _cfg.MaxClimbHeight.Value : 0.55f;
            climb = Mathf.Clamp(climb, 0.2f, 1.0f);
            float limitY = transform.position.y + (HullCenterY - HullHalfHeight) + climb;
            return h.collider.bounds.max.y <= limitY;
        }

        private bool BoxBlocked(Vector3 rootPos, Quaternion bodyRot, Vector3 dir, float dist, out RaycastHit hit)
        {
            hit = default;
            float best = float.MaxValue;
            bool any = false;
            float castDist = dist + 0.06f;
            int mask = GetHullMask();

            // Broad phase: nothing inside the hull volume inflated by a margin (frame-cached) -> skip the cast set.
            if (!AnyObstacleNear(rootPos, bodyRot)) return false;

            // Real tree trunks: block against a shrunken, visual-sized capsule instead of the oversized terrain proxy.
            if (TreeCapsuleBlocked(rootPos, bodyRot, dir, dist, out RaycastHit treeHit))
            {
                hit = treeHit;
                return true;
            }

            // 1) Mid hull: full rounded-rectangle footprint above the sloped front split.
            float midCenterY = (HullFrontSplitY + HullMidTopY) * 0.5f;
            float midHalfH = (HullMidTopY - HullFrontSplitY) * 0.5f;
            Vector3 midCenter = rootPos + bodyRot * new Vector3(0f, midCenterY, HullCenterZ);
            TryHullBoxCast(midCenter, new Vector3(HullHalfWidth, midHalfH, HullCoreHalfLength), bodyRot, dir, castDist, mask, ref best, ref any, ref hit);
            TryHullBoxCast(midCenter, new Vector3(HullCoreHalfWidth, midHalfH, HullHalfLength), bodyRot, dir, castDist, mask, ref best, ref any, ref hit);
            float midSphereOffset = Mathf.Max(0f, midHalfH - HullCornerRadius);
            for (int ci = 0; ci < 4; ci++)
            {
                float cx = (ci == 0 || ci == 3) ? -HullCoreHalfWidth : HullCoreHalfWidth;
                float cz = HullCenterZ + ((ci < 2) ? HullCoreHalfLength : -HullCoreHalfLength);
                Vector3 p1 = rootPos + bodyRot * new Vector3(cx, midCenterY - midSphereOffset, cz);
                Vector3 p2 = rootPos + bodyRot * new Vector3(cx, midCenterY + midSphereOffset, cz);
                TryHullCapsuleCast(p1, p2, HullCornerRadius, dir, castDist, mask, ref best, ref any, ref hit);
            }

            // 1b) Top hull / roof band: narrower and shorter than the mid hull to match the real silhouette
            // and avoid invisible snags when passing close to trees.
            float topCenterY = (HullMidTopY + HullTopY) * 0.5f;
            float topHalfH = (HullTopY - HullMidTopY) * 0.5f;
            float topR = Mathf.Min(HullTopCornerRadius, topHalfH - 0.01f);
            float topCoreW = HullTopHalfWidth - topR;
            float topCoreLen = HullTopHalfLength - topR;
            Vector3 topCenter = rootPos + bodyRot * new Vector3(0f, topCenterY, HullCenterZ);
            TryHullBoxCast(topCenter, new Vector3(HullTopHalfWidth, topHalfH, topCoreLen), bodyRot, dir, castDist, mask, ref best, ref any, ref hit);
            TryHullBoxCast(topCenter, new Vector3(topCoreW, topHalfH, HullTopHalfLength), bodyRot, dir, castDist, mask, ref best, ref any, ref hit);
            float topSphereOffset = Mathf.Max(0f, topHalfH - topR);
            for (int ci = 0; ci < 4; ci++)
            {
                float cx = (ci == 0 || ci == 3) ? -topCoreW : topCoreW;
                float cz = HullCenterZ + ((ci < 2) ? topCoreLen : -topCoreLen);
                Vector3 p1 = rootPos + bodyRot * new Vector3(cx, topCenterY - topSphereOffset, cz);
                Vector3 p2 = rootPos + bodyRot * new Vector3(cx, topCenterY + topSphereOffset, cz);
                TryHullCapsuleCast(p1, p2, topR, dir, castDist, mask, ref best, ref any, ref hit);
            }

            // 2) Lower hull: full width, front shortened behind the sloped front glacis.
            float lowerHalfLen = HullHalfLength - FrontSlopeRun * 0.5f;
            float lowerCenterZ = HullCenterZ - FrontSlopeRun * 0.5f;
            float lowerCenterY = (HullBottomY + HullFrontSplitY) * 0.5f;
            float lowerHalfH = (HullFrontSplitY - HullBottomY) * 0.5f;
            float lowerR = Mathf.Min(HullLowerCornerRadius, lowerHalfH - 0.01f);
            float lowerCoreW = HullHalfWidth - lowerR;
            float lowerCoreLen = lowerHalfLen - lowerR;
            Vector3 lowerCenter = rootPos + bodyRot * new Vector3(0f, lowerCenterY, lowerCenterZ);
            TryHullBoxCast(lowerCenter, new Vector3(HullHalfWidth, lowerHalfH, lowerCoreLen), bodyRot, dir, castDist, mask, ref best, ref any, ref hit);
            TryHullBoxCast(lowerCenter, new Vector3(lowerCoreW, lowerHalfH, lowerHalfLen), bodyRot, dir, castDist, mask, ref best, ref any, ref hit);
            float lowerSphereOffset = Mathf.Max(0f, lowerHalfH - lowerR);
            for (int ci = 0; ci < 4; ci++)
            {
                float cx = (ci == 0 || ci == 3) ? -lowerCoreW : lowerCoreW;
                float cz = lowerCenterZ + ((ci < 2) ? lowerCoreLen : -lowerCoreLen);
                Vector3 p1 = rootPos + bodyRot * new Vector3(cx, lowerCenterY - lowerSphereOffset, cz);
                Vector3 p2 = rootPos + bodyRot * new Vector3(cx, lowerCenterY + lowerSphereOffset, cz);
                TryHullCapsuleCast(p1, p2, lowerR, dir, castDist, mask, ref best, ref any, ref hit);
            }

            // 3) Sloped lower front glacis: rounded slab from lower front edge up to the upper front edge.
            // The central tilted box plus two tilted side capsules keep the exact same width and corner radius as the hull.
            float run = FrontSlopeRun;
            float rise = FrontSlopeRise;
            float slopeLen = Mathf.Sqrt(run * run + rise * rise);
            float cos = run / slopeLen;
            float sin = rise / slopeLen;
            float zCut = HullCenterZ + HullHalfLength - run;
            float frontZ = HullCenterZ + HullHalfLength;
            float slopeAngle = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;
            float halfThick = FrontSlopeThickness * 0.5f;
            Vector3 slopeCenterLocal = new Vector3(
                0f,
                (HullBottomY + HullFrontSplitY) * 0.5f + cos * halfThick,
                (zCut + frontZ) * 0.5f - sin * halfThick);
            Quaternion slopeRot = bodyRot * Quaternion.Euler(-slopeAngle, 0f, 0f);
            Vector3 slopeCenter = rootPos + bodyRot * slopeCenterLocal;
            TryHullBoxCast(slopeCenter, new Vector3(HullCoreHalfWidth, halfThick, slopeLen * 0.5f), slopeRot, dir, castDist, mask, ref best, ref any, ref hit);
            float capInset = Mathf.Min(HullCornerRadius, slopeLen * 0.45f);
            for (int si = 0; si < 2; si++)
            {
                float sx = si == 0 ? -HullCoreHalfWidth : HullCoreHalfWidth;
                Vector3 lowLocal = new Vector3(
                    sx,
                    HullBottomY + cos * HullCornerRadius + sin * capInset,
                    zCut - sin * HullCornerRadius + cos * capInset);
                Vector3 highLocal = new Vector3(
                    sx,
                    HullFrontSplitY + cos * HullCornerRadius - sin * capInset,
                    frontZ - sin * HullCornerRadius - cos * capInset);
                Vector3 p1 = rootPos + bodyRot * lowLocal;
                Vector3 p2 = rootPos + bodyRot * highLocal;
                TryHullCapsuleCast(p1, p2, HullCornerRadius, dir, castDist, mask, ref best, ref any, ref hit);
            }

            return any;

        }

        private void TryHullBoxCast(Vector3 center, Vector3 halfExtents, Quaternion rotation, Vector3 dir, float castDist, int mask,
            ref float best, ref bool any, ref RaycastHit hit)
        {
            try
            {
                int n = Physics.BoxCastNonAlloc(center, halfExtents, dir, _boxHitBuf, rotation, castDist, mask, QueryTriggerInteraction.Ignore);
                ConsiderHullHits(n, ref best, ref any, ref hit);
            }
            catch { }
        }

        private void TryHullCapsuleCast(Vector3 p1, Vector3 p2, float radius, Vector3 dir, float castDist, int mask,
            ref float best, ref bool any, ref RaycastHit hit)
        {
            try
            {
                int n = Physics.CapsuleCastNonAlloc(p1, p2, radius, dir, _boxHitBuf, castDist, mask, QueryTriggerInteraction.Ignore);
                ConsiderHullHits(n, ref best, ref any, ref hit);
            }
            catch { }
        }

        private void ConsiderHullHits(int count, ref float best, ref bool any, ref RaycastHit hit)
        {
            for (int i = 0; i < count; i++)
            {
                var h = _boxHitBuf[i];
                if (h.collider == null) continue;
                if (h.collider.transform.IsChildOf(transform)) continue;
                if (h.distance <= 0.001f) continue;
                if (IsWalkableHit(h)) continue;
                if (IsLowObstacleHit(h)) continue;
                if (IsTreeCapsule(h.collider)) continue;
                if (h.distance < best) { best = h.distance; hit = h; any = true; }
            }
        }

        private bool TryMoveOrSlide(ref Vector3 pos, Vector3 flatFwd, float step, Quaternion bodyRot, out float slideScale)
        {
            slideScale = 1f;
            Vector3 dir = step > 0f ? flatFwd : -flatFwd;
            float dist = Mathf.Abs(step);
            if (!BoxBlocked(pos, bodyRot, dir, dist, out RaycastHit hit))
            {
                pos += dir * dist;
                return true;
            }

            // Reverse impacts always stop; only forward glancing scrapes deflect.
            if (step <= 0f) return false;

            Vector3 normal = hit.normal;
            normal.y = 0f;
            if (normal.sqrMagnitude <= 0.0001f) return false;
            normal.Normalize();

            float dotDN = Vector3.Dot(dir, normal);
            if (dotDN > 0.05f) return false;
            float into = Mathf.Clamp01(-dotDN);
            // Head-on or wide-angle hits stop / bounce instead of sliding sideways.
            if (into > GlancingMaxInto) return false;

            Vector3 tangent = dir - normal * dotDN;
            tangent.y = 0f;
            float along = tangent.magnitude;
            if (along <= 0.05f) return false;
            tangent /= along;

            float slideDist = dist * along;
            if (BoxBlocked(pos, bodyRot, tangent, slideDist, out _)) return false;

            // Slide along the wall tangent without changing the vehicle's heading.
            pos += tangent * slideDist;
            slideScale = along;
            return true;
        }

        private bool RotationBlocked(float deltaYaw)
        {
            Quaternion yawStep = Quaternion.Euler(0f, deltaYaw, 0f);
            Vector3 pivot = transform.position;
            Quaternion rot = transform.rotation;
            if (!AnyObstacleNear(pivot, rot)) return false;
            const float probeRadius = 0.16f;
            for (int hi = 0; hi < HullRotationProbes.Length; hi++)
            {
                HullProbeRing ring = HullRotationProbes[hi];
                float h = ring.height;
                for (int pi = (Time.frameCount & 1); pi < ring.points.Length; pi += 2)
                {
                    Vector2 pt = ring.points[pi];
                    Vector3 oldW = pivot + rot * new Vector3(pt.x, h, pt.y);
                    Vector3 newW = pivot + yawStep * (oldW - pivot);
                    Vector3 disp = newW - oldW;
                    float len = disp.magnitude;
                    if (len < 0.0005f) continue;
                    Vector3 dir = disp / len;
                    int n = 0;
                    try
                    {
                        n = Physics.SphereCastNonAlloc(oldW, probeRadius, dir, _boxHitBuf, len + 0.03f, GetHullMask(), QueryTriggerInteraction.Ignore);
                    }
                    catch { continue; }
                    for (int i = 0; i < n; i++)
                    {
                        var hh = _boxHitBuf[i];
                        if (hh.collider == null) continue;
                        if (hh.collider.transform.IsChildOf(transform)) continue;
                        if (hh.distance <= 0.001f) continue;
                        if (IsWalkableHit(hh)) continue;
                        if (IsLowObstacleHit(hh)) continue;
                        if (IsTreeCapsule(hh.collider)) continue;
                        return true;
                    }
                }
            }
            // Rotation against shrunken tree trunks (keeps real tree collisions without the oversized proxy).
            float curTreeGap = TreeCapsuleGap(pivot, rot, out _);
            if (curTreeGap != float.MaxValue)
            {
                float newTreeGap = TreeCapsuleGap(pivot, yawStep * rot, out _);
                if (newTreeGap <= 0f && newTreeGap <= curTreeGap + 0.001f) return true;
            }
            return false;
        }

        private bool RaycastWorld(Vector3 origin, Vector3 dir, float dist, out RaycastHit best, bool ignoreWalkable = false, bool useHullMask = false)
        {
            best = default;
            float bd = float.MaxValue;
            bool any = false;
            try
            {
                int mask = useHullMask ? GetHullMask() : EFTHardSettings.Instance.MOVEMENT_MASK;
                int count = Physics.RaycastNonAlloc(origin, dir, _rayBuf, dist, mask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    var h = _rayBuf[i];
                    if (h.collider == null) continue;
                    if (h.collider.transform.IsChildOf(transform)) continue;
                    if (ignoreWalkable && h.normal.y > 0.72f) continue;
                    if (h.distance < bd) { bd = h.distance; best = h; any = true; }
                }
            }
            catch { }
            return any;
        }

        private static readonly float[] WheelCircleOffsets = { 0f, 0.5f, -0.5f, 1f, -1f };

        // Full-circle wheel ground detection: samples the wheel circle (projected onto the ground plane) at the
        // centre and along the circular rim (±0.5r, ±r) and returns the highest ground under the wheel.
        private bool WheelGroundCast(Vector3 center, float topY, Vector3 forward, float radius, out float groundY, int wheelIndex = -1, bool fullSample = true)
        {
            groundY = 0f;
            bool anyCenter = RaycastWorld(new Vector3(center.x, topY, center.z), Vector3.down, 12f, out RaycastHit centerHit, false, true);
            if (fullSample || wheelIndex < 0)
            {
                float bestY = anyCenter ? centerHit.point.y : float.MinValue;
                bool any = anyCenter;
                for (int k = 1; k < WheelCircleOffsets.Length; k++)
                {
                    Vector3 p = center + forward * (WheelCircleOffsets[k] * radius);
                    Vector3 origin = new Vector3(p.x, topY, p.z);
                    if (!RaycastWorld(origin, Vector3.down, 12f, out RaycastHit hit, false, true)) continue;
                    if (!any || hit.point.y > bestY) { bestY = hit.point.y; any = true; }
                }
                if (wheelIndex >= 0 && wheelIndex < _wheelRimBonus.Length)
                    _wheelRimBonus[wheelIndex] = (any && anyCenter) ? Mathf.Max(0f, bestY - centerHit.point.y) : 0f;
                groundY = bestY;
                return any;
            }
            if (!anyCenter) return false;
            float bonus = (wheelIndex >= 0 && wheelIndex < _wheelRimBonus.Length) ? _wheelRimBonus[wheelIndex] : 0f;
            groundY = centerHit.point.y + bonus;
            return true;
        }

        private void UpdateWheels()
        {
            bool moved = (transform.position - _lastWheelPos).sqrMagnitude > 5e-5f;
            _lastWheelPos = transform.position;
            bool forward = _speed >= 0f;
            float wheelSpeed = Mathf.Abs(_speed);

            _view.CurrentSpeed = Mathf.Abs(_speed);
            _view.MoveSpeed = MaxSpeedMps;
            _view.TargetRotation = transform.rotation;
            _view.VehicleMoveDirection = forward ? EVehicleMoveDirection.Forward : EVehicleMoveDirection.Backward;

            try
            {
                var l1 = _view.leftWheel1; var l2 = _view.leftWheel2; var l3 = _view.leftWheel3; var l4 = _view.leftWheel4;
                var r1 = _view.rightWheel1; var r2 = _view.rightWheel2; var r3 = _view.rightWheel3; var r4 = _view.rightWheel4;
                if (l1 != null) l1.RotateWheel(moved, forward, wheelSpeed, true);
                if (l2 != null) l2.RotateWheel(moved, forward, wheelSpeed, true, l1);
                if (l3 != null) l3.RotateWheel(moved, forward, wheelSpeed);
                if (l4 != null) l4.RotateWheel(moved, forward, wheelSpeed);
                if (r1 != null) r1.RotateWheel(moved, forward, wheelSpeed, true);
                if (r2 != null) r2.RotateWheel(moved, forward, wheelSpeed, true, r1);
                if (r3 != null) r3.RotateWheel(moved, forward, wheelSpeed);
                if (r4 != null) r4.RotateWheel(moved, forward, wheelSpeed);
            }
            catch (Exception e) { LogOnce("wheels", e); }
        }

        private void UpdateAudioState(float throttle, bool occupied)
        {
            if (_sound == null) return;
            if (!_soundRunning)
            {
                _soundRunning = true;
                StartEngineSound(_sound, _view);
            }
            if (_view == null || _view.BtrState == EBtrState.Running) return;
            try
            {
                float dt = Time.deltaTime;
                if (_sound._indoorSoundContext != null) _sound._indoorSoundContext.UpdateSpeed(0f, dt);
                if (_sound._outdoorSoundContext != null) _sound._outdoorSoundContext.UpdateSpeed(0f, dt);
            }
            catch { }
        }

        private void UpdateDriverExtras(float dt)
        {
            if (Input.GetKeyDown(_cfg.HeadlightsKey.Value) && !_destroyed) ToggleLights();
            if (Input.GetKeyDown(_cfg.HornKey.Value) && !_destroyed) PlayHorn();
            if (Input.GetKeyDown(_cfg.VisionKey.Value)) CycleVisionMode();
            _refuelActive = false;
            if (Input.GetKey(_cfg.RefuelKey.Value)) RefuelFromInventory(dt);
            UpdateRepairSystem(dt);
            UpdateTerrainMapExtraction(dt);
        }

        private void UpdateTerrainMapExtraction(float dt)
        {
            bool wasHolding = _extractHolding;
            _extractHolding = false;
            if (!BtrUpgrades.TerrainMapUnlocked) { _extractHold = 0f; HideExtractionCountdownUi(true); return; }
            if (_destroyed || _player == null || _extracting) { _extractHold = 0f; HideExtractionCountdownUi(true); return; }
            if (!Input.GetKey(_cfg.ExtractKey.Value))
            {
                _extractHold = 0f;
                HideExtractionCountdownUi(true);
                return;
            }
            if (!wasHolding) ShowExtractionCountdownUi();
            _extractHold += dt;
            _extractHolding = true;
            if (_extractHold >= BtrUpgrades.ExtractHoldSeconds)
            {
                _extractHold = 0f;
                _extractHolding = false;
                HideExtractionCountdownUi(true);
                BeginTerrainMapExtraction();
            }
        }

        private void ShowExtractionCountdownUi()
        {
            if (_extractionCountdownShown) return;
            _extractionCountdownShown = true;
            Log("terrain map: extraction countdown started");
        }

        private void HideExtractionCountdownUi(bool close)
        {
            if (!_extractionCountdownShown) return;
            _extractionCountdownShown = false;
        }

        private void BeginTerrainMapExtraction()
        {
            if (_extracting) return;
            _extracting = true;
            Log("terrain map: extraction requested");
            try { StartCoroutine(TerrainMapExtractionRoutine()); }
            catch (Exception e) { LogOnce("terrain-extract", e); _extracting = false; }
        }

        private IEnumerator TerrainMapExtractionRoutine()
        {
            var player = _player;
            if (player == null) { _extracting = false; yield break; }

            CommonAssets.Scripts.Game.EndByExitTrigerScenario scenario = null;
            EFT.Interactive.ExfiltrationPoint point = null;
            string exitName = "BTR";
            try { scenario = UnityEngine.Object.FindObjectOfType<CommonAssets.Scripts.Game.EndByExitTrigerScenario>(); } catch { }
            try
            {
                if (scenario != null && scenario._exitTriggers != null)
                {
                    float best = float.MaxValue;
                    for (int i = 0; i < scenario._exitTriggers.Length; i++)
                    {
                        var ep = scenario._exitTriggers[i];
                        if (ep == null) continue;
                        EFT.Interactive.EExfiltrationStatus st;
                        try { st = ep.Status; } catch { continue; }
                        if (st != EFT.Interactive.EExfiltrationStatus.RegularMode && st != EFT.Interactive.EExfiltrationStatus.AwaitsManualActivation) continue;
                        float d = (ep.transform.position - player.Position).sqrMagnitude;
                        if (d < best) { best = d; point = ep; }
                    }
                }
            }
            catch (Exception e) { Log("terrain map: exit point search failed: " + e.Message); }
            if (point != null)
            {
                try { if (point.Settings != null && !string.IsNullOrEmpty(point.Settings.Name)) exitName = point.Settings.Name; } catch { }
                try { scenario.StartExtraction(point, player); } catch (Exception e) { Log("terrain map: StartExtraction failed: " + e.Message); }
            }
            Log("terrain map: extracting via '" + exitName + "'");

            // Direct session stop: the same call the game itself uses to finish a raid as Survived
            // (also used by other SPT5 client extraction mods). Instant - no zone/timer involved.
            bool stopped = false;
            try
            {
                var abstractGame = Singleton<AbstractGame>.Instance;
                CommonAssets.Scripts.Game.EndByExitTrigerScenario.IGame ig = null;
                if (abstractGame != null && abstractGame is CommonAssets.Scripts.Game.EndByExitTrigerScenario.IGame)
                    ig = (CommonAssets.Scripts.Game.EndByExitTrigerScenario.IGame)(object)abstractGame;
                if (ig != null)
                {
                    ig.StopSession(player.ProfileId, ExitStatus.Survived, exitName);
                    stopped = true;
                    Log("terrain map: StopSession(Survived) requested");
                }
                else
                {
                    Log("terrain map: AbstractGame does not implement IGame");
                }
            }
            catch (Exception e) { Log("terrain map: StopSession failed: " + e.Message); }

            float t = 0f;
            while (t < 1.2f && _player != null && _mode == BtrMode.Occupied)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }

            if (!stopped && _player != null && _mode == BtrMode.Occupied && point != null)
            {
                Log("terrain map: StopSession unavailable - forcing point.Proceed");
                try { point.Proceed(_player, true); } catch (Exception e) { Log("terrain map: Proceed failed: " + e.Message); }
                float t2 = 0f;
                while (t2 < 1.0f && _player != null && _mode == BtrMode.Occupied)
                {
                    t2 += Time.unscaledDeltaTime;
                    yield return null;
                }
            }
            _extracting = false;
        }

        private void UpdateRepairSystem(float dt)
        {
            UpdateRepairLogic(dt);
            UpdateRepairSound();
        }

        private void UpdateRepairSound()
        {
            try
            {
                if (_repairHolding)
                {
                    if (_repairSource == null)
                    {
                        if (_repairClipCache == null) _repairClipCache = LoadOriginalClip("repair_loop.wav");
                        if (_repairClipCache == null) return;
                        var go = new GameObject("BtrRepairSound");
                        go.transform.SetParent(transform, false);
                        _repairSource = go.AddComponent<AudioSource>();
                        _repairSource.clip = _repairClipCache;
                        _repairSource.loop = true;
                        _repairSource.playOnAwake = false;
                        _repairSource.spatialBlend = 1f;
                        _repairSource.minDistance = 3f;
                        _repairSource.maxDistance = 25f;
                        _repairSource.rolloffMode = AudioRolloffMode.Linear;
                        _repairSource.dopplerLevel = 0f;
                        _repairSource.volume = 0.7f;
                    }
                    if (!_repairSource.isPlaying) _repairSource.Play();
                }
                else if (_repairSource != null && _repairSource.isPlaying)
                {
                    _repairSource.Stop();
                }
            }
            catch (Exception e) { LogOnce("repair-sound", e); }
        }

        private void UpdateRepairLogic(float dt)
        {
            if (_repairCooldown > 0f) _repairCooldown = Mathf.Max(0f, _repairCooldown - dt);
            _repairHolding = false;
            if (!BtrUpgrades.RepairUnlocked) { _repairHold = 0f; return; }
            if (_destroyed || _player == null) { _repairHold = 0f; return; }
            float maxHp = MaxVehicleHealth;
            if (_health >= maxHp - 0.5f || _repairCooldown > 0f) { _repairHold = 0f; return; }
            if (!Input.GetKey(_cfg.RepairKey.Value)) { _repairHold = 0f; return; }
            _repairHolding = true;
            _repairHold += dt;
            if (_repairHold >= BtrUpgrades.RepairHoldSeconds)
            {
                float before = _health;
                _health = Mathf.Min(maxHp, _health + maxHp * BtrUpgrades.RepairHealFraction);
                _repairHold = 0f;
                _repairHolding = false;
                _repairCooldown = BtrUpgrades.RepairCooldownSeconds;
                Log($"emergency repair: hull {before:0} -> {_health:0}");
            }
        }

        private void UpdateVehicleSystems(float dt, bool occupied, float throttle)
        {
            bool hardcore = IsHardcore;
            if (hardcore != _hardcoreLast)
            {
                _hardcoreLast = hardcore;
                ResetVehicleResources();
                Log(hardcore ? "hardcore mode enabled" : "hardcore mode disabled");
            }

            // Live-apply F12 changes to max health, fuel capacity and ammo limits.
            float hpMax = MaxVehicleHealth;
            if (!Mathf.Approximately(hpMax, _maxHealthLast))
            {
                if (!_destroyed) _health = _health >= _maxHealthLast - 0.01f ? hpMax : Mathf.Min(_health, hpMax);
                _maxHealthLast = hpMax;
            }
            float fuelMax = MaxFuelLiters;
            if (!Mathf.Approximately(fuelMax, _maxFuelLast))
            {
                _fuel = _fuel >= _maxFuelLast - 0.01f ? fuelMax : Mathf.Min(_fuel, fuelMax);
                _maxFuelLast = fuelMax;
            }
            int agsMax = _cfg != null ? Mathf.Max(0, _cfg.AgsAmmoLimit.Value) : 50;
            if (agsMax != _agsMaxLast)
            {
                _agsAmmo = _agsAmmo >= _agsMaxLast ? agsMax : Mathf.Min(_agsAmmo, agsMax);
                _agsMaxLast = agsMax;
            }
            int mgMax = _cfg != null ? Mathf.Max(0, _cfg.MgAmmoLimit.Value) : 500;
            if (mgMax != _mgMaxLast)
            {
                _mgAmmo = _mgAmmo >= _mgMaxLast ? mgMax : Mathf.Min(_mgAmmo, mgMax);
                _mgMaxLast = mgMax;
            }

            if (occupied && hardcore && !_destroyed && _fuel > 0f)
            {
                float speedNorm = Mathf.Clamp01(Mathf.Abs(_speed) / Mathf.Max(1f, MaxSpeedMps));
                float rate = 0.04f + 0.30f * speedNorm + 0.16f * Mathf.Abs(throttle);
                _fuel = Mathf.Max(0f, _fuel - rate * dt);
                if (_fuel <= 0f && !_fuelEmptyLogged)
                {
                    _fuelEmptyLogged = true;
                    Log("fuel depleted");
                }
            }
            ApplyEngineVolume();
            UpdateRearFireEffect();
            UpdateDestroyedExplosion();
        }

        private void ResetVehicleResources()
        {
            if (_wreckSkinApplied)
            {
                _wreckSkinApplied = false;
                try { ApplyBtrSkin(_cfg != null ? _cfg.Skin.Value : "Cleare", false); }
                catch (Exception e) { LogOnce("skin-restore", e); }
                ClearWreckClonedMaterials();
            }
            _health = MaxVehicleHealth;
            _fuel = MaxFuelLiters;
            _mgAmmo = Mathf.Max(0, _cfg != null ? _cfg.MgAmmoLimit.Value : 500);
            _agsAmmo = Mathf.Max(0, _cfg != null ? _cfg.AgsAmmoLimit.Value : 50);
            _maxHealthLast = MaxVehicleHealth;
            _maxFuelLast = MaxFuelLiters;
            _agsMaxLast = _agsAmmo;
            _mgMaxLast = _mgAmmo;
            _destroyed = false;
            _destroyedAtTime = -1f;
            _destroyedExplosionTriggered = false;
            _destroyedExplosionAtTime = -1f;
            _rearFireFadeLogged = false;
            _refuelActive = false;
            _fuelEmptyLogged = false;
            try { ApplyEngineVolume(); } catch { }
            UpdateRearFireEffect();
        }

        private void RefuelFromInventory(float dt)
        {
            if (_player == null || _destroyed || _fuel >= MaxFuelLiters - 0.01f) return;
            try
            {
                var controller = _player.InventoryController;
                var inv = controller != null ? controller.Inventory : null;
                var equipment = inv != null ? inv.Equipment : null;
                if (equipment == null) return;

                float wantUnits = Mathf.Min(MaxFuelLiters - _fuel, RefuelRateLitersPerSec * dt) / FuelPerResourceUnit;
                if (wantUnits <= 0.00001f) return;
                bool changed = false;
                foreach (var item in equipment.GetAllItems())
                {
                    if (item == null) continue;
                    string id = item.TemplateId.ToString();
                    if (!string.Equals(id, FuelTankTemplateId, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(id, JerrycanTemplateId, StringComparison.OrdinalIgnoreCase)) continue;
                    ResourceComponent res = null;
                    try { res = item.GetItemComponent<ResourceComponent>(); } catch { }
                    if (res == null || res.Value <= 0.001f) continue;
                    float take = Mathf.Min(res.Value, wantUnits);
                    if (take <= 0.00001f) continue;
                    res.Value -= take;
                    if (res.Value < 0.0001f) res.Value = 0f;
                    _fuel = Mathf.Min(MaxFuelLiters, _fuel + take * FuelPerResourceUnit);
                    wantUnits -= take;
                    changed = true;
                    _refuelActive = true;
                    try { item.RaiseRefreshEvent(false, false); } catch { }
                    if (wantUnits <= 0.00001f || _fuel >= MaxFuelLiters - 0.01f) break;
                }
                if (changed)
                {
                    _fuelEmptyLogged = false;
                    try { controller.ReportProfileUpdate(); } catch { }
                }
            }
            catch (Exception e) { LogOnce("refuel", e); }
        }

        internal void ApplyBallisticDamage(float rawDamage, float penetrationPower)
        {
            if (rawDamage <= 0f || _destroyed) return;
            // Class 5 protection: rounds with penetration at or below the class 5 threshold are immune.
            if (penetrationPower <= BtrArmorPenThreshold) return;
            ApplyVehicleDamage(rawDamage * BallisticDamageScale, "ballistic");
        }

        internal void OnWorldExplosion(Vector3 explosionPosition, IExplosiveItem item, int throwerRaidId)
        {
            if (_destroyed || item == null) return;
            // Ignore explosions caused by the BTR gunner's own weapon.
            int ownerRaidId = _player != null ? _player.RaidId : 0;
            if (ownerRaidId == 0)
            {
                try { var main = Singleton<GameWorld>.Instance != null ? Singleton<GameWorld>.Instance.MainPlayer : null; if (main != null) ownerRaidId = main.RaidId; } catch { }
            }
            // Ignore explosions caused by the BTR gunner's own weapon: only while the player is actually
            // seated in the BTR. When the player is on foot, their own grenades must be able to hurt the hull.
            if (_mode == BtrMode.Occupied && ownerRaidId != 0 && throwerRaidId != 0 && throwerRaidId == ownerRaidId) return;
            float maxDist = item.MaxExplosionDistance;
            if (maxDist <= 0.01f) return;
            float minDist = item.MinExplosionDistance;
            Vector3 local = transform.InverseTransformPoint(explosionPosition);
            Vector3 closest = new Vector3(
                Mathf.Clamp(local.x, -HullHalfWidth, HullHalfWidth),
                Mathf.Clamp(local.y, HullCenterY - HullHalfHeight, HullCenterY + HullHalfHeight),
                Mathf.Clamp(local.z, HullCenterZ - HullHalfLength, HullCenterZ + HullHalfLength));
            float dist = Vector3.Distance(local, closest);
            if (dist >= maxDist) return;
            float t = minDist >= maxDist
                ? Mathf.Clamp01(1f - dist / maxDist)
                : Mathf.InverseLerp(maxDist, minDist, dist);
            float strength = item.GetStrength;
            if (strength <= 0f) strength = maxDist * 12f;
            float damage = strength * Mathf.Clamp01(t) * ExplosionDamageScale;
            if (damage <= 0f) return;
            if (Time.time - _lastExplosionDamageTime < 0.05f) return;
            _lastExplosionDamageTime = Time.time;
            Log($"explosion hit: dist={dist:0.0} max={maxDist:0.0} strength={strength:0} -> damage={damage:0}");
            ApplyVehicleDamage(damage, "explosion");
        }

        internal void OnSeatedExplosionDamage(float damage)
        {
            if (_destroyed || damage <= 0f) return;
            if (Time.time - _lastExplosionDamageTime < 0.08f) return;
            _lastExplosionDamageTime = Time.time;
            ApplyVehicleDamage(damage * 2.2f, "mine");
        }

        private void ApplyVehicleDamage(float amount, string source)
        {
            if (amount <= 0f || _destroyed || !IsHardcore) return;
            _health = Mathf.Max(0f, _health - amount);
            if (_cfg != null && _cfg.VerboseLog.Value)
                Log($"damage {amount:0} ({source}) -> hull {_health:0}/{MaxVehicleHealth:0}");
            else if (source == "explosion" || source == "mine")
                Log($"hull {_health:0}/{MaxVehicleHealth:0} after {source} damage {amount:0}");
            if (_health <= 0f) DestroyVehicle();
        }

        private void DestroyVehicle()
        {
            if (_destroyed) return;
            _destroyed = true;
            _health = 0f;
            _speed = 0f;
            _refuelActive = false;
            try { _view.CurrentSpeed = 0f; } catch { }
            try { StopGunSounds(); } catch { }
            try { SetLightsEnabled(false); } catch { }
            try { ApplyEngineVolume(); } catch { }
            _destroyedAtTime = Time.time;
            _destroyedExplosionTriggered = false;
            _destroyedExplosionAtTime = -1f;
            _rearFireFadeLogged = false;
            _wreckSkinApplied = false;
            Log("vehicle destroyed");
        }

        private void UpdateDestroyedExplosion()
        {
            if (!_destroyed || _destroyedExplosionTriggered || _destroyedAtTime < 0f) return;
            if (Time.time - _destroyedAtTime < DestroyedExplosionDelay) return;
            _destroyedExplosionTriggered = true;
            _destroyedExplosionAtTime = Time.time;
            try { _wreckSkinApplied = ApplyBtrSkin("HeavyDirt", true); } catch (Exception e) { LogOnce("wreck-skin", e); }
            try { RemoveExhaustSmoke(); } catch (Exception e) { LogOnce("exhaust-remove", e); }
            Log("destroyed 20s countdown finished: starting rocket explosion");
            try { StartCoroutine(DestroyedExplosionRoutine()); }
            catch (Exception e) { LogOnce("destroyed-explosion-start", e); }
            try { KillSeatedPlayerByFinalExplosion(); } catch (Exception e) { LogOnce("destroyed-explosion-kill", e); }
        }

        private void KillSeatedPlayerByFinalExplosion()
        {
            if (_mode != BtrMode.Occupied || _player == null) return;
            if (_player.BtrState != EPlayerBtrState.Inside) return;
            var hc = _player.ActiveHealthController;
            if (hc == null || !hc.IsAlive) return;
            try { RestorePlayerProtection(); } catch { }
            hc.Kill(EDamageType.Explosion);
            Log("seated player killed by destruction explosion (did not exit in time)");
        }

        private bool ApplyBtrSkin(string skinName, bool darken)
        {
            try
            {
                string resolved = string.IsNullOrEmpty(skinName) ? "Cleare" : skinName.Trim();
                // Wrecks always use the dirty donor variant (not the garage-selected appearance);
                // the normal (non-darken) path restores the garage-selected skin.
                GameObject prefab = darken ? LoadVariantPrefabByName(resolved) : BtrDrivableManager.LoadPrefab(ref resolved);
                if (prefab == null)
                {
                    Log("skin prefab not found: " + skinName);
                    return false;
                }
                var donorRenderers = new Dictionary<string, Renderer>(StringComparer.Ordinal);
                foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    string key = SkinRelativePath(prefab.transform, r.transform);
                    if (!donorRenderers.ContainsKey(key)) donorRenderers[key] = r;
                }
                var donorMeshes = new Dictionary<string, Mesh>(StringComparer.Ordinal);
                foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf == null || mf.sharedMesh == null) continue;
                    string key = SkinRelativePath(prefab.transform, mf.transform);
                    if (!donorMeshes.ContainsKey(key)) donorMeshes[key] = mf.sharedMesh;
                }
                var clonedForThisCall = new Dictionary<Material, Material>();
                var darkenedTextures = new Dictionary<Texture, Texture>();
                int darkenedProps = 0;
                int renderers = 0;
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    string key = SkinRelativePath(transform, r.transform);
                    if (!donorRenderers.TryGetValue(key, out Renderer donor) || donor == null) continue;
                    Material[] mats = donor.sharedMaterials;
                    if (mats == null || mats.Length == 0) continue;
                    if (darken)
                    {
                        var outMats = new Material[mats.Length];
                        for (int i = 0; i < mats.Length; i++)
                        {
                            Material src = mats[i];
                            if (src == null) continue;
                            if (!clonedForThisCall.TryGetValue(src, out Material clone) || clone == null)
                            {
                                clone = new Material(src);
                                clone.name = src.name + "_BtrWreck";
                                darkenedProps += DarkenWreckMaterial(clone, src, darkenedTextures);
                                clonedForThisCall[src] = clone;
                                _wreckClonedMaterials.Add(clone);
                            }
                            outMats[i] = clone;
                        }
                        r.sharedMaterials = outMats;
                    }
                    else
                    {
                        r.sharedMaterials = mats;
                    }
                    renderers++;
                }
                int meshes = 0;
                foreach (var mf in GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf == null) continue;
                    string key = SkinRelativePath(transform, mf.transform);
                    if (!donorMeshes.TryGetValue(key, out Mesh mesh) || mesh == null) continue;
                    mf.sharedMesh = mesh;
                    meshes++;
                }
                Log($"skin applied: {resolved} renderers={renderers} meshes={meshes} darken={darken} clones={clonedForThisCall.Count} texClones={darkenedTextures.Count} colorProps={darkenedProps}");
                return renderers > 0;
            }
            catch (Exception e)
            {
                LogOnce("skin-swap", e);
                return false;
            }
        }

        private static GameObject LoadVariantPrefabByName(string name)
        {
            string[] known = { name, "HeavyDirt", "Dirt", "Cleare" };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < known.Length; i++)
            {
                string k = known[i];
                if (string.IsNullOrEmpty(k) || !seen.Add(k)) continue;
                try
                {
                    var p = Resources.Load<GameObject>("BTRTemplates/Client/BTRView/Variants/" + k + "/BTRView" + k);
                    if (p != null) return p;
                }
                catch { }
            }
            return null;
        }

        private int DarkenWreckMaterial(Material clone, Material src, Dictionary<Texture, Texture> texCache)
        {
            if (clone == null) return 0;
            int count = 0;
            // Colour-property darkening only. Cloning + darkening the 2K albedo textures with a per-pixel
            // loop on the explosion frame caused a multi-second stall, so textures are left untouched.
            string[] props = { "_Color", "_BaseTintColor", "_BaseColor", "_MainColor", "_TintColor", "_Tint", "_MainTint" };
            for (int i = 0; i < props.Length; i++)
            {
                try
                {
                    if (!clone.HasProperty(props[i])) continue;
                    Color c = clone.GetColor(props[i]);
                    c.r *= WreckSkinDarken;
                    c.g *= WreckSkinDarken;
                    c.b *= WreckSkinDarken;
                    clone.SetColor(props[i], c);
                    count++;
                }
                catch { }
            }
            return count;
        }

        private static Texture2D CreateDarkenedTexture(Texture src, float factor)
        {
            if (src == null) return null;
            RenderTexture rt = null;
            Texture2D tex = null;
            RenderTexture prev = RenderTexture.active;
            try
            {
                int w = Mathf.Clamp(src.width, 1, 2048);
                int h = Mathf.Clamp(src.height, 1, 2048);
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                tex = new Texture2D(w, h, TextureFormat.RGBA32, true, false);
                tex.ReadPixels(new Rect(0f, 0f, w, h), 0, 0, false);
                Color32[] px = tex.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                {
                    Color32 c = px[i];
                    c.r = (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * factor), 0, 255);
                    c.g = (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * factor), 0, 255);
                    c.b = (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * factor), 0, 255);
                    px[i] = c;
                }
                tex.SetPixels32(px);
                tex.Apply(true, false);
                tex.wrapMode = src.wrapMode;
                tex.filterMode = src.filterMode;
                tex.anisoLevel = src.anisoLevel;
                tex.name = src.name + "_BtrDark";
                return tex;
            }
            catch (Exception e)
            {
                BtrDrivablePlugin.LogOnce("wreck-tex", e);
                if (tex != null) Destroy(tex);
                return null;
            }
            finally
            {
                RenderTexture.active = prev;
                if (rt != null) RenderTexture.ReleaseTemporary(rt);
            }
        }

        private void ClearWreckClonedMaterials()
        {
            for (int i = 0; i < _wreckClonedMaterials.Count; i++)
            {
                var m = _wreckClonedMaterials[i];
                if (m != null) Destroy(m);
            }
            _wreckClonedMaterials.Clear();
            for (int i = 0; i < _wreckClonedTextures.Count; i++)
            {
                var t = _wreckClonedTextures[i];
                if (t != null) Destroy(t);
            }
            _wreckClonedTextures.Clear();
        }

        private void RemoveExhaustSmoke()
        {
            int removed = 0;
            try
            {
                var controllers = GetComponentsInChildren<BTRExhaustSmokeController>(true);
                for (int i = 0; i < controllers.Length; i++)
                    if (controllers[i] != null) controllers[i].enabled = false;
            }
            catch { }
            try
            {
                var systems = GetComponentsInChildren<ParticleSystem>(true);
                for (int i = 0; i < systems.Length; i++)
                {
                    var ps = systems[i];
                    if (ps == null) continue;
                    bool isExhaust = false;
                    Transform t = ps.transform;
                    for (int depth = 0; t != null && t != transform && depth < 4; depth++, t = t.parent)
                    {
                        string n = t.name ?? string.Empty;
                        if (n.IndexOf("Exhause", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            n.IndexOf("Exhaust", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            isExhaust = true;
                            break;
                        }
                    }
                    if (!isExhaust) continue;
                    try { ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); } catch { }
                    if (ps.gameObject != null)
                    {
                        Destroy(ps.gameObject);
                        removed++;
                    }
                }
            }
            catch (Exception e) { LogOnce("exhaust-remove-scan", e); }
            Log("exhaust smoke removed after explosion: " + removed);
        }

        private static string SkinRelativePath(Transform root, Transform node)
        {
            if (root == null || node == null) return string.Empty;
            var parts = new List<string>();
            Transform cur = node;
            while (cur != null && cur != root)
            {
                parts.Add(cur.name);
                cur = cur.parent;
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        private RocketSettings EnsureRocketExplosionSettings()
        {
            if (_rocketExplosionPrefabSettings != null) return _rocketExplosionPrefabSettings;
            if (_rocketExplosionSettingsTried) return null;
            _rocketExplosionSettingsTried = true;
            try
            {
                const string bundleKey = "assets/content/items/ammo/patrons/patron_725.bundle";
                GameObject prefab = null;
                if (!TryGetEasyAsset(bundleKey, "patron_725", out prefab))
                    TryGetEasyAsset(bundleKey, null, out prefab);
                if (prefab == null && _rocketExplosionBundle == null)
                {
                    try
                    {
                        var loaded = AssetBundle.GetAllLoadedAssetBundles();
                        if (loaded != null)
                        {
                            foreach (var b in loaded)
                            {
                                if (b == null) continue;
                                if ((b.name ?? string.Empty).IndexOf("patron_725", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    _rocketExplosionBundle = b;
                                    break;
                                }
                            }
                        }
                    }
                    catch { }
                }
                if (prefab == null && _rocketExplosionBundle == null)
                {
                    string full = Path.Combine(Application.dataPath, "StreamingAssets", "Windows", bundleKey);
                    if (File.Exists(full)) _rocketExplosionBundle = AssetBundle.LoadFromFile(full);
                }
                if (prefab == null && _rocketExplosionBundle != null)
                {
                    foreach (var go in LoadBundleAssets<GameObject>(_rocketExplosionBundle))
                    {
                        if (go == null) continue;
                        if (go.GetComponentInChildren<RocketSettings>(true) != null) { prefab = go; break; }
                    }
                }
                if (prefab != null)
                    _rocketExplosionPrefabSettings = prefab.GetComponentInChildren<RocketSettings>(true);
                if (_rocketExplosionPrefabSettings != null)
                {
                    var rs = _rocketExplosionPrefabSettings;
                    Log($"rocket explosion settings loaded: mat={(rs.ExplosionParticleMaterial != null)} gradient={(rs.ThermalGradient != null)} sound={(rs.ExplosionSoundBank != null)}");
                }
                else Log("rocket explosion settings NOT FOUND (patron_725 prefab)");
            }
            catch (Exception e) { LogOnce("rocket-settings", e); }
            return _rocketExplosionPrefabSettings;
        }

        private IEnumerator DestroyedExplosionRoutine()
        {
            Vector3 center = transform.TransformPoint(new Vector3(0f, HullCenterY, HullCenterZ));
            ExplosionModel model = null;
            RocketSoundPlayer sound = null;
            try
            {
                var world = Singleton<GameWorld>.Instance;
                IPlayer owner = _player != null ? (IPlayer)_player : (world != null ? world.MainPlayer : null);
                RocketSettings rocketSettings = EnsureRocketExplosionSettings();
                var factory = Singleton<ItemFactory>.Instance;
                if (factory != null)
                {
                    if (_rocketExplosionAmmoItem == null)
                        _rocketExplosionAmmoItem = factory.CreateItem(MongoID.Generate(), RocketAmmoTemplateId, null);
                    if (_rocketExplosionWeaponItem == null)
                        _rocketExplosionWeaponItem = factory.CreateItem(MongoID.Generate(), RocketLauncherTemplateId, null);
                }
                Rocket rocketAmmo = _rocketExplosionAmmoItem as Rocket;
                Weapon rocketWeapon = _rocketExplosionWeaponItem as Weapon;
                if (owner != null && rocketAmmo != null && rocketWeapon != null && rocketSettings != null &&
                    rocketSettings.ExplosionParticleMaterial != null)
                {
                    model = new ExplosionModel();
                    model.Initialize(rocketWeapon, owner, rocketAmmo.ExplosionSettings, rocketSettings.ExplosionParticleMaterial, rocketSettings.ThermalGradient);
                    try
                    {
                        // Let the blast pass through the BTR's own colliders (the epicentre is inside the hull) while keeping game collision handling for everything else.
                        model._explosionPropagation.OnColliderDetectedEvent -= model._collidersHandler.HandleCollider;
                        model._explosionPropagation.OnColliderDetectedEvent += (collider, unit) =>
                            collider != null && collider.transform.IsChildOf(transform) ? true : model._collidersHandler.HandleCollider(collider, unit);
                    }
                    catch (Exception e) { LogOnce("rocket-explosion-filter", e); }
                    sound = new RocketSoundPlayer();
                    sound.Initialize(rocketSettings, transform);
                    _activeRocketExplosion = model;
                    _activeRocketSound = sound;
                    Log("destroyed explosion: RShG-2 model ready at " + center);
                }
                else
                {
                    Log($"destroyed explosion: RShG-2 assets unavailable (owner={owner != null} ammo={rocketAmmo != null} weapon={rocketWeapon != null} settings={rocketSettings != null} mat={(rocketSettings != null && rocketSettings.ExplosionParticleMaterial != null)})");
                }
            }
            catch (Exception e)
            {
                LogOnce("rocket-explosion-init", e);
                model = null;
                sound = null;
            }

            if (model != null)
            {
                if (sound != null)
                {
                    try { sound.PlayExplosionSound(center); }
                    catch (Exception e) { LogOnce("rocket-explosion-sound", e); }
                }
                yield return StartCoroutine(model.Explode(center));
                yield return new WaitForSeconds(sound != null ? 6f : 0.1f);
            }
            else
            {
                try { Singleton<Il2CppSystems.Effects.Effects>.Instance.EmitGrenade("smallgrenade_expl", center, Vector3.up); }
                catch (Exception e) { LogOnce("rocket-explosion-fallback", e); }
                yield return new WaitForSeconds(0.1f);
            }

            try { if (sound != null) sound.Release(); } catch { }
            try { if (model != null) model.Dispose(); } catch { }
            if (ReferenceEquals(_activeRocketSound, sound)) _activeRocketSound = null;
            if (ReferenceEquals(_activeRocketExplosion, model)) _activeRocketExplosion = null;
            Log("destroyed explosion finished");
        }

        private void UpdateRearFireEffect()
        {
            bool burning = IsHardcore && _health < MaxVehicleHealth * RearFireHealthThreshold;
            float fade = 1f;
            if (burning && _destroyedExplosionTriggered && _destroyedExplosionAtTime >= 0f)
            {
                float sinceExplosion = Time.time - _destroyedExplosionAtTime - PostExplosionFireFadeDelay;
                if (sinceExplosion >= PostExplosionFireFadeDuration)
                {
                    burning = false;
                }
                else if (sinceExplosion > 0f)
                {
                    if (!_rearFireFadeLogged)
                    {
                        _rearFireFadeLogged = true;
                        Log("rear fire fade started (30s after destruction explosion)");
                    }
                    fade = 1f - Mathf.Clamp01(sinceExplosion / PostExplosionFireFadeDuration);
                }
            }
            if (burning && _rearFireRoot == null)
            {
                try { _rearFireRoot = CreateRearFireEffect(); } catch (Exception e) { LogOnce("rear-fire", e); }
            }
            if (_rearFireRoot == null) return;
            if (burning)
            {
                if (!_rearFireActive)
                {
                    _rearFireActive = true;
                    try { _rearFireRoot.gameObject.SetActive(true); } catch { }
                    SetRearFireEmitting(true);
                    try { if (_burnSource != null && !_burnSource.isPlaying) _burnSource.Play(); } catch { }
                    Log("rear fire enabled");
                }
                _rearFireFadeOutStart = -1f;
            }
            else
            {
                if (_rearFireActive)
                {
                    // Repaired above the threshold: fade the fire out smoothly instead of cutting it.
                    _rearFireActive = false;
                    _rearFireFadeOutStart = Time.time;
                    SetRearFireEmitting(false);
                    Log("rear fire fading out");
                }
                if (_rearFireFadeOutStart < 0f)
                {
                    try { if (_rearFireRoot.gameObject.activeSelf) _rearFireRoot.gameObject.SetActive(false); } catch { }
                    return;
                }
                float fadeT = Mathf.Clamp01((Time.time - _rearFireFadeOutStart) / RearFireFadeOutSeconds);
                fade *= 1f - fadeT;
                if (fadeT >= 1f)
                {
                    _rearFireFadeOutStart = -1f;
                    try { _rearFireRoot.gameObject.SetActive(false); } catch { }
                    try { if (_burnSource != null) _burnSource.Stop(); } catch { }
                    Log("rear fire disabled");
                    return;
                }
            }

            float missing2 = Mathf.Clamp01(1f - _health / (MaxVehicleHealth * RearFireHealthThreshold));
            float sizeScale = Mathf.Lerp(1f, RearFireMaxScale, missing2) * fade;
            _rearFireRoot.localScale = new Vector3(sizeScale, sizeScale, sizeScale);
            if (_rearFireLight != null)
            {
                float n = Mathf.PerlinNoise(Time.time * 9f, 3.7f);
                _rearFireLight.range = (9f + 5f * missing2) * Mathf.Max(0.1f, fade);
                _rearFireLight.intensity = (1.8f + n * 1.4f) * (0.85f + 0.55f * missing2) * fade;
            }
            if (_burnSource != null)
            {
                _burnSource.volume = Mathf.Clamp01((0.45f + 0.4f * missing2) * fade);
                _burnSource.pitch = 0.95f + 0.1f * missing2;
            }
            UpdateRearFireFade();
        }

        private void SetRearFireEmitting(bool on)
        {
            var systems = _rearFireSystems;
            if (systems == null) return;
            for (int i = 0; i < systems.Length; i++)
            {
                var ps = systems[i];
                if (ps == null) continue;
                try
                {
                    var em = ps.emission;
                    em.enabled = on;
                    if (on) ps.Play(true);
                }
                catch { }
            }
        }

        private void UpdateRearFireFade()
        {
            var systems = _rearFireSystems;
            if (systems == null || systems.Length == 0) return;
            for (int s = 0; s < systems.Length; s++)
            {
                var ps = systems[s];
                if (ps == null || !ps.gameObject.activeInHierarchy) continue;
                try
                {
                    int cap = Mathf.Max(16, ps.main.maxParticles + 8);
                    if (_fireFadeBuf == null || _fireFadeBuf.Length < cap)
                        _fireFadeBuf = new Il2CppStructArray<ParticleSystem.Particle>(Mathf.Max(cap, 160));
                    int n = ps.GetParticles(_fireFadeBuf, _fireFadeBuf.Length);
                    if (n <= 0) continue;
                    float baseA = _rearFireBaseAlpha != null && s < _rearFireBaseAlpha.Length ? _rearFireBaseAlpha[s] : 0.8f;
                    for (int i = 0; i < n; i++)
                    {
                        var p = _fireFadeBuf[i];
                        float life = Mathf.Max(0.001f, p.startLifetime);
                        float t = 1f - Mathf.Clamp01(p.remainingLifetime / life); // 0 = just born, 1 = about to die
                        float fadeIn = Mathf.Clamp01(t / 0.12f);
                        float fadeOut = Mathf.Clamp01((1f - t) / 0.6f);
                        float a = Mathf.Clamp01(fadeIn * fadeOut);
                        a = a * a * (3f - 2f * a); // smoothstep for a soft fade
                        var c = p.startColor;
                        c.a = (byte)Mathf.Clamp(Mathf.RoundToInt(255f * baseA * a), 0, 255);
                        p.startColor = c;
                        _fireFadeBuf[i] = p;
                    }
                    ps.SetParticles(_fireFadeBuf, n);
                }
                catch { }
            }
        }

        private Transform CreateRearFireEffect()
        {
            var rootGo = new GameObject("BtrDrivable_RearFire");
            rootGo.transform.SetParent(transform, false);
            // Root sits inside the hull at the rear; the flames lick out over the rear deck.
            rootGo.transform.localPosition = new Vector3(0f, 1.9f, -2.3f);
            rootGo.transform.localRotation = Quaternion.identity;

            Texture2D fireTex = _fireballTexCache != null ? _fireballTexCache : LoadEmbeddedTexture("fireball.png");
            Texture2D smokeTex = _fireSmokeTexCache != null ? _fireSmokeTexCache : LoadEmbeddedTexture("fire_smoke.png");
            // Fewer, bigger emitters kept tight at the rear deck.
            CreateFlameEmitter(rootGo.transform, new Vector3(-0.36f, 0f, 0.3f), 8f, 2.4f, 3.8f, fireTex);
            CreateFlameEmitter(rootGo.transform, new Vector3(0.36f, -0.02f, -0.25f), 8f, 2.0f, 3.2f, fireTex);
            CreateSmokeEmitter(rootGo.transform, new Vector3(0f, 0.15f, 0f), 4f, smokeTex);
            _rearFireSystems = rootGo.GetComponentsInChildren<ParticleSystem>(true);
            _rearFireBaseAlpha = new float[_rearFireSystems != null ? _rearFireSystems.Length : 0];
            for (int si = 0; si < _rearFireBaseAlpha.Length; si++)
            {
                var sps = _rearFireSystems[si];
                string snm = sps != null ? (sps.name ?? string.Empty) : string.Empty;
                _rearFireBaseAlpha[si] = snm.StartsWith("Smoke", StringComparison.OrdinalIgnoreCase) ? 0.42f : 0.82f;
            }

            var lightGo = new GameObject("RearFireLight");
            lightGo.transform.SetParent(rootGo.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1f, 0.45f, 0.14f, 1f);
            l.range = 9f;
            l.intensity = 2.2f;
            l.shadows = LightShadows.None;
            _rearFireLight = l;

            var sndGo = new GameObject("RearFireSound");
            sndGo.transform.SetParent(rootGo.transform, false);
            sndGo.transform.localPosition = new Vector3(0f, 0.2f, 0f);
            _burnSource = sndGo.AddComponent<AudioSource>();
            _burnSource.clip = _burningLoopClipCache != null ? _burningLoopClipCache : LoadOriginalClip("burning_loop.wav");
            _burnSource.loop = true;
            _burnSource.playOnAwake = false;
            _burnSource.spatialBlend = 1f;
            _burnSource.minDistance = 3f;
            _burnSource.maxDistance = 25f;
            _burnSource.rolloffMode = AudioRolloffMode.Linear;
            _burnSource.dopplerLevel = 0f;
            _burnSource.volume = 0.5f;
            Log("rear fire effect created");
            return rootGo.transform;
        }

        private static Texture2D LoadEmbeddedTexture(string fileName)
        {
            try
            {
                var asm = typeof(DrivableBtr).Assembly;
                Stream st = null;
                try { st = asm.GetManifestResourceStream("BtrDrivable.textures." + fileName); } catch { }
                if (st == null)
                {
                    try
                    {
                        foreach (var rn in asm.GetManifestResourceNames())
                        {
                            if (rn.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
                            {
                                st = asm.GetManifestResourceStream(rn);
                                break;
                            }
                        }
                    }
                    catch { }
                }
                if (st == null) return null;
                using (st)
                {
                    using (var ms = new MemoryStream())
                    {
                        st.CopyTo(ms);
                        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                        if (!tex.LoadImage(new Il2CppStructArray<byte>(ms.ToArray())))
                        {
                            UnityEngine.Object.Destroy(tex);
                            return null;
                        }
                        tex.wrapMode = TextureWrapMode.Clamp;
                        tex.filterMode = FilterMode.Bilinear;
                        return tex;
                    }
                }
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("fire-tex-" + fileName, e); return null; }
        }

        private static Shader FindParticleShader(bool additive)
        {
            string[] names = additive
                ? new[] { "Legacy Shaders/Particles/Additive", "Mobile/Particles/Additive", "Sprites/Default", "UI/Default" }
                : new[] { "Sprites/Default", "Legacy Shaders/Particles/Alpha Blended", "UI/Default" };
            for (int i = 0; i < names.Length; i++)
            {
                Shader s = null;
                try { s = Shader.Find(names[i]); } catch { }
                if (s != null && s.name != "Hidden/InternalErrorShader") return s;
            }
            return null;
        }

        private static Texture2D ExtractSheetFrame(Texture2D sheet, int cols, int rows, int col, int row)
        {
            try
            {
                if (sheet == null || cols <= 0 || rows <= 0) return sheet;
                int w = sheet.width / cols;
                int h = sheet.height / rows;
                if (w <= 0 || h <= 0) return sheet;
                var px = sheet.GetPixels(col * w, row * h, w, h, 0);
                var frame = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                frame.SetPixels(0, 0, w, h, px);
                frame.Apply(false, false);
                frame.wrapMode = TextureWrapMode.Clamp;
                frame.filterMode = FilterMode.Bilinear;
                return frame;
            }
            catch { return sheet; }
        }

        private static void CreateFlameEmitter(Transform parent, Vector3 localPos, float rate, float sizeMin, float sizeMax, Texture2D tex)
        {
            if (tex == null) return;
            Shader shader = FindParticleShader(true);
            if (shader == null) return;
            Texture2D frameTex = ExtractSheetFrame(tex, 8, 6, 3, 2);
            var go = new GameObject("FlameEmitter");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.duration = 5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f);
            main.startColor = new Color(1f, 0.72f, 0.36f, 0.82f);
            main.gravityModifier = -0.015f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 70;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = rate;

            var r = go.GetComponent<ParticleSystemRenderer>();
            if (r != null)
            {
                r.renderMode = ParticleSystemRenderMode.Billboard;
                var mat = new Material(shader);
                mat.mainTexture = frameTex;
                r.material = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sortingFudge = 2f;
            }
            ps.Play(true);
        }

        private static void CreateSmokeEmitter(Transform parent, Vector3 localPos, float rate, Texture2D tex)
        {
            if (tex == null) return;
            Shader shader = FindParticleShader(false);
            if (shader == null) return;
            var go = new GameObject("SmokeEmitter");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.playOnAwake = true;
            main.duration = 5f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(2.0f, 3.2f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f);
            main.startColor = new Color(0.16f, 0.15f, 0.14f, 0.42f);
            main.gravityModifier = -0.02f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 22;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = rate;

            var r = go.GetComponent<ParticleSystemRenderer>();
            if (r != null)
            {
                r.renderMode = ParticleSystemRenderMode.Billboard;
                var mat = new Material(shader);
                mat.mainTexture = tex;
                r.material = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sortingFudge = 1f;
            }
            ps.Play(true);
        }

        private void CycleVisionMode()
        {
            bool hasNv = BtrUpgrades.NightVisionUnlocked;
            bool hasThermal = BtrUpgrades.ThermalUnlocked;
            if (!hasNv && !hasThermal)
            {
                Log("vision denied: night vision / thermal upgrades not installed");
                return;
            }
            int next = _visionMode;
            for (int i = 0; i < 3; i++)
            {
                next = (next + 1) % 3;
                if (next == 1 && !hasNv) continue;
                if (next == 2 && !hasThermal) continue;
                break;
            }
            SetVisionMode(next);
        }



        private void CaptureVisionBaseline(Player p)
        {
            _preBtrNvActive = false;
            _preBtrThermalActive = false;
            _visionSnapValid = false;
            try
            {
                var cm = CameraManager.Instance;
                if (cm == null) return;
                var nv = GetNightVision(cm);
                if (nv != null) _preBtrNvActive = nv.On;
                var tv = GetThermalVision(cm);
                if (tv != null) _preBtrThermalActive = tv.On;
                _visionSnapValid = true;
            }
            catch (Exception e) { LogOnce("vision-capture", e); }
        }
        private void RestoreVisionBaseline(Player p)
        {
            _visionMode = 0;
            try
            {
                var cm = CameraManager.Instance;
                var nv = GetNightVision(cm);
                var tv = GetThermalVision(cm);
                if (nv != null) SetNightImmediate(nv, _preBtrNvActive);
                if (tv != null) SetThermalImmediate(tv, _preBtrThermalActive);
            }
            catch (Exception e) { LogOnce("vision-restore", e); }
            _visionSnapValid = false;
            _preBtrNvActive = false;
            _preBtrThermalActive = false;
        }

        private static IThermalVisionComponentTemplate GetT7ThermalTemplate()
        {
            if (_t7Template != null) return _t7Template;
            if (_t7TemplateTried) return _t7Template;
            _t7TemplateTried = true;
            try
            {
                var factory = Singleton<ItemFactory>.Instance;
                if (factory == null) return null;
                var item = factory.CreateItem(MongoID.Generate(), "5c110624d174af029e69734c", null);
                var comp = item != null ? item.GetItemComponent<ThermalVisionComponent>() : null;
                if (comp != null) _t7Template = comp.Template;
            }
            catch { }
            return _t7Template;
        }

        private static void SelectThermalPalette(ThermalVisionUtilities util, ThermalVisionComponent.SelectablePalette preferred)
        {
            if (util == null || util.RampTexPalletteConnectors == null || util.RampTexPalletteConnectors.Count == 0) return;
            var wanted = preferred;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                for (int i = 0; i < util.RampTexPalletteConnectors.Count; i++)
                {
                    var conn = util.RampTexPalletteConnectors[i];
                    if (conn != null && conn.SelectablePalette == wanted)
                    {
                        util.CurrentRampPalette = wanted;
                        return;
                    }
                }
                if (attempt == 0) wanted = ThermalVisionComponent.SelectablePalette.BlackHot;
                else if (attempt == 1) wanted = ThermalVisionComponent.SelectablePalette.WhiteHot;
            }
            util.CurrentRampPalette = util.RampTexPalletteConnectors[0].SelectablePalette;
        }

        private void SetVisionMode(int mode)
        {
            int clamped = Mathf.Clamp(mode, 0, 2);
            if (clamped == 1 && !BtrUpgrades.NightVisionUnlocked) clamped = 0;
            if (clamped == 2 && !BtrUpgrades.ThermalUnlocked) clamped = 0;
            _visionMode = clamped;
            RefreshVisionForScope();
            Log("vision mode: " + (_visionMode == 0 ? "off" : (_visionMode == 1 ? "night vision" : "thermal")));
        }

        private void RefreshVisionForScope()
        {
            // Night vision and thermal only take effect while the scope view is active.
            ApplyVisionEffects(_scopeViewActive ? _visionMode : 0);
        }

        private void ApplyVisionEffects(int effectMode)
        {
            int mode = Mathf.Clamp(effectMode, 0, 2);
            bool wantNv = mode == 1;
            bool wantThermal = mode == 2;
            try
            {
                var cm = CameraManager.Instance;
                if (cm == null) return;

                var nv = GetNightVision(cm);
                var tv = GetThermalVision(cm);
                if (!_visionDiagLogged)
                {
                    _visionDiagLogged = true;
                    try { Log($"vision diag: effectMode={mode} nv={(nv != null)} tv={(tv != null)} fx={(cm.EffectsController != null)}"); } catch { }
                }

                if (nv != null)
                {
                    if (wantNv)
                    {
                        try
                        {
                            var tpl = GetNightVisionTemplate();
                            if (tpl != null) nv.ApplyTemplate(tpl);
                        }
                        catch (Exception e) { LogOnce("nv-template", e); }
                        try { SetNightImmediate(nv, true); } catch (Exception e) { LogOnce("nv-switch", e); }
                    }
                    else
                    {
                        try { SetNightImmediate(nv, false); } catch { }
                    }
                }

                if (tv != null)
                {
                    if (wantThermal)
                    {
                        try
                        {
                            var t7 = GetT7ThermalTemplate();
                            if (t7 != null) tv.ApplyTemplate(t7);
                        }
                        catch (Exception e) { LogOnce("thermal-template", e); }
                        try { SetThermalImmediate(tv, true); } catch (Exception e) { LogOnce("thermal-switch", e); }
                        ForceThermalFullMask(tv);
                    }
                    else
                    {
                        try { SetThermalImmediate(tv, false); } catch { }
                    }
                }
            }
            catch (Exception e) { LogOnce("vision-toggle", e); }
        }

        private Vector2 ReadMouseAxis(out bool ok)
        {
            ok = false;
            if (_mouseAxisBroken) return Vector2.zero;
            try
            {
                ok = true;
                return new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y"));
            }
            catch (Exception e)
            {
                _mouseAxisBroken = true;
                _useLookFallback = true;
                LogOnce("mouse-axis", e);
                return Vector2.zero;
            }
        }

        private bool TrySampleLookDelta(out float dYaw, out float dPitch)
        {
            dYaw = 0f;
            dPitch = 0f;
            if (_player == null) return false;
            Vector3 ld;
            try { ld = _player.MovementContext.LookDirection; } catch { return false; }
            float mag = ld.magnitude;
            if (mag < 1e-4f) return false;
            float yaw = Mathf.Atan2(ld.x, ld.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Asin(Mathf.Clamp(ld.y / mag, -1f, 1f)) * Mathf.Rad2Deg;
            if (!_lookPrevInit)
            {
                _lookPrevInit = true;
                _lookYawPrev = yaw;
                _lookPitchPrev = pitch;
                return false;
            }
            float dy = Mathf.DeltaAngle(_lookYawPrev, yaw);
            float dp = pitch - _lookPitchPrev;
            _lookYawPrev = yaw;
            _lookPitchPrev = pitch;
            if (Mathf.Abs(dy) > 35f || Mathf.Abs(dp) > 35f) return false;
            dYaw = dy;
            dPitch = dp;
            return true;
        }

        private float TurretMaxElevation => Mathf.Clamp((_cfg != null ? _cfg.TurretElevation.Value : DefaultTurretElevation) + BtrUpgrades.ElevationAdd, 0f, 80f);
        private float TurretMaxDepression => Mathf.Clamp((_cfg != null ? _cfg.TurretDepression.Value : DefaultTurretDepression) + BtrUpgrades.DepressionAdd, 0f, 30f);

        private void UpdateScopeTransition(float dt)
        {
            if (_destroyed) _aiming = false;
            if (_scopeFadeIn)
            {
                if (_aiming == _scopeViewActive)
                {
                    _scopeFadeIn = false;
                }
                else
                {
                    _scopeFade = Mathf.MoveTowards(_scopeFade, 1f, dt / 0.11f);
                    if (_scopeFade >= 1f)
                    {
                        _scopeViewActive = _aiming;
                        _scopeFadeIn = false;
                        _currentFov = 0f;
                        RefreshVisionForScope();
                    }
                    return;
                }
            }
            if (!_scopeFadeIn)
            {
                if (_aiming != _scopeViewActive)
                {
                    _scopeFadeIn = true;
                    _scopeFade = Mathf.MoveTowards(_scopeFade, 1f, dt / 0.11f);
                    if (_scopeFade >= 1f)
                    {
                        _scopeViewActive = _aiming;
                        _scopeFadeIn = false;
                        _currentFov = 0f;
                        RefreshVisionForScope();
                    }
                }
                else if (_scopeFade > 0f)
                {
                    _scopeFade = Mathf.MoveTowards(_scopeFade, 0f, dt / 0.16f);
                }
            }
        }

        private void UpdateMouseControl(float dt)
        {
            if (_cfg == null) return;
            float minP = Mathf.Min(_cfg.CameraPitchMin.Value, -TurretMaxElevation);
            float maxP = Mathf.Max(_cfg.CameraPitchMax.Value, TurretMaxDepression);
            float sens = _cfg.CameraMouseSensitivity.Value;

            // Right mouse button toggles the scope; the wheel adjusts zoom only while the scope is active.
            if (!_destroyed && !IsUiCursorActive && Input.GetMouseButtonDown(1))
            {
                _aiming = !_aiming;
                if (_aiming && _zoom <= 0.01f) _zoom = DefaultAimZoom;
            }
            if (_cfg.ZoomEnabled.Value && _scopeViewActive)
            {
                float wheel = 0f;
                try { wheel = Input.GetAxisRaw("Mouse ScrollWheel"); } catch { }
                if (Mathf.Abs(wheel) > 0.001f)
                    _zoom = Mathf.Clamp01(_zoom + Mathf.Sign(wheel) * _cfg.ZoomStep.Value);
            }

            float fovScale = 1f;
            if (_cfg.ZoomEnabled.Value && _scopeViewActive && _baseFov > 1f && _currentFov > 1f)
            {
                float ratio = Mathf.Clamp(_currentFov / _baseFov, 0.05f, 1f);
                fovScale = Mathf.Lerp(1f, ratio, Mathf.Clamp01(_cfg.ZoomSensitivityScale.Value));
                sens *= fovScale;
            }

            if (!Input.GetKey(KeyCode.LeftAlt))
            {
                float ky = 0f, kp = 0f;
                if (Input.GetKey(_cfg.TurretLeftKey.Value)) ky -= 1f;
                if (Input.GetKey(_cfg.TurretRightKey.Value)) ky += 1f;
                if (Input.GetKey(_cfg.TurretUpKey.Value)) kp -= 1f;
                if (Input.GetKey(_cfg.TurretDownKey.Value)) kp += 1f;
                if (ky != 0f) _camYaw += ky * 60f * dt * fovScale;
                if (kp != 0f) _camPitch += kp * 40f * dt * fovScale;
            }

            bool applied = false;
            if (!_useLookFallback)
            {
                Vector2 md = ReadMouseAxis(out bool axisOk);
                if (axisOk && md.sqrMagnitude > 1e-8f)
                {
                    _camYaw += md.x * sens;
                    _camPitch -= md.y * sens;
                    applied = true;
                    _mouseAxisZeroTimer = 0f;
                }
                else
                {
                    float dy, dp;
                    if (TrySampleLookDelta(out dy, out dp) && (Mathf.Abs(dy) > 0.05f || Mathf.Abs(dp) > 0.05f))
                    {
                        _mouseAxisZeroTimer += dt;
                        if (_mouseAxisZeroTimer > 0.25f)
                        {
                            _useLookFallback = true;
                            Log("Mouse X/Y axis returned nothing while look moves - using look-delta fallback");
                        }
                    }
                }
            }
            if (!applied && _useLookFallback)
            {
                float dy, dp;
                if (TrySampleLookDelta(out dy, out dp) && (Mathf.Abs(dy) > 1e-4f || Mathf.Abs(dp) > 1e-4f))
                {
                    _camYaw += dy * fovScale;
                    _camPitch -= dp * fovScale;
                }
            }

            _camPitch = Mathf.Clamp(_camPitch, minP, maxP);
            if (_camYaw > 360f) _camYaw -= 360f;
            else if (_camYaw < -360f) _camYaw += 360f;

            UpdateTurretFollow(dt);
        }

        private float FlatVehicleYaw()
        {
            Vector3 f = transform.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) return _yaw;
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        private void UpdateTurretFollow(float dt)
        {
            if (_view == null || _view.turret == null) return;
            float targetYaw = Mathf.DeltaAngle(FlatVehicleYaw(), _camYaw);
            float targetPitch = Mathf.Clamp(_camPitch, -TurretMaxElevation, TurretMaxDepression);
            _turretYaw = Mathf.MoveTowardsAngle(_turretYaw, targetYaw, Mathf.Max(1f, _cfg.TurretYawSpeed.Value) * BtrUpgrades.TurretYawMul * dt);
            _turretPitch = Mathf.MoveTowards(_turretPitch, targetPitch, Mathf.Max(1f, _cfg.TurretPitchSpeed.Value) * dt);
            _view.turret.SetTurretRotation(_turretYaw);
            _view.turret.SetGunsBlockRotation(_turretPitch);
        }

        private void EnsureWeapons()
        {
            if (_weaponsReadyLogged) return;
            try
            {
                var factory = Singleton<ItemFactory>.Instance;
                if (factory == null) return;
                if (_ammoMg == null) _ammoMg = factory.CreateItem(MongoID.Generate(), _cfg.MgAmmoTemplateId.Value, null) as Ammo;
                if (_ammoAgs == null) _ammoAgs = factory.CreateItem(MongoID.Generate(), _cfg.AgsAmmoTemplateId.Value, null) as Ammo;
                if (_itemMgWeapon == null)
                {
                    try { _itemMgWeapon = factory.CreateItem(MongoID.Generate(), _cfg.MgWeaponTemplateId.Value, null); }
                    catch (Exception e) { LogOnce("mg-weapon-item", e); }
                }
                if (_itemAgsWeapon == null)
                {
                    try { _itemAgsWeapon = factory.CreateItem(MongoID.Generate(), _cfg.AgsWeaponTemplateId.Value, null); }
                    catch (Exception e) { LogOnce("ags-weapon-item", e); }
                }
                if (_ammoAgs != null)
                {
                    try
                    {
                        var comp = _ammoAgs.GetItemComponent<ExplosiveAmmoComponent>();
                        var tpl = comp != null ? comp.Template as AmmoTemplate : null;
                        if (tpl != null)
                        {
                            tpl.FuzeArmTimeSec = 0f;
                            Log("2A72 fuze arming time set to 0 (explodes on first contact)");
                        }
                    }
                    catch (Exception e) { LogOnce("ags-fuze", e); }
                }
                _weaponsReadyLogged = true;
                Log($"weapons ready: pktmAmmo={(_ammoMg != null)} 2a72Ammo={(_ammoAgs != null)} pktmWeapon={(_itemMgWeapon != null)} 2a72Weapon={(_itemAgsWeapon != null)}");
            }
            catch (Exception e) { LogOnce("weapons-init", e); }
        }

        private void UpdateWeapons(float dt)
        {
            if (_destroyed) return;
            if (_player == null || _view == null || _view.turret == null) return;
            if (!_cfg.MgWeaponEnabled.Value && !_cfg.AgsWeaponEnabled.Value) return;
            EnsureWeapons();

            if (!IsUiCursorActive)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
                {
                    if (!_agsSelected) { _agsSelected = true; Log("weapon selected: 2A72 main gun"); }
                }
                else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
                {
                    if (_agsSelected) { _agsSelected = false; Log("weapon selected: PKTM machine gun"); }
                }
            }

            bool hardcore = IsHardcore;
            bool fireHeld = !IsUiCursorActive && Input.GetMouseButton(0);
            bool mgHeld = !_agsSelected && fireHeld && _cfg.MgWeaponEnabled.Value && _ammoMg != null && (!hardcore || _mgAmmo > 0);
            bool agsHeld = _agsSelected && fireHeld && _cfg.AgsWeaponEnabled.Value && _ammoAgs != null && (!hardcore || _agsAmmo > 0);

            bool snd = _cfg.WeaponSoundEnabled.Value;
            UpdateGunLoop(_mgLoopSrc, _mgTailSrc, mgHeld && snd, ref _mgWasFiring, _cfg.MgVolumeScale.Value);
            UpdateGunLoop(_agsLoopSrc, _agsTailSrc, agsHeld && snd, ref _agsWasFiring, _cfg.AgsVolumeScale.Value);

            if (mgHeld)
            {
                _mgTimer -= dt;
                int guard = 0;
                float interval = 60f / Mathf.Max(30f, _cfg.MgFireRateRpm.Value);
                while (_mgTimer <= 0f && guard++ < 3 && (!hardcore || _mgAmmo > 0))
                {
                    if (!FireShot(false)) break;
                    if (hardcore) _mgAmmo--;
                    _mgTimer += interval;
                }
                if (_mgTimer < 0f) _mgTimer = 0f;
            }
            else
            {
                _mgTimer = 0f;
            }

            if (agsHeld)
            {
                _agsTimer -= dt;
                int guard = 0;
                float interval = 60f / Mathf.Max(30f, _cfg.AgsFireRateRpm.Value);
                while (_agsTimer <= 0f && guard++ < 2 && (!hardcore || _agsAmmo > 0))
                {
                    if (!FireShot(true)) break;
                    if (hardcore) _agsAmmo--;
                    _agsTimer += interval;
                }
                if (_agsTimer < 0f) _agsTimer = 0f;
            }
            else
            {
                _agsTimer = 0f;
            }
        }

        private bool TryGetAimPoint(out Vector3 aim)
        {
            float zeroDist = _cfg != null ? Mathf.Clamp(_cfg.CrosshairZeroDistance.Value, 10f, 500f) : 50f;
            aim = transform.position + transform.forward * zeroDist;
            if (_agsMuzzleT != null)
            {
                Vector3 origin = _agsMuzzleT.TransformPoint(0f, BarrelLength, 0f);
                if (_cfg != null) origin += transform.up * _cfg.AgsMuzzleVerticalOffset.Value;
                Vector3 dir = _agsMuzzleT.up;
                if (dir.sqrMagnitude > 1e-6f)
                {
                    aim = origin + dir.normalized * zeroDist;
                    return true;
                }
            }
            var turret = _view != null ? _view.turret : null;
            if (turret == null) return false;
            Transform gunRoot = turret.machineGunRoot;
            Transform launch = turret.machineGunLaunchPoint;
            if (gunRoot == null && launch == null) return false;
            Vector3 o = launch != null ? launch.position : gunRoot.position;
            Vector3 d = gunRoot != null ? gunRoot.forward : transform.forward;
            if (d.sqrMagnitude <= 1e-6f) return false;
            aim = o + d.normalized * zeroDist;
            return true;
        }

        private static int GetBallisticAimMask()
        {
            // Match the real projectile collision layers (terrain / high-poly / transparent / water / deadbody / hit colliders).
            // Avoid map-only invisible blockers on other layers breaking the rangefinder and firing direction.
            int mask = BallisticsCalculatorConstants.HitMask.value;
            return mask != 0 ? mask : ~0;
        }

        private bool TryGetAimTarget(out Vector3 target)
        {
            target = transform.position + transform.forward * 50f;
            if (!TryGetAimPoint(out Vector3 anchor)) return false;
            Camera cam = null;
            try { cam = CameraManager.Instance != null ? CameraManager.Instance.Camera : null; } catch { }
            if (cam == null) cam = Camera.main;
            if (cam == null) { target = anchor; return true; }
            Vector3 camPos = cam.transform.position;
            Vector3 rayDir = anchor - camPos;
            if (rayDir.sqrMagnitude < 0.01f) { target = anchor; return true; }
            float anchorDist = rayDir.magnitude;
            rayDir /= anchorDist;
            const float maxDist = 2000f;
            float best = maxDist;
            bool hitAny = false;
            try
            {
                int n = Physics.RaycastNonAlloc(camPos, rayDir, _rayBuf, maxDist, GetBallisticAimMask(), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var h = _rayBuf[i];
                    if (h.collider == null) continue;
                    if (h.collider.transform.IsChildOf(transform)) continue;
                    if (h.distance < 0.1f) continue;
                    if (h.distance < best) { best = h.distance; hitAny = true; }
                }
            }
            catch { }
            target = hitAny ? camPos + rayDir * best : camPos + rayDir * Mathf.Max(anchorDist + 100f, 300f);
            return true;
        }

        private bool TryGetAimRange(out float meters)
        {
            meters = 0f;
            Camera cam = null;
            try { cam = CameraManager.Instance != null ? CameraManager.Instance.Camera : null; } catch { }
            if (cam == null) cam = Camera.main;
            if (cam == null || !TryGetAimPoint(out Vector3 anchor)) return false;
            Vector3 camPos = cam.transform.position;
            Vector3 rayDir = anchor - camPos;
            if (rayDir.sqrMagnitude < 0.01f) return false;
            rayDir.Normalize();
            const float maxDist = 2000f;
            float best = maxDist;
            bool any = false;
            try
            {
                int n = Physics.RaycastNonAlloc(camPos, rayDir, _rayBuf, maxDist, GetBallisticAimMask(), QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    var h = _rayBuf[i];
                    if (h.collider == null) continue;
                    if (h.collider.transform.IsChildOf(transform)) continue;
                    if (h.distance < 0.1f) continue;
                    if (h.distance < best) { best = h.distance; any = true; }
                }
            }
            catch { }
            if (!any) return false;
            Vector3 hitPoint = camPos + rayDir * best;
            meters = Vector3.Distance(transform.position, hitPoint);
            return true;
        }

        private bool FireShot(bool ags)
        {
            try
            {
                var turret = _view.turret;
                Vector3 origin, dir;
                bool haveTarget = TryGetAimTarget(out Vector3 target);
                if (ags && _agsMuzzleT != null)
                {
                    origin = _agsMuzzleT.TransformPoint(0f, BarrelLength, 0f);
                    dir = _agsMuzzleT.up;
                    origin += transform.up * _cfg.AgsMuzzleVerticalOffset.Value;
                }
                else
                {
                    Transform gunRoot = turret.machineGunRoot;
                    Transform launch = turret.machineGunLaunchPoint;
                    dir = gunRoot != null ? gunRoot.forward : transform.forward;
                    origin = launch != null ? launch.position : (gunRoot != null ? gunRoot.position : transform.position + Vector3.up * 2.5f);
                }
                if (haveTarget && (target - origin).sqrMagnitude > 0.01f)
                    dir = (target - origin).normalized;
                dir.Normalize();

                origin = ClearOwnColliders(origin, dir);
                if (haveTarget && (target - origin).sqrMagnitude > 0.01f)
                    dir = (target - origin).normalized;

                IBallisticsCalculator calc = EnsureCalculator();
                if (calc == null) { LogOnce("no-ballistics", new Exception("ballistics calculator unavailable")); return false; }
                Ammo ammo = ags ? _ammoAgs : _ammoMg;
                if (ammo == null) return false;
                string profileId = _player.ProfileId; int playerRaidId = _player.RaidId;
                Shot shot = null;
                bool agsFlat = false;
                if (ags && calc is BallisticsCalculator bc)
                {
                    try
                    {
                        shot = bc.CreateShot(ammo, origin, dir, _agsShotIndex++, Vector3.zero, playerRaidId, _itemAgsWeapon, 1f, 0);
                        if (shot != null && shot.TrajectoryInfo != null)
                        {
                            // Per-shot zero gravity: remove grenade drop only for this 2A72 round, without touching the original ammo/weapon templates.
                            shot.TrajectoryInfo.gravity = Vector3.zero;
                            bc.Shoot(shot);
                            agsFlat = true;
                        }
                    }
                    catch (Exception e) { LogOnce("ags-flat-shot", e); shot = null; }
                }
                if (shot == null)
                    shot = calc.Shoot(ammo, origin, dir, 0, playerRaidId, ags ? _itemAgsWeapon : _itemMgWeapon, 1f, 0);
                if (ags && !agsFlat && shot != null && shot.TrajectoryInfo != null)
                    shot.TrajectoryInfo.gravity = Vector3.zero;
                PlayGunFx(ags, origin, dir);
                SpawnTracer(ags, origin, dir);
                if (_cfg.VerboseLog.Value) Log($"fired {(ags ? "2A72" : "PKTM")} from {origin} dir {dir}");
                return true;
            }
            catch (Exception e) { LogOnce("fire", e); return false; }
        }

        private Vector3 ClearOwnColliders(Vector3 origin, Vector3 dir)
        {
            try
            {
                const float step = 0.2f;
                const float maxDist = 6f;
                float lastInside = -1f;
                for (float d = 0f; d <= maxDist; d += step)
                {
                    if (PointInOwnCollider(origin + dir * d)) lastInside = d;
                    else if (lastInside >= 0f && d > lastInside + 0.6f) break;
                }
                if (lastInside >= 0f) return origin + dir * (lastInside + 0.35f);
            }
            catch { }
            return origin;
        }

        private bool PointInOwnCollider(Vector3 p)
        {
            var cols = Physics.OverlapSphere(p, 0.05f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < cols.Length; i++)
            {
                var c = cols[i];
                if (c != null && c.transform.IsChildOf(transform)) return true;
            }
            return false;
        }

        private IBallisticsCalculator EnsureCalculator()
        {
            if (_calculator != null) return _calculator;
            try
            {
                var level = Singleton<IGameLevel>.Instance;
                if (level != null) _calculator = level.CreateBallisticCalculator(0);
            }
            catch (Exception e) { LogOnce("calc", e); }
            return _calculator;
        }

        private void CreateWeaponEffects()
        {
            try
            {
                Transform launch = _view != null && _view.turret != null ? _view.turret.machineGunLaunchPoint : null;
                if (launch == null && _view != null && _view.turret != null) launch = _view.turret.machineGunRoot;
                Transform parent = launch != null ? launch : transform;

                Transform barrel = null;
                try
                {
                    if (_view != null && _view.turret != null && _view.turret.gunsBlockRoot != null)
                    {
                        barrel = _view.turret.gunsBlockRoot.Find("BTR_82_turret_combat_module/BTR_82_turret_combat_module_barrel");
                        if (barrel == null)
                        {
                            foreach (var t in _view.turret.gunsBlockRoot.GetComponentsInChildren<Transform>(true))
                            {
                                if (t != null && t.name == "BTR_82_turret_combat_module_barrel") { barrel = t; break; }
                            }
                        }
                    }
                }
                catch (Exception e) { LogOnce("ags-barrel", e); }
                _agsMuzzleT = barrel;
                Log("2A72 muzzle barrel: " + (_agsMuzzleT != null ? "found" : "NOT FOUND (fallback to PKTM muzzle)"));

                try { _mgGameFlash = CreateGameMuzzleFlash("BtrDrivable_GameFlashMG", 1f); } catch (Exception e) { LogOnce("mg-game-flash", e); }
                try { _agsGameFlash = CreateGameMuzzleFlash("BtrDrivable_GameFlashAGS", 2f); } catch (Exception e) { LogOnce("ags-game-flash", e); }
                Log($"muzzle flash: mg={(_mgGameFlash != null ? (_mgGameFlash.fallback ? "texture" : "game") : "fallback")} ags={(_agsGameFlash != null ? (_agsGameFlash.fallback ? "texture" : "game") : "fallback")}");

                _mgLoopSrc = MakeGunSource(parent, Vector3.zero, "BtrDrivable_PktmLoop", LoadOriginalClip("pkm_outdoor_close_loop.wav"), true, 6f, 280f);
                _mgTailSrc = MakeGunSource(parent, Vector3.zero, "BtrDrivable_PktmTail", LoadOriginalClip("pkm_outdoor_close_tail.wav"), false, 6f, 280f);
                Transform agsParent = barrel != null ? barrel : parent;
                Vector3 agsLocal = barrel != null ? new Vector3(0f, BarrelLength, 0f) : Vector3.zero;
                _agsLoopSrc = MakeGunSource(agsParent, agsLocal, "BtrDrivable_AgsLoop", LoadOriginalClip("ags_outdoor_close_loop.wav"), true, 8f, 360f);
                _agsTailSrc = MakeGunSource(agsParent, agsLocal, "BtrDrivable_AgsTail", LoadOriginalClip("ags_outdoor_close_loop_tail.wav"), false, 8f, 360f);

                GameObject glowGo = null;
                try { glowGo = GameObject.CreatePrimitive(PrimitiveType.Sphere); } catch { }
                if (glowGo != null)
                {
                    glowGo.name = "BtrDrivable_MuzzleGlow";
                    try { var col = glowGo.GetComponent<Collider>(); if (col != null) Destroy(col); } catch { }
                    glowGo.transform.SetParent(transform, false);
                    glowGo.transform.localPosition = Vector3.zero;
                    glowGo.transform.localScale = Vector3.one * 0.3f;
                    var r = glowGo.GetComponent<Renderer>();
                    if (r != null)
                    {
                        try
                        {
                            var m = r.material;
                            var c = new Color(1f, 0.82f, 0.45f);
                            m.color = c;
                            m.EnableKeyword("_EMISSION");
                            m.SetColor("_EmissionColor", c * 4f);
                        }
                        catch { }
                        r.enabled = false;
                        _muzzleGlow = r;
                    }
                }

                var lightGo = new GameObject("BtrDrivable_MuzzleLight");
                lightGo.transform.SetParent(transform, false);
                lightGo.transform.localPosition = Vector3.zero;
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Point;
                l.range = 16f;
                l.intensity = _muzzleBaseIntensity;
                l.color = new Color(1f, 0.80f, 0.48f);
                l.shadows = LightShadows.None;
                l.renderMode = LightRenderMode.Auto;
                l.enabled = false;
                _muzzleLight = l;
            }
            catch (Exception e) { LogOnce("weapon-fx", e); }
        }

        private static void SetupGunSource(AudioSource s, float minDist, float maxDist)
        {
            s.playOnAwake = false;
            s.spatialBlend = 1f;
            s.minDistance = minDist;
            s.maxDistance = maxDist;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.dopplerLevel = 0f;
            s.volume = 1f;
        }

        private static AudioSource MakeGunSource(Transform parent, Vector3 localPos, string name, AudioClip clip, bool loop, float minDist, float maxDist)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var s = go.AddComponent<AudioSource>();
            SetupGunSource(s, minDist, maxDist);
            s.clip = clip;
            s.loop = loop;
            s.volume = 1f;
            return s;
        }

        private void UpdateGunLoop(AudioSource loopSrc, AudioSource tailSrc, bool held, ref bool wasHeld, float volumeScale)
        {
            float vol = Mathf.Clamp01(Mathf.Clamp(_cfg != null ? _cfg.GunVolume.Value : 1f, 0f, 2f) * Mathf.Max(0f, volumeScale));
            if (loopSrc != null) loopSrc.volume = vol * 0.9f;
            if (tailSrc != null) tailSrc.volume = vol;

            if (held && !wasHeld)
            {
                if (loopSrc != null && loopSrc.clip != null)
                {
                    try { loopSrc.Stop(); loopSrc.time = 0f; } catch { }
                    loopSrc.Play();
                }
            }
            else if (!held && wasHeld)
            {
                if (loopSrc != null) loopSrc.Stop();
                if (tailSrc != null && tailSrc.clip != null)
                {
                    try { tailSrc.Stop(); tailSrc.time = 0f; } catch { }
                    tailSrc.Play();
                }
            }
            wasHeld = held;
        }

        private void StopGunSounds()
        {
            try { if (_mgLoopSrc != null) _mgLoopSrc.Stop(); } catch { }
            try { if (_agsLoopSrc != null) _agsLoopSrc.Stop(); } catch { }
            try { if (_mgTailSrc != null) _mgTailSrc.Stop(); } catch { }
            try { if (_agsTailSrc != null) _agsTailSrc.Stop(); } catch { }
            _mgWasFiring = false;
            _agsWasFiring = false;
        }

        private AudioClip LoadOriginalClip(string fileName)
        {
            try
            {
                var asm = typeof(DrivableBtr).Assembly;
                Stream st = null;
                try { st = asm.GetManifestResourceStream("BtrDrivable.sounds." + fileName); } catch { }
                if (st == null)
                {
                    try
                    {
                        foreach (var n in asm.GetManifestResourceNames())
                        {
                            if (n.EndsWith(fileName, StringComparison.OrdinalIgnoreCase))
                            {
                                st = asm.GetManifestResourceStream(n);
                                break;
                            }
                        }
                    }
                    catch { }
                }
                if (st == null) { LogOnce("clip-" + fileName, new Exception("embedded resource not found")); return null; }
                byte[] bytes;
                using (st)
                {
                    bytes = new byte[st.Length];
                    int off = 0;
                    while (off < bytes.Length)
                    {
                        int r = st.Read(bytes, off, bytes.Length - off);
                        if (r <= 0) break;
                        off += r;
                    }
                }
                var clip = PcmWavToClip(bytes, Path.GetFileNameWithoutExtension(fileName));
                Log($"original clip loaded: {fileName} ({(clip != null ? clip.length.ToString("0.00") + "s" : "FAILED")})");
                return clip;
            }
            catch (Exception e) { LogOnce("clip-" + fileName, e); return null; }
        }

        private static AudioClip PcmWavToClip(byte[] wav, string name)
        {
            if (wav == null || wav.Length < 44) return null;
            int pos = 12;
            int fmt = 1, channels = 1, sampleRate = 44100, bits = 16;
            int dataPos = -1, dataLen = 0;
            while (pos + 8 <= wav.Length)
            {
                string id = Encoding.ASCII.GetString(wav, pos, 4);
                int size = BitConverter.ToInt32(wav, pos + 4);
                int body = pos + 8;
                if (id == "fmt ")
                {
                    fmt = BitConverter.ToInt16(wav, body);
                    channels = BitConverter.ToInt16(wav, body + 2);
                    sampleRate = BitConverter.ToInt32(wav, body + 4);
                    bits = BitConverter.ToInt16(wav, body + 14);
                }
                else if (id == "data")
                {
                    dataPos = body;
                    dataLen = Math.Min(size, wav.Length - body);
                    break;
                }
                pos = body + size + (size & 1);
            }
            if (dataPos < 0 || channels < 1 || bits < 8) return null;
            int bytesPerSample = bits / 8;
            int totalSamples = dataLen / bytesPerSample;
            int frames = totalSamples / channels;
            if (frames <= 0) return null;
            var data = new float[frames * channels];
            if (bits == 16)
            {
                for (int i = 0; i < data.Length; i++)
                    data[i] = BitConverter.ToInt16(wav, dataPos + i * 2) / 32768f;
            }
            else if (bits == 8)
            {
                for (int i = 0; i < data.Length; i++)
                    data[i] = (wav[dataPos + i] - 128) / 128f;
            }
            else if (bits == 24)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    int o = dataPos + i * 3;
                    int v = wav[o] | (wav[o + 1] << 8) | ((sbyte)wav[o + 2] << 16);
                    data[i] = v / 8388608f;
                }
            }
            else if (bits == 32)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    int o = dataPos + i * 4;
                    data[i] = fmt == 3 ? BitConverter.ToSingle(wav, o) : BitConverter.ToInt32(wav, o) / 2147483648f;
                }
            }
            else return null;
            var clip = AudioClip.Create(name, frames, channels, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private void PlayGunFx(bool ags, Vector3 origin, Vector3 dir)
        {
            try
            {
                if (_cfg.MuzzleFlashEnabled.Value)
                {
                    _muzzleTimer = ags ? 0.09f : 0.05f;
                    // Move the whole muzzle flash slightly back toward the barrel so it stays behind the scoped camera position.
                    Vector3 flashOrigin = dir.sqrMagnitude > 1e-8f ? origin - dir.normalized * 0.35f : origin;
                    GameMuzzleFlash gameFlash = ags ? _agsGameFlash : _mgGameFlash;
                    if (gameFlash != null) PlayGameMuzzleFlash(gameFlash, flashOrigin, dir);
                    ShowMuzzleFlash(ags, flashOrigin, dir, gameFlash == null);
                }
            }
            catch (Exception e) { LogOnce("gun-fx", e); }
        }

        private void ShowMuzzleFlash(bool heavy, Vector3 origin, Vector3 dir, bool showGlow = true)
        {
            if (_muzzleGlow != null && showGlow)
            {
                _muzzleGlow.enabled = true;
                float sc = heavy ? UnityEngine.Random.Range(0.26f, 0.40f) : UnityEngine.Random.Range(0.12f, 0.20f);
                _muzzleGlow.transform.localScale = new Vector3(sc, sc, sc * UnityEngine.Random.Range(0.8f, 1.3f));
                _muzzleGlow.transform.position = origin + dir * (heavy ? 0.25f : 0.15f);
                _muzzleGlow.transform.localRotation = Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(0f, 360f));
            }
            if (_muzzleLight != null)
            {
                _muzzleLight.enabled = true;
                _muzzleLight.intensity = _muzzleBaseIntensity * (heavy ? 1.5f : 1f) * UnityEngine.Random.Range(0.85f, 1.2f);
                _muzzleLight.range = heavy ? 10f : 6f;
                _muzzleLight.transform.position = origin + dir * 0.45f;
            }
        }

        private void SetMuzzleFlashActive(bool on)
        {
            if (_muzzleGlow != null) _muzzleGlow.enabled = on;
            if (_muzzleLight != null) _muzzleLight.enabled = on;
            if (!on) _muzzleTimer = 0f;
        }

        private static T LoadBundleAsset<T>(AssetBundle bundle, string assetName) where T : UnityEngine.Object
        {
            if (bundle == null) return null;
            try
            {
                var obj = bundle.LoadAsset(assetName);
                return obj != null ? obj.TryCast<T>() : null;
            }
            catch { return null; }
        }

        private static List<T> LoadBundleAssets<T>(AssetBundle bundle) where T : UnityEngine.Object
        {
            var list = new List<T>();
            if (bundle == null) return list;
            try
            {
                var arr = bundle.LoadAllAssets();
                if (arr != null)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        var o = arr[i];
                        if (o == null) continue;
                        var t = o.TryCast<T>();
                        if (t != null) list.Add(t);
                    }
                }
            }
            catch { }
            return list;
        }
        private static AssetBundle FindLoadedBundleWithMaterial(string assetName)
        {
            try
            {
                var loaded = AssetBundle.GetAllLoadedAssetBundles();
                if (loaded == null) return null;
                foreach (var b in loaded)
                {
                    if (b == null) continue;
                    string n = b.name ?? string.Empty;
                    if (n.IndexOf("muzzleflash", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (n.IndexOf("base", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    try
                    {
                        if (LoadBundleAsset<Material>(b, assetName) != null) return b;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        private static AssetBundle FindLoadedBundleWithPrefab(string prefabName)
        {
            try
            {
                var loaded = AssetBundle.GetAllLoadedAssetBundles();
                if (loaded == null) return null;
                foreach (var b in loaded)
                {
                    if (b == null) continue;
                    string n = b.name ?? string.Empty;
                    if (n.IndexOf("muzzlejet", StringComparison.OrdinalIgnoreCase) < 0 && n.IndexOf("default_assets", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    try
                    {
                        if (LoadBundleAsset<GameObject>(b, prefabName) != null) return b;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        private static AssetBundle LoadBundleFromDisk(string relPath)
        {
            try
            {
                string full = Path.Combine(Application.dataPath, "StreamingAssets", "Windows", relPath);
                if (!File.Exists(full))
                {
                    if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogWarning("[Btr] muzzle flash bundle missing: " + full);
                    return null;
                }
                return AssetBundle.LoadFromFile(full);
            }
            catch (Exception e)
            {
                if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogWarning("[Btr] muzzle flash bundle load failed: " + e.Message);
                return null;
            }
        }

        private static bool TryGetEasyAsset<T>(string key, string assetName, out T asset) where T : UnityEngine.Object
        {
            asset = null;
            try
            {
                var easyAssets = Singleton<IEasyAssets>.Instance;
                if (easyAssets == null) return false;
                if (!easyAssets.IsAssetLoaded(key)) return false;
                asset = easyAssets.GetAsset<T>(key, assetName);
                return asset != null;
            }
            catch { return false; }
        }

        private static bool EnsureGameMuzzleAssets()
        {
            if (_gameMfTried)
            {
                if (_gameMfBaseMat != null && _gameMfJetTemplate != null) return true;
                _gameMfTried = false;
                _gameMfBaseMat = null;
                _gameMfJetTemplate = null;
            }
            _gameMfTried = true;
            try
            {
                const string matName = "MuzzleFlashTest";
                const string tplName = "utes_muzzleflash";
                const string matKey = "assets/systems/effects/muzzleflash/muzzleflash.bundle";
                const string tplKey = "assets/content/weapons/wip/kibas tuning prefabs/muzzlejets_templates/default_assets.bundle";

                Material baseMat = null;
                GameObject prefab = null;
                bool easyMat = TryGetEasyAsset(matKey, matName, out baseMat);
                if (baseMat == null) easyMat = TryGetEasyAsset(matKey, null, out baseMat) || easyMat;
                bool easyTpl = TryGetEasyAsset(tplKey, tplName, out prefab);

                if (baseMat == null)
                {
                    if (_gameMfMatBundle == null) _gameMfMatBundle = FindLoadedBundleWithMaterial(matName);
                    if (_gameMfMatBundle == null)
                        _gameMfMatBundle = LoadBundleFromDisk(matKey);
                    if (_gameMfMatBundle != null)
                    {
                        baseMat = LoadBundleAsset<Material>(_gameMfMatBundle, matName);
                        if (baseMat == null)
                        {
                            try
                            {
                                foreach (var m in LoadBundleAssets<Material>(_gameMfMatBundle))
                                {
                                    if (m != null && m.name.IndexOf("MuzzleFlash", StringComparison.OrdinalIgnoreCase) >= 0) { baseMat = m; break; }
                                }
                            }
                            catch { }
                        }
                    }
                }
                if (baseMat == null)
                {
                    if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogWarning("[Btr] game muzzle flash material not available (easyMat=" + easyMat + ")");
                    return false;
                }

                if (prefab == null)
                {
                    if (_gameMfTemplateBundle == null) _gameMfTemplateBundle = FindLoadedBundleWithPrefab(tplName);
                    if (_gameMfTemplateBundle == null)
                        _gameMfTemplateBundle = LoadBundleFromDisk(tplKey);
                    if (_gameMfTemplateBundle != null)
                    {
                        prefab = LoadBundleAsset<GameObject>(_gameMfTemplateBundle, tplName);
                        if (prefab == null)
                        {
                            try
                            {
                                foreach (var g in LoadBundleAssets<GameObject>(_gameMfTemplateBundle))
                                {
                                    if (g != null && g.name.IndexOf(tplName, StringComparison.OrdinalIgnoreCase) >= 0) { prefab = g; break; }
                                }
                            }
                            catch { }
                        }
                    }
                }
                if (prefab == null)
                {
                    if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogWarning("[Btr] game muzzle flash template not available (easyTpl=" + easyTpl + ")");
                    return false;
                }

                MuzzleJet src = prefab.GetComponentInChildren<MuzzleJet>(true);
                if (src == null)
                {
                    if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogWarning("[Btr] game muzzle flash template has no MuzzleJet");
                    return false;
                }
                if (baseMat.shader == null || baseMat.shader.name == "Hidden/InternalErrorShader")
                {
                    if (BtrDrivablePlugin.Log != null)
                        BtrDrivablePlugin.Log.LogWarning("[Btr] game muzzle flash shader unavailable: " + (baseMat.shader != null ? baseMat.shader.name : "null"));
                    return false;
                }

                _gameMfBaseMat = baseMat;
                _gameMfJetTemplate = src;
                _mfMoveCurve = new AnimationCurve(
                    new Keyframe(0f, -0.53025484f, 1.7468153f, 1.7468153f),
                    new Keyframe(1f, 1.2165605f, 0.4464405f, 1.5238855f));
                _mfMoveCurve.preWrapMode = WrapMode.ClampForever;
                _mfMoveCurve.postWrapMode = WrapMode.ClampForever;
                _mfJetLightCurve = new AnimationCurve(
                    new Keyframe(0f, 0f, 2f, 2f),
                    new Keyframe(0.12788258f, 1f, 0.016799781f, 0.016799781f),
                    new Keyframe(0.60926014f, 1f, 0.05665117f, 0.05665117f),
                    new Keyframe(1f, 0f));
                _mfJetLightCurve.preWrapMode = WrapMode.ClampForever;
                _mfJetLightCurve.postWrapMode = WrapMode.ClampForever;
                if (BtrDrivablePlugin.Log != null)
                    BtrDrivablePlugin.Log.LogInfo($"[Btr] game muzzle flash assets loaded: easyMat={easyMat} easyTpl={easyTpl} shader={baseMat.shader.name}");
                return true;
            }
            catch (Exception e)
            {
                if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogWarning("[Btr] game muzzle flash assets failed: " + e.Message);
                return false;
            }
        }

        private static void CopyInstanceFields(object src, object dst)
        {
            var fields = src.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < fields.Length; i++)
            {
                var f = fields[i];
                if (f.IsInitOnly || f.IsLiteral) continue;
                try { f.SetValue(dst, f.GetValue(src)); } catch { }
            }
        }

        private static bool EnsureFallbackFlashAssets()
        {
            try
            {
                if (_fallbackFlashTex == null)
                {
                    byte[] data = null;
                    var asm = typeof(DrivableBtr).Assembly;
                    Stream st = null;
                    try { st = asm.GetManifestResourceStream("BtrDrivable.textures.muzzleflash_atlas.png"); } catch { }
                    if (st == null)
                    {
                        try
                        {
                            foreach (var rn in asm.GetManifestResourceNames())
                            {
                                if (rn.EndsWith("muzzleflash_atlas.png", StringComparison.OrdinalIgnoreCase))
                                {
                                    st = asm.GetManifestResourceStream(rn);
                                    break;
                                }
                            }
                        }
                        catch { }
                    }
                    if (st != null)
                    {
                        using (st)
                        {
                            using (var ms = new MemoryStream())
                            {
                                st.CopyTo(ms);
                                data = ms.ToArray();
                            }
                        }
                    }
                    if (data == null || data.Length == 0) return false;
                    var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false, false);
                    if (!tex.LoadImage(new Il2CppStructArray<byte>(data))) { Destroy(tex); return false; }
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.filterMode = FilterMode.Bilinear;
                    _fallbackFlashTex = tex;
                }
                if (_fallbackFlashShader == null)
                {
                    string[] names = { "Sprites/Default", "Legacy Shaders/Particles/Additive", "Mobile/Particles/Additive", "UI/Default" };
                    for (int i = 0; i < names.Length; i++)
                    {
                        Shader s = null;
                        try { s = Shader.Find(names[i]); } catch { }
                        if (s != null && s.name != "Hidden/InternalErrorShader") { _fallbackFlashShader = s; break; }
                    }
                    if (_fallbackFlashShader == null) return false;
                }
                if (_fallbackFlashMeshes == null || _fallbackFlashMeshes.Length == 0)
                {
                    _fallbackFlashMeshes = new Mesh[4];
                    for (int vi = 0; vi < 4; vi++) _fallbackFlashMeshes[vi] = BuildFallbackFlashMesh(vi);
                    _fallbackFlashMesh = _fallbackFlashMeshes[0];
                }
                return _fallbackFlashMeshes != null && _fallbackFlashMeshes[0] != null;
            }
            catch { return false; }
        }

        private static Mesh BuildFallbackFlashMesh(int variant)
        {
            try
            {
                Vector2[] allCells =
                {
                    new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(0f, 0f), new Vector2(0.5f, 0f)
                };
                int[][] combos =
                {
                    new[] { 0, 1, 2 },
                    new[] { 1, 3, 0 },
                    new[] { 2, 0, 3 },
                    new[] { 3, 2, 1 }
                };
                int[] combo = combos[((variant % 4) + 4) % 4];
                Vector2[] cells = { allCells[combo[0]], allCells[combo[1]], allCells[combo[2]] };
                float[] angles = { 10f + variant * 17f, 70f - variant * 11f, -40f + variant * 23f };
                float[] sizes = { 0.75f, 0.60f, 0.52f };
                float[] depth = { 0f, -0.01f, 0.01f };
                var verts = new Il2CppSystem.Collections.Generic.List<Vector3>();
                var uvs = new Il2CppSystem.Collections.Generic.List<Vector2>();
                var cols = new Il2CppSystem.Collections.Generic.List<Color>();
                var tris = new Il2CppSystem.Collections.Generic.List<int>();
                for (int q = 0; q < cells.Length; q++)
                {
                    float a = angles[q] * Mathf.Deg2Rad;
                    float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                    float h = sizes[q] * 0.5f;
                    Vector2 c = cells[q];
                    Vector2[] corner = { new Vector2(-h, -h), new Vector2(-h, h), new Vector2(h, h), new Vector2(h, -h) };
                    Vector2[] uv = { new Vector2(c.x, c.y), new Vector2(c.x, c.y + 0.5f), new Vector2(c.x + 0.5f, c.y + 0.5f), new Vector2(c.x + 0.5f, c.y) };
                    int baseIdx = verts.Count;
                    for (int i = 0; i < 4; i++)
                    {
                        float rx = corner[i].x * cs - corner[i].y * sn;
                        float ry = corner[i].x * sn + corner[i].y * cs;
                        verts.Add(new Vector3(rx, ry, depth[q]));
                        uvs.Add(uv[i]);
                        cols.Add(Color.white);
                    }
                    tris.Add(baseIdx); tris.Add(baseIdx + 1); tris.Add(baseIdx + 2);
                    tris.Add(baseIdx + 2); tris.Add(baseIdx + 3); tris.Add(baseIdx);
                }
                var mesh = new Mesh();
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetColors(cols);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                mesh.name = "BtrFallbackMuzzleFlashMesh_" + variant;
                return mesh;
            }
            catch { return null; }
        }

        private static void SetFallbackFlashColor(Material mat, Color color)
        {
            if (mat == null) return;
            try { if (mat.HasProperty("_Color")) mat.SetColor("_Color", color); } catch { }
            try { if (mat.HasProperty("_TintColor")) mat.SetColor("_TintColor", color); } catch { }
        }

        private static bool EnsureFallbackCannonAssets()
        {
            try
            {
                if (!EnsureFallbackFlashAssets()) return false;
                if (_fallbackCannonTex == null)
                {
                    var sheet = LoadEmbeddedTexture("fireball.png");
                    if (sheet == null) return false;
                    _fallbackCannonTex = ExtractSheetFrame(sheet, 8, 6, 3, 2);
                }
                if (_fallbackCannonMesh == null) _fallbackCannonMesh = BuildFullUvFlashMesh();
                return _fallbackCannonTex != null && _fallbackCannonMesh != null;
            }
            catch { return false; }
        }

        private static Mesh BuildFullUvFlashMesh()
        {
            try
            {
                float[] angles = { 15f, 75f };
                float[] sizes = { 0.88f, 0.68f };
                float[] depth = { 0f, 0.012f };
                var verts = new Il2CppSystem.Collections.Generic.List<Vector3>();
                var uvs = new Il2CppSystem.Collections.Generic.List<Vector2>();
                var cols = new Il2CppSystem.Collections.Generic.List<Color>();
                var tris = new Il2CppSystem.Collections.Generic.List<int>();
                for (int q = 0; q < angles.Length; q++)
                {
                    float a = angles[q] * Mathf.Deg2Rad;
                    float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                    float h = sizes[q] * 0.5f;
                    Vector2[] corner = { new Vector2(-h, -h), new Vector2(-h, h), new Vector2(h, h), new Vector2(h, -h) };
                    Vector2[] uv = { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
                    int baseIdx = verts.Count;
                    for (int i = 0; i < 4; i++)
                    {
                        float rx = corner[i].x * cs - corner[i].y * sn;
                        float ry = corner[i].x * sn + corner[i].y * cs;
                        verts.Add(new Vector3(rx, ry, depth[q]));
                        uvs.Add(uv[i]);
                        cols.Add(Color.white);
                    }
                    tris.Add(baseIdx); tris.Add(baseIdx + 1); tris.Add(baseIdx + 2);
                    tris.Add(baseIdx + 2); tris.Add(baseIdx + 3); tris.Add(baseIdx);
                }
                var mesh = new Mesh();
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetColors(cols);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                mesh.name = "BtrFallbackCannonFlashMesh";
                return mesh;
            }
            catch { return null; }
        }
        private GameMuzzleFlash CreateFallbackFlash(string objName, float scale)
        {
            if (!EnsureFallbackFlashAssets()) return null;
            try
            {
                var rootGo = new GameObject(objName + "_Tex");
                rootGo.transform.SetParent(transform, false);
                rootGo.transform.localPosition = Vector3.zero;
                rootGo.transform.localRotation = Quaternion.identity;
                rootGo.transform.localScale = Vector3.one * (0.55f * scale);

                var mat = new Material(_fallbackFlashShader);
                mat.SetTexture("_MainTex", _fallbackFlashTex);
                SetFallbackFlashColor(mat, new Color(1f, 0.72f, 0.32f, 1f));

                var meshGo = new GameObject("Mesh"); meshGo.AddComponent<MeshFilter>(); meshGo.AddComponent<MeshRenderer>();
                meshGo.transform.SetParent(rootGo.transform, false);
                var mf = meshGo.GetComponent<MeshFilter>();
                mf.sharedMesh = _fallbackFlashMeshes != null && _fallbackFlashMeshes.Length > 0 ? _fallbackFlashMeshes[0] : _fallbackFlashMesh;
                var r = meshGo.GetComponent<Renderer>();
                r.material = mat;
                r.enabled = false;
                r.receiveShadows = false;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Material inst = r.material;
                if (BtrDrivablePlugin.Log != null)
                    BtrDrivablePlugin.Log.LogInfo($"[Btr] muzzle flash texture fallback: {objName} tex=muzzleflash_atlas variants={( _fallbackFlashMeshes != null ? _fallbackFlashMeshes.Length : 0 )} shader={_fallbackFlashShader.name} scale={scale}");
                return new GameMuzzleFlash { root = rootGo.transform, renderer = r, mat = inst, active = false, fallback = true, cannonFallback = false, meshFilter = mf, scale = scale };
            }
            catch (Exception e)
            {
                LogOnce("fallback-flash-build", e);
                return null;
            }
        }

        private GameMuzzleFlash CreateGameMuzzleFlash(string objName, float scale)
        {
            if (EnsureGameMuzzleAssets())
            {
                try
                {
                    var rootGo = new GameObject(objName);
                    rootGo.transform.SetParent(transform, false);
                    rootGo.transform.localPosition = Vector3.zero;
                    rootGo.transform.localRotation = Quaternion.identity;
                    rootGo.transform.localScale = Vector3.one * scale;

                    var jetGo = new GameObject("Jet");
                    jetGo.transform.SetParent(rootGo.transform, false);
                    var jet = jetGo.AddComponent<MuzzleJet>();
                    CopyInstanceFields(_gameMfJetTemplate, jet);

                    Material mat = new Material(_gameMfBaseMat);
                    Transform meshT = MuzzleJet.UpdateOrCreateMesh(new[] { jet }, rootGo.transform, mat, new Vector2(0.5f, 0.5f));
                    if (meshT != null)
                    {
                        var r = meshT.GetComponent<Renderer>();
                        if (r != null)
                        {
                            r.enabled = false;
                            r.receiveShadows = false;
                            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                            Material inst = r.material;
                            if (inst != null) inst.SetVector(_shotValsProp, new Vector4(1f, 0f, 0f, 0f));
                            if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogInfo("[Btr] game muzzle flash built: " + objName + " scale=" + scale);
                            return new GameMuzzleFlash { root = rootGo.transform, renderer = r, mat = inst, active = false, fallback = false, scale = scale };
                        }
                    }
                    Destroy(rootGo);
                }
                catch (Exception e) { LogOnce("game-flash-build", e); }
            }
            return CreateFallbackFlash(objName, scale);
        }

        private void PlayGameMuzzleFlash(GameMuzzleFlash flash, Vector3 origin, Vector3 dir)
        {
            if (flash == null || flash.root == null || flash.mat == null) return;
            try
            {
                Vector3 d = dir.sqrMagnitude > 1e-8f ? dir.normalized : transform.forward;
                if (flash.fallback)
                {
                    flash.root.position = origin + d * (0.14f * Mathf.Max(1f, flash.scale));
                    Camera cam = null;
                    try { cam = CameraManager.Instance != null ? CameraManager.Instance.Camera : null; } catch { }
                    if (cam == null) cam = Camera.main;
                    Quaternion baseRot = cam != null ? cam.transform.rotation : Quaternion.LookRotation(d);
                    flash.root.rotation = baseRot * Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(0f, 360f));
                    flash.root.localScale = Vector3.one * (0.55f * flash.scale);
                    if (flash.meshFilter != null && _fallbackFlashMeshes != null && _fallbackFlashMeshes.Length > 0)
                    {
                        int vi = UnityEngine.Random.Range(0, _fallbackFlashMeshes.Length);
                        if (_fallbackFlashMeshes[vi] != null) flash.meshFilter.sharedMesh = _fallbackFlashMeshes[vi];
                    }
                    SetFallbackFlashColor(flash.mat, new Color(1f, 0.72f, 0.32f, 1f));
                    flash.shotStart = Time.time;
                    flash.shotLength = 0.075f;
                    flash.active = true;
                    if (flash.renderer != null) flash.renderer.enabled = true;
                    return;
                }
                flash.root.position = origin + d * 0.02f;
                flash.root.rotation = Quaternion.AngleAxis(UnityEngine.Random.Range(0f, 360f), d) * Quaternion.FromToRotation(Vector3.down, d);
                MuzzleJet.RandomizeMaterial(flash.mat, new Vector2(0.5f, 0.5f));
                flash.mat.SetVector(_shotValsProp, new Vector4(1f, 0f, 0f, 0f));
                flash.shotStart = Time.time;
                flash.shotLength = 0.12f;
                flash.active = true;
                if (flash.renderer != null) flash.renderer.enabled = true;
            }
            catch (Exception e) { LogOnce("game-flash-play", e); }
        }

        private void UpdateGameMuzzleFlashes()
        {
            UpdateGameMuzzleFlash(_mgGameFlash);
            UpdateGameMuzzleFlash(_agsGameFlash);
        }

        private void UpdateGameMuzzleFlash(GameMuzzleFlash flash)
        {
            if (flash == null || !flash.active) return;
            float t = (Time.time - flash.shotStart) / Mathf.Max(0.01f, flash.shotLength);
            if (t >= 1f)
            {
                flash.active = false;
                if (flash.renderer != null) flash.renderer.enabled = false;
                return;
            }
            if (flash.fallback)
            {
                if (flash.root != null) flash.root.localScale = Vector3.one * (0.55f * flash.scale * (0.85f + 0.45f * t));
                Color col = new Color(1f, Mathf.Lerp(0.86f, 0.55f, t), Mathf.Lerp(0.58f, 0.24f, t), 1f - t);
                SetFallbackFlashColor(flash.mat, col);
                return;
            }
            if (flash.mat != null && _mfJetLightCurve != null && _mfMoveCurve != null)
            {
                float light = 1f - _mfJetLightCurve.Evaluate(t);
                float move = _mfMoveCurve.Evaluate(t);
                flash.mat.SetVector(_shotValsProp, new Vector4(light, move, 0f, 0f));
            }
        }

        private static Material MakeTracerMaterial(Color color)
        {
            Material mat = null;
            try
            {
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
                var r = tmp.GetComponent<Renderer>();
                if (r != null) mat = r.material;
                Destroy(tmp);
            }
            catch { }
            if (mat != null)
            {
                try
                {
                    mat.color = color;
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", color * 5.0f);
                }
                catch { }
            }
            return mat;
        }

        private TracerInstance MakeTracerInstance(string objName, Material mat, float thickness, float length)
        {
            GameObject go = null;
            try { go = GameObject.CreatePrimitive(PrimitiveType.Cube); } catch { }
            if (go == null) return null;
            go.name = objName;
            try { var col = go.GetComponent<Collider>(); if (col != null) Destroy(col); } catch { }
            var r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            try { if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; } catch { }
            go.transform.SetParent(_tracerRoot, false);
            go.transform.localScale = new Vector3(thickness, thickness, length);
            go.SetActive(false);
            return new TracerInstance { t = go.transform, r = r, active = false, length = length, thickness = thickness };
        }

        private void CreateTracers()
        {
            try
            {
                var rootGo = new GameObject("BtrDrivable_Tracers");
                _tracerRoot = rootGo.transform;
                var matMg = MakeTracerMaterial(new Color(1f, 0.16f, 0.10f));
                var matAgs = MakeTracerMaterial(new Color(1f, 0.12f, 0.06f));
                for (int i = 0; i < 24; i++)
                {
                    var t = MakeTracerInstance("BtrTracer_MG" + i, matMg, 0.035f, 14f);
                    if (t != null) _mgTracers.Add(t);
                }
                for (int i = 0; i < 10; i++)
                {
                    var t = MakeTracerInstance("BtrTracer_AGS" + i, matAgs, 0.07f, 6f);
                    if (t != null) _agsTracers.Add(t);
                }
                if (_cfg.VerboseLog.Value) Log($"tracer pool ready: mg={_mgTracers.Count} ags={_agsTracers.Count}");
            }
            catch (Exception e) { LogOnce("tracers-create", e); }
        }

        private void SpawnTracer(bool ags, Vector3 origin, Vector3 dir)
        {
            try
            {
                if (_cfg == null || !_cfg.TracersEnabled.Value) return;
                var pool = ags ? _agsTracers : _mgTracers;
                TracerInstance tr = null;
                for (int i = 0; i < pool.Count; i++)
                {
                    if (!pool[i].active) { tr = pool[i]; break; }
                }
                if (tr == null) return;

                Ammo ammo = ags ? _ammoAgs : _ammoMg;
                float speed = ags ? 185f : 875f;
                try
                {
                    if (ammo != null && ammo.InitialSpeed > 1f) speed = ammo.InitialSpeed;
                }
                catch { }

                Vector3 d = dir.sqrMagnitude > 1e-8f ? dir.normalized : transform.forward;
                tr.pos = origin;
                tr.vel = d * speed;
                tr.traveled = 0f;
                tr.maxDist = 600f;
                tr.active = true;
                SetTracerVisual(tr, d, 0f);
                if (tr.t != null && !tr.t.gameObject.activeSelf) tr.t.gameObject.SetActive(true);
                if (tr.r != null) tr.r.enabled = true;
            }
            catch (Exception e) { LogOnce("tracer-spawn", e); }
        }

        private static void SetTracerVisual(TracerInstance tr, Vector3 dir, float drawLength)
        {
            if (tr == null || tr.t == null) return;
            Vector3 d = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.forward;
            // The streak only trails the bullet head as far as it has actually travelled, so it never extends behind the muzzle.
            float len = Mathf.Clamp(drawLength, 0.05f, Mathf.Max(0.05f, tr.length));
            tr.t.localScale = new Vector3(tr.thickness, tr.thickness, len);
            tr.t.position = tr.pos - d * (len * 0.5f);
            tr.t.rotation = Quaternion.LookRotation(d);
        }

        private bool TracerSegmentHit(Vector3 origin, Vector3 dir, float dist, out float hitDist)
        {
            hitDist = dist;
            try
            {
                int n = Physics.RaycastNonAlloc(origin, dir, _tracerHitBuf, dist, GetBallisticAimMask(), QueryTriggerInteraction.Ignore);
                float best = dist;
                bool any = false;
                for (int i = 0; i < n; i++)
                {
                    var h = _tracerHitBuf[i];
                    if (h.collider == null) continue;
                    if (h.collider.transform.IsChildOf(transform)) continue;
                    if (h.distance < 0.02f) continue;
                    if (h.distance < best) { best = h.distance; any = true; }
                }
                if (any) { hitDist = best; return true; }
            }
            catch { }
            return false;
        }

        internal bool IsOwnBtrWeapon(Item item)
        {
            if (item == null) return false;
            return ReferenceEquals(item, _itemMgWeapon) || ReferenceEquals(item, _itemAgsWeapon);
        }

        private void UpdateTracers(float dt)
        {
            UpdateTracerPool(_mgTracers, dt, true);
            // 2A72 rounds are fired with per-shot zero gravity, so their tracers must stay on the same straight line.
            UpdateTracerPool(_agsTracers, dt, false);
        }

        private void UpdateTracerPool(List<TracerInstance> pool, float dt, bool useGravity)
        {
            Vector3 gravity = Physics.gravity;
            for (int i = 0; i < pool.Count; i++)
            {
                var t = pool[i];
                if (!t.active) continue;
                if (useGravity) t.vel += gravity * dt;
                Vector3 step = t.vel * dt;
                float stepDist = step.magnitude;
                if (stepDist < 1e-5f) continue;
                Vector3 stepDir = step / stepDist;
                if (TracerSegmentHit(t.pos, stepDir, stepDist, out float hitDist))
                {
                    t.pos += stepDir * hitDist;
                    t.active = false;
                    if (t.r != null) t.r.enabled = false;
                    continue;
                }
                t.pos += step;
                t.traveled += stepDist;
                if (t.traveled >= t.maxDist)
                {
                    t.active = false;
                    if (t.r != null) t.r.enabled = false;
                    continue;
                }
                SetTracerVisual(t, stepDir, t.traveled);
            }
        }

        private void UnsubscribeGlobalBtrEvents()
        {
            if (_sound == null) return;
            try
            {
                var act = _sound._unsubscribeOnDestroy;
                if (act != null)
                {
                    act.Invoke();
                    _sound._unsubscribeOnDestroy = null;
                }
                if (_cfg.VerboseLog.Value) Log("unsubscribed global BTR sound events");
            }
            catch (Exception e) { LogOnce("unsub-btr-events", e); }
        }

        internal bool IsBoardedCompanion(Player p)
        {
            if (p == null) return false;
            for (int i = 0; i < _pitCompanions.Count; i++)
            {
                var c = _pitCompanions[i];
                if (c != null && (c.Boarded || c.Entering || c.Exiting) && ReferenceEquals(c.Player, p)) return true;
            }
            return false;
        }

        private bool IsPitCompanion(Player p)
        {
            if (p == null) return false;
            for (int i = 0; i < _pitCompanions.Count; i++)
            {
                var c = _pitCompanions[i];
                if (c != null && ReferenceEquals(c.Player, p)) return true;
            }
            return false;
        }

        private static bool IsPlayerAliveSafe(Player p)
        {
            try { return p != null && p.HealthController != null && p.HealthController.IsAlive; }
            catch { return false; }
        }

        private void UpdatePitCompanions(float dt)
        {
            if (_mode != BtrMode.Occupied || _player == null) return;
            if (Time.time >= _nextPitScanAt)
            {
                _nextPitScanAt = Time.time + 1.5f;
                var found = PitTeamBridge.GetFollowersOf(_player);
                for (int i = 0; i < found.Count; i++)
                {
                    var h = found[i];
                    if (h == null || h.Bot == null || h.Player == null) continue;
                    bool exists = false;
                    for (int j = 0; j < _pitCompanions.Count; j++)
                    {
                        var e = _pitCompanions[j];
                        if (e != null && (ReferenceEquals(e.Player, h.Player) || ReferenceEquals(e.Bot, h.Bot))) { exists = true; break; }
                    }
                    if (exists) continue;
                    var state = new PitCompanionState
                    {
                        Follower = h.Raw,
                        Bot = h.Bot,
                        Player = h.Player,
                        Slot = _pitCompanions.Count % CompanionSeatLocal.Length,
                        ApproachIndex = _pitApproachCounter++ % 9,
                        StartedAt = Time.time
                    };
                    _pitCompanions.Add(state);
                    Log("pit teammate approaching BTR: " + SafePlayerName(h.Player));
                }
            }
            if (_pitCompanions.Count == 0) return;

            BTRSide side = _side ?? ChooseSide(_player.Position);
            Vector3 door = CompanionDoorPoint(side);
            bool anyUnboarded = false;
            bool anyNearDoor = false;
            for (int i = _pitCompanions.Count - 1; i >= 0; i--)
            {
                var c = _pitCompanions[i];
                if (c == null) { _pitCompanions.RemoveAt(i); continue; }
                if (c.Boarded)
                {
                    EnforcePitCompanionSeated(c);
                    continue;
                }
                if (c.Entering || c.Exiting)
                {
                    anyUnboarded = true;
                    anyNearDoor = true;
                    continue;
                }
                if (c.Bot == null || c.Player == null || c.Bot.IsDead || !IsPlayerAliveSafe(c.Player))
                {
                    _pitCompanions.RemoveAt(i);
                    continue;
                }

                float distToDoor = Vector3.Distance(c.Bot.Position, door);
                if (distToDoor <= CompanionBoardDistance)
                {
                    StartPitCompanionEnter(c, side);
                    anyUnboarded = true;
                    anyNearDoor = true;
                    continue;
                }

                anyUnboarded = true;
                if (distToDoor < 14f) anyNearDoor = true;
                if ((c.Bot.Position - transform.position).sqrMagnitude > 3600f)
                {
                    PitTeamBridge.SetRegroup(c.Follower, 3f, true);
                    _pitCompanions.RemoveAt(i);
                    continue;
                }

                if (Time.time < c.NextOrderAt) continue;
                Vector3 target = CompanionOutsidePoint(side, c.ApproachIndex, false);
                bool movingTo = PitTeamBridge.IsMovingToPoint(c.Follower, out Vector3 activeTarget);
                bool targetMoved = (activeTarget - target).sqrMagnitude > 2.25f || (c.LastTarget - target).sqrMagnitude > 2.25f;
                if (!movingTo || targetMoved)
                {
                    PitTeamBridge.SetMoveToPoint(c.Follower, target, 120f);
                    c.LastTarget = target;
                    c.NextOrderAt = Time.time + 0.75f;
                }
                else
                {
                    c.NextOrderAt = Time.time + 0.4f;
                }
            }

            if (side != null)
            {
                if (!_pitDoorOpened && anyUnboarded && anyNearDoor)
                {
                    try { side.UseDoor(true); _pitDoorOpened = true; } catch { }
                }
                else if (_pitDoorOpened && !anyUnboarded)
                {
                    try { side.UseDoor(false); _pitDoorOpened = false; } catch { }
                }
            }
        }

        private static string SafePlayerName(Player p)
        {
            try { return p != null ? p.Profile.Nickname : "?"; } catch { return "?"; }
        }

        private Vector3 CompanionDoorPoint(BTRSide side)
        {
            Vector3 door = transform.position;
            try
            {
                if (side != null && side._startPoint != null) door = SideDoorAnchor(side);
            }
            catch { }
            try
            {
                if (RaycastWorld(door + Vector3.up * 1.2f, Vector3.down, 5f, out RaycastHit hit)) door.y = hit.point.y;
            }
            catch { }
            return door;
        }

        private Vector3 CompanionOutsidePoint(BTRSide side, int index, bool exit)
        {
            Vector3 door = CompanionDoorPoint(side);
            Vector3 outward = door - transform.position;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.04f) outward = transform.right;
            else outward.Normalize();
            Vector3 lateral = Vector3.Cross(Vector3.up, outward);
            if (lateral.sqrMagnitude < 1e-4f) lateral = transform.right;
            else lateral.Normalize();
            int lateralSlot = (index % 3) - 1;
            int row = index / 3;
            float radial = (exit ? 1.6f : 1.9f) + row * 0.55f;
            Vector3 p = door + outward * radial + lateral * (lateralSlot * 0.9f);
            if (RaycastWorld(p + Vector3.up * 2.2f, Vector3.down, 6f, out RaycastHit hit))
                p = new Vector3(p.x, hit.point.y, p.z);
            try
            {
                if (NavMesh.SamplePosition(p, out NavMeshHit nm, 3.5f, NavMesh.AllAreas)) p = nm.position;
            }
            catch { }
            return p;
        }

        private Transform GetCompanionSeat(int slot)
        {
            if (_companionSeatRoot == null || _companionSeats == null)
            {
                var rootGo = new GameObject("BtrDrivable_CompanionSeats");
                rootGo.transform.SetParent(transform, false);
                rootGo.transform.localPosition = Vector3.zero;
                rootGo.transform.localRotation = Quaternion.identity;
                _companionSeatRoot = rootGo.transform;
                _companionSeats = new Transform[CompanionSeatLocal.Length];
                for (int i = 0; i < CompanionSeatLocal.Length; i++)
                {
                    var go = new GameObject("CompanionSeat" + i);
                    go.transform.SetParent(_companionSeatRoot, false);
                    go.transform.localPosition = CompanionSeatLocal[i];
                    go.transform.localRotation = Quaternion.identity;
                    _companionSeats[i] = go.transform;
                }
            }
            if (slot < 0 || slot >= _companionSeats.Length) slot = 0;
            return _companionSeats[slot];
        }

        private void EnforcePitCompanionSeated(PitCompanionState c)
        {
            if (c == null || c.Player == null) return;
            try
            {
                if (c.Bot != null && c.Bot.BotState != EBotState.NonActive)
                    c.Bot.BotState = EBotState.NonActive;
            }
            catch { }
            try
            {
                var t = c.Player.Transform.Original;
                if (t != null && c.SeatAnchor != null &&
                    (t.parent != c.SeatAnchor || t.localPosition.sqrMagnitude > 0.0004f))
                {
                    t.parent = c.SeatAnchor;
                    t.localPosition = Vector3.zero;
                    t.localRotation = Quaternion.identity;
                }
            }
            catch { }
        }

        private void EnablePitCompanionProtection(PitCompanionState c)
        {
            if (c == null || c.Player == null || c.HasProtection) return;
            try
            {
                var hc = c.Player.HealthController;
                if (hc != null)
                {
                    c.ProtectedHc = hc;
                    c.SavedDamageCoeff = hc.DamageCoeff;
                    c.HasProtection = TrySetDamageCoeff(hc, 0f);
                }
            }
            catch { }
        }

        private void RestorePitCompanionProtection(PitCompanionState c)
        {
            if (c == null) return;
            if (c.HasProtection && c.ProtectedHc != null)
            {
                try { TrySetDamageCoeff(c.ProtectedHc, c.SavedDamageCoeff); } catch { }
            }
            c.HasProtection = false;
            c.ProtectedHc = null;
        }

        private void HidePitCompanionWeapon(PitCompanionState c)
        {
            if (c == null || c.Player == null) return;
            try
            {
                var hc = c.Player.HandsController;
                var weaponGo = hc != null ? hc.ControllerGameObject : null;
                if (weaponGo == null) return;
                _companionRendererBuf.Clear();
                weaponGo.GetComponentsInChildren(true, _companionRendererBuf);
                AddHiddenCompanionRenderers(c);
            }
            catch { }
        }

        private void AddHiddenCompanionRenderers(PitCompanionState c)
        {
            for (int i = 0; i < _companionRendererBuf.Count; i++)
            {
                var r = _companionRendererBuf[i];
                if (r == null || !r.enabled) continue;
                if (c.HiddenRenderers.Contains(r)) continue;
                r.enabled = false;
                c.HiddenRenderers.Add(r);
            }
        }

        private void HidePitCompanionVisuals(PitCompanionState c)
        {
            if (c == null || c.Player == null) return;
            try
            {
                _companionRendererBuf.Clear();
                c.Player.GetComponentsInChildren(true, _companionRendererBuf);
                AddHiddenCompanionRenderers(c);
            }
            catch { }
            try
            {
                var hc = c.Player.HandsController;
                var weaponGo = hc != null ? hc.ControllerGameObject : null;
                if (weaponGo != null)
                {
                    _companionRendererBuf.Clear();
                    weaponGo.GetComponentsInChildren(true, _companionRendererBuf);
                    AddHiddenCompanionRenderers(c);
                }
            }
            catch { }
            try
            {
                c.DisabledColliders.Clear();
                var bones = c.Player.PlayerBones;
                if (bones != null)
                {
                    var parts = bones.BodyPartColliders;
                    if (parts != null)
                    {
                        for (int i = 0; i < parts.Length; i++)
                        {
                            var col = parts[i] != null ? parts[i].Collider : null;
                            if (col != null && col.enabled) { col.enabled = false; c.DisabledColliders.Add(col); }
                        }
                    }
                    var plates = bones.ArmorPlateColliders;
                    if (plates != null)
                    {
                        for (int i = 0; i < plates.Length; i++)
                        {
                            var col = plates[i] != null ? plates[i].Collider : null;
                            if (col != null && col.enabled) { col.enabled = false; c.DisabledColliders.Add(col); }
                        }
                    }
                }
            }
            catch { }
        }

        private void RestorePitCompanionRenderers(PitCompanionState c)
        {
            if (c == null) return;
            for (int i = 0; i < c.HiddenRenderers.Count; i++)
            {
                var r = c.HiddenRenderers[i];
                if (r != null) r.enabled = true;
            }
            c.HiddenRenderers.Clear();
        }

        private void RestorePitCompanionColliders(PitCompanionState c)
        {
            if (c == null) return;
            for (int i = 0; i < c.DisabledColliders.Count; i++)
            {
                var col = c.DisabledColliders[i];
                if (col != null) col.enabled = true;
            }
            c.DisabledColliders.Clear();
        }

        private void AttachPitCompanionToSeat(PitCompanionState c)
        {
            if (c == null || c.Player == null) return;
            c.SeatAnchor = GetCompanionSeat(c.Slot);
            var t = c.Player.Transform.Original;
            if (t != null && c.SeatAnchor != null)
            {
                t.parent = c.SeatAnchor;
                t.localPosition = Vector3.zero;
                t.localRotation = Quaternion.identity;
            }
            else if (c.SeatAnchor != null)
            {
                try { c.Player.Teleport(c.SeatAnchor.position); } catch { }
            }
        }

        private void StartPitCompanionEnter(PitCompanionState c, BTRSide side)
        {
            if (c == null || c.Player == null || c.Bot == null || c.Boarded || c.Entering || c.Exiting) return;
            c.Entering = true;
            c.CancelEnter = false;
            c.Routine = StartCoroutine(PitCompanionEnterRoutine(c, side));
        }

        private IEnumerator PitCompanionEnterRoutine(PitCompanionState c, BTRSide side)
        {
            Player p = c != null ? c.Player : null;
            BotOwner bot = c != null ? c.Bot : null;
            if (p == null || bot == null) { if (c != null) { c.Entering = false; c.Routine = null; } yield break; }
            try { bot.StopMove(); } catch { }
            try { bot.BotState = EBotState.NonActive; } catch { }
            try { p.MovementContext.IsAxesIgnored = true; } catch { }
            try { if (p.CharacterController is SimpleCharacterController scc) scc.IsMoveIgnored = true; } catch { }
            try { p.BtrState = EPlayerBtrState.GoIn; } catch { }
            HidePitCompanionWeapon(c);
            EnablePitCompanionProtection(c);

            try
            {
                if (side != null && side._startPoint != null)
                {
                    side.UseDoor(true);
                    Vector3 door = CompanionDoorPoint(side);
                    AttachAt(p, side._startPoint, door);
                    p.Teleport(door);
                }
            }
            catch { }
            try
            {
                var anim = p.MovementContext.PlayerAnimator;
                anim.SetBtrLayerEnabled(true);
                anim.SetBtrGoIn(false);
            }
            catch { }

            float dur = Mathf.Max(0.2f, _view != null ? _view._goInDurationMs / 1000f : 1.2f);
            float end = Time.time + dur;
            while (Time.time < end)
            {
                if (c.Player == null || c.Bot == null || c.Bot.IsDead) break;
                yield return null;
            }
            if (c.Player == null || c.Bot == null) { c.Entering = false; c.Routine = null; yield break; }

            try
            {
                p.BtrState = EPlayerBtrState.Inside;
                AttachPitCompanionToSeat(c);
                HidePitCompanionVisuals(c);
                c.Entering = false;
                c.Boarded = true;
                c.Routine = null;
                Log("pit teammate boarded BTR: " + SafePlayerName(p));
            }
            catch (Exception e)
            {
                LogOnce("pit-board", e);
                c.Entering = false;
                c.Routine = null;
                yield break;
            }

            if (c.CancelEnter)
            {
                c.CancelEnter = false;
                StartPitCompanionExit(c, side);
            }
        }

        private void StartPitCompanionExit(PitCompanionState c, BTRSide side)
        {
            if (c == null || c.Exiting) return;
            c.Entering = false;
            c.Boarded = false;
            c.Exiting = true;
            c.CancelEnter = false;
            _pitExitingCount++;
            _pitExitInProgress = true;
            c.Routine = StartCoroutine(PitCompanionExitRoutine(c, side));
        }

        private IEnumerator PitCompanionExitRoutine(PitCompanionState c, BTRSide side)
        {
            Player p = c != null ? c.Player : null;
            BotOwner bot = c != null ? c.Bot : null;
            if (p != null)
            {
                try { p.BtrState = EPlayerBtrState.GoOut; } catch { }
                RestorePitCompanionRenderers(c);
                try
                {
                    if (side != null && side._startPoint != null)
                    {
                        side.UseDoor(true);
                        Vector3 door = CompanionDoorPoint(side);
                        AttachAt(p, side._startPoint, door);
                        p.Teleport(door);
                    }
                }
                catch { }
                try { p.MovementContext.PlayerAnimator.SetBtrGoOut(false); } catch { }
                float dur = Mathf.Max(0.2f, _view != null ? _view._goOutDurationMs / 1000f : 1.2f);
                float end = Time.time + dur;
                while (Time.time < end)
                {
                    if (p == null || bot == null || bot.IsDead) break;
                    yield return null;
                }
                FinishPitCompanionExit(c, side, true);
            }
            else
            {
                if (c != null) { c.Exiting = false; c.Routine = null; }
                _pitExitingCount = Mathf.Max(0, _pitExitingCount - 1);
            }
        }

        private void FinishPitCompanionExit(PitCompanionState c, BTRSide side, bool decrementCounter)
        {
            if (c == null) return;
            Player p = c.Player;
            BotOwner bot = c.Bot;
            if (p != null)
            {
                try { p.MovementContext.PlayerAnimator.SetBtrLayerEnabled(false); } catch { }
                Vector3 outPos = CompanionOutsidePoint(side, c.ApproachIndex, true);
                var t = p.Transform.Original;
                if (t != null) t.parent = null;
                try { p.Teleport(outPos); } catch { if (t != null) t.position = outPos; }
                RestorePitCompanionRenderers(c);
                RestorePitCompanionColliders(c);
                RestorePitCompanionProtection(c);
                try { p.BtrState = EPlayerBtrState.Outside; } catch { }
                try { p.MovementContext.IsAxesIgnored = false; } catch { }
                try { if (p.CharacterController is SimpleCharacterController scc) scc.IsMoveIgnored = false; } catch { }
            }
            if (bot != null)
            {
                try { bot.BotState = EBotState.Active; } catch { }
                try { bot.MovementResume(); } catch { }
            }
            if (c.Follower != null) PitTeamBridge.SetRegroup(c.Follower, 4f, true);
            c.Boarded = false;
            c.Entering = false;
            c.Exiting = false;
            c.CancelEnter = false;
            c.Routine = null;
            if (p != null) Log("pit teammate exited BTR: " + SafePlayerName(p));
            _pitCompanions.Remove(c);
            if (decrementCounter) _pitExitingCount = Mathf.Max(0, _pitExitingCount - 1);
            _pitExitInProgress = HasActivePitCompanionExit();
        }

        private void BeginPitCompanionsExit(BTRSide side)
        {
            if (_pitCompanions.Count == 0) { _pitExitInProgress = false; return; }
            _pitExitInProgress = true;
            for (int i = _pitCompanions.Count - 1; i >= 0; i--)
            {
                var c = _pitCompanions[i];
                if (c == null) { _pitCompanions.RemoveAt(i); continue; }
                if (c.Exiting) continue;
                if (c.Boarded) StartPitCompanionExit(c, side);
                else if (c.Entering) c.CancelEnter = true;
                else
                {
                    if (c.Follower != null) PitTeamBridge.SetRegroup(c.Follower, 3f, true);
                    _pitCompanions.RemoveAt(i);
                }
            }
        }

        private bool HasActivePitCompanionExit()
        {
            if (_pitExitingCount > 0) return true;
            for (int i = 0; i < _pitCompanions.Count; i++)
            {
                var c = _pitCompanions[i];
                if (c != null && (c.Entering || c.Exiting)) return true;
            }
            return false;
        }

        private void StopPitCompanionRoutine(PitCompanionState c)
        {
            if (c == null || c.Routine == null) return;
            try { StopCoroutine(c.Routine); } catch { }
            c.Routine = null;
        }

        private void ReleasePitCompanionsImmediate(BTRSide side)
        {
            if (_pitCompanions.Count > 0)
            {
                for (int i = _pitCompanions.Count - 1; i >= 0; i--)
                {
                    var c = _pitCompanions[i];
                    if (c == null) continue;
                    if (c.Boarded || c.Entering || c.Exiting)
                    {
                        StopPitCompanionRoutine(c);
                        FinishPitCompanionExit(c, side, false);
                    }
                    else if (c.Follower != null) PitTeamBridge.SetRegroup(c.Follower, 3f, true);
                }
                _pitCompanions.Clear();
            }
            _pitExitingCount = 0;
            _pitExitInProgress = false;
            _pitDoorOpened = false;
        }

        private void UpdatePedestrianHits()
        {
            if (_view == null) return;
            if (Mathf.Abs(_speed) < 1.5f) return;
            GameWorld gw = null;
            try { gw = Singleton<GameWorld>.Instance; } catch { }
            if (gw == null) return;
            var list = gw.AllAlivePlayersList;
            if (list == null) return;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var p = list[i];
                if (p == null || p == _player || p.IsYourPlayer) continue;
                if (IsPitCompanion(p)) continue;
                bool alive = false;
                try { alive = p.HealthController != null && p.HealthController.IsAlive; } catch { }
                if (!alive) continue;
                Vector3 local = transform.InverseTransformPoint(p.Position);
                if (Mathf.Abs(local.x) > 1.35f) continue;
                if (local.z < -4.0f || local.z > 3.7f) continue;
                if (local.y < -1.8f || local.y > 2.5f) continue;
                HitPedestrian(p);
            }
        }

        private void HitPedestrian(Player p)
        {
            try
            {
                var bones = p.PlayerBones;
                var parts = bones != null ? bones.BodyPartColliders : null;
                if (parts == null || _player == null) return;
                if (_runOverBridge == null || !ReferenceEquals(_runOverBridge.iPlayer, _player))
                {
                    try
                    {
                        var gw = Singleton<GameWorld>.Instance;
                        _runOverBridge = gw != null ? gw.GetAlivePlayerBridgeByRaidID(_player.RaidId) : null;
                    }
                    catch { _runOverBridge = null; }
                }
                bool hit = false;
                for (int i = 0; i < parts.Length; i++)
                {
                    var part = parts[i];
                    if (part == null || part.BodyPartType != EBodyPart.Head) continue;
                    Vector3 dir = transform.position - p.Position;
                    dir.y = 0f;
                    dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : transform.forward;
                    var di = new DamageInfo
                    {
                        DamageType = EDamageType.Btr,
                        Damage = 100f,
                        PenetrationPower = 100f,
                        Direction = dir,
                        HitCollider = part.Collider,
                        HitNormal = Vector3.zero,
                        HitPoint = part.Collider != null ? part.Collider.transform.position : p.Position,
                        HittedBallisticCollider = part,
                        Player = _runOverBridge,
                        IsForwardHit = true
                    };
                    part.ApplyHit(di, ShotId.EMPTY_SHOT_ID);
                    hit = true;
                }
                if (hit && _cfg.VerboseLog.Value) Log("ran over " + p.ProfileId);
            }
            catch (Exception e) { LogOnce("run-over", e); }
        }

        private void UpdateSeatTuning()
        {
            if (!Input.GetKey(KeyCode.LeftAlt)) return;
            float dx = 0f, dy = 0f, dz = 0f;
            if (Input.GetKeyDown(KeyCode.LeftArrow)) dx -= 0.05f;
            if (Input.GetKeyDown(KeyCode.RightArrow)) dx += 0.05f;
            if (Input.GetKeyDown(KeyCode.DownArrow)) dy -= 0.05f;
            if (Input.GetKeyDown(KeyCode.UpArrow)) dy += 0.05f;
            if (Input.GetKeyDown(KeyCode.PageUp)) dz += 0.05f;
            if (Input.GetKeyDown(KeyCode.PageDown)) dz -= 0.05f;
            if (dx == 0f && dy == 0f && dz == 0f) return;

            _seatOffset += new Vector3(dx, dy, dz);
            if (_seatAnchor != null) _seatAnchor.localPosition = _seatOffset;
            BtrDrivablePlugin.Log.LogInfo($"[Btr] seat anchor SeatOffsetX={_seatOffset.x:0.###} SeatOffsetY={_seatOffset.y:0.###} SeatOffsetZ={_seatOffset.z:0.###}");
        }

        private void LogTurretDebug()
        {
            try
            {
                string s = $"[Btr] dbg: camYaw={_camYaw:0.#} camPitch={_camPitch:0.#} turretYaw={_turretYaw:0.#} turretPitch={_turretPitch:0.#}";
                var t = _view != null ? _view.turret : null;
                if (t != null)
                {
                    s += $" viewY={t.transform.localEulerAngles.y:0.#}";
                    if (t.gunsBlockRoot != null) s += $" gunsX={t.gunsBlockRoot.localEulerAngles.x:0.#}";
                    if (t.machineGunRoot != null)
                    {
                        Vector3 f = t.machineGunRoot.forward;
                        s += $" gunFwd=({f.x:0.##},{f.y:0.##},{f.z:0.##})";
                    }
                }
                Log(s);
            }
            catch (Exception e) { LogOnce("dbg", e); }
        }

        private void CreateLights()
        {
            _lightL = MakeLight("BtrDrivable_HeadlightL", new Vector3(-1.20f, 1.77f, 3.36f));
            _lightR = MakeLight("BtrDrivable_HeadlightR", new Vector3(1.20f, 1.77f, 3.32f));

            _glowHeadL = MakeGlow("BtrDrivable_HeadGlowL", new Vector3(-1.20f, 1.77f, 3.34f), new Vector3(0.20f, 0.20f, 0.05f), new Color(1f, 0.96f, 0.80f));
            _glowHeadR = MakeGlow("BtrDrivable_HeadGlowR", new Vector3(1.20f, 1.77f, 3.32f), new Vector3(0.20f, 0.20f, 0.05f), new Color(1f, 0.96f, 0.80f));

            _glowTailL = MakeGlowBox("BtrDrivable_TailGlowL", new Vector3(-1.016f, 1.813f, -3.885f), new Vector3(0.38f, 0.17f, 0.03f), new Color(1f, 0.08f, 0.05f));
            _glowTailR = MakeGlowBox("BtrDrivable_TailGlowR", new Vector3(1.016f, 1.813f, -3.885f), new Vector3(0.38f, 0.17f, 0.03f), new Color(1f, 0.08f, 0.05f));
            _tailL = MakePointLight("BtrDrivable_TailL", new Vector3(-1.016f, 1.813f, -4.02f), new Color(1f, 0.10f, 0.06f), 4.5f, 1.3f);
            _tailR = MakePointLight("BtrDrivable_TailR", new Vector3(1.016f, 1.813f, -4.02f), new Color(1f, 0.10f, 0.06f), 4.5f, 1.3f);
        }

        private Renderer MakeGlow(string objName, Vector3 localPos, Vector3 scale, Color color)
        {
            GameObject go = null;
            try { go = GameObject.CreatePrimitive(PrimitiveType.Sphere); } catch { }
            if (go == null) return null;
            go.name = objName;
            try { var col = go.GetComponent<Collider>(); if (col != null) Destroy(col); } catch { }
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (r == null) return null;
            try
            {
                var m = r.material;
                m.color = color;
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", color * 3.0f);
            }
            catch { }
            r.enabled = false;
            return r;
        }

        private Renderer MakeGlowBox(string objName, Vector3 localPos, Vector3 scale, Color color)
        {
            GameObject go = null;
            try { go = GameObject.CreatePrimitive(PrimitiveType.Cube); } catch { }
            if (go == null) return null;
            go.name = objName;
            try { var col = go.GetComponent<Collider>(); if (col != null) Destroy(col); } catch { }
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (r == null) return null;
            try
            {
                var m = r.material;
                m.color = color;
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", color * 3.0f);
            }
            catch { }
            r.enabled = false;
            return r;
        }

        private Light MakePointLight(string objName, Vector3 localPos, Color color, float range, float intensity)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = range;
            l.intensity = intensity;
            l.color = color;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.Auto;
            l.enabled = false;
            return l;
        }

        private Light MakeLight(string objName, Vector3 localPos)
        {
            var go = new GameObject(objName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(5f, 0f, 0f);
            var l = go.AddComponent<Light>();
            l.type = LightType.Spot;
            l.range = 55f;
            l.spotAngle = 64f;
            l.intensity = 2.4f;
            l.color = new Color(1f, 0.96f, 0.84f);
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.Auto;
            l.enabled = false;
            return l;
        }

        internal static bool IsGameNight()
        {
            try
            {
                var gw = Singleton<GameWorld>.Instance;
                if (gw != null && gw.GameDateTime != null)
                {
                    int hour = gw.GameDateTime.Calculate().Hour;
                    return hour >= 19 || hour < 6;
                }
            }
            catch { }
            return false;
        }

        internal static void CreateHangingHeadlights(Transform parent)
        {
            if (parent == null) return;
            CreateHangingHeadlight(parent, "BtrDropHeadlightL", new Vector3(-1.20f, 1.77f, 3.36f), new Vector3(-1.20f, 1.77f, 3.34f));
            CreateHangingHeadlight(parent, "BtrDropHeadlightR", new Vector3(1.20f, 1.77f, 3.32f), new Vector3(1.20f, 1.77f, 3.32f));
        }

        private static void CreateHangingHeadlight(Transform parent, string objName, Vector3 lightPos, Vector3 glowPos)
        {
            var lightGo = new GameObject(objName);
            lightGo.transform.SetParent(parent, false);
            lightGo.transform.localPosition = lightPos;
            lightGo.transform.localRotation = Quaternion.Euler(5f, 0f, 0f);
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Spot;
            l.range = 55f;
            l.spotAngle = 64f;
            l.intensity = 2.4f;
            l.color = new Color(1f, 0.96f, 0.84f);
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.Auto;
            GameObject glowGo = null;
            try { glowGo = GameObject.CreatePrimitive(PrimitiveType.Sphere); } catch { }
            if (glowGo == null) return;
            glowGo.name = objName + "Glow";
            var col = glowGo.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            glowGo.transform.SetParent(parent, false);
            glowGo.transform.localPosition = glowPos;
            glowGo.transform.localScale = new Vector3(0.20f, 0.20f, 0.05f);
            var r = glowGo.GetComponent<Renderer>();
            if (r != null)
            {
                try
                {
                    var m = r.material;
                    var c = new Color(1f, 0.96f, 0.80f);
                    m.color = c;
                    m.EnableKeyword("_EMISSION");
                    m.SetColor("_EmissionColor", c * 3f);
                }
                catch { }
            }
        }

        private void SetLightsEnabled(bool on)
        {
            _lightsOn = on;
            if (_lightL != null) _lightL.enabled = on;
            if (_lightR != null) _lightR.enabled = on;
            if (_tailL != null) _tailL.enabled = on;
            if (_tailR != null) _tailR.enabled = on;
            if (_glowHeadL != null) _glowHeadL.enabled = on;
            if (_glowHeadR != null) _glowHeadR.enabled = on;
            if (_glowTailL != null) _glowTailL.enabled = on;
            if (_glowTailR != null) _glowTailR.enabled = on;
        }

        private void ToggleLights()
        {
            SetLightsEnabled(!_lightsOn);
        }

        private void CreateHorn()
        {
            var go = new GameObject("BtrDrivable_Horn");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 1.9f, 2.9f);
            _hornSource = go.AddComponent<AudioSource>();
            _hornSource.spatialBlend = 1f;
            _hornSource.minDistance = 4f;
            _hornSource.maxDistance = 140f;
            _hornSource.rolloffMode = AudioRolloffMode.Linear;
            _hornSource.playOnAwake = false;

            var crashGo = new GameObject("BtrDrivable_CrashSound");
            crashGo.transform.SetParent(transform, false);
            crashGo.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            _crashSource = crashGo.AddComponent<AudioSource>();
            _crashSource.spatialBlend = 1f;
            _crashSource.minDistance = 5f;
            _crashSource.maxDistance = 90f;
            _crashSource.rolloffMode = AudioRolloffMode.Linear;
            _crashSource.playOnAwake = false;

            var crashClips = new List<AudioClip>();
            string[] impactFiles =
            {
                "btr_movement_suspension_impact_outdoor_01.wav",
                "btr_movement_suspension_impact_outdoor_03.wav",
                "btr_movement_suspension_impact_outdoor_04.wav"
            };
            for (int i = 0; i < impactFiles.Length; i++)
            {
                var c = LoadOriginalClip(impactFiles[i]);
                if (c != null) crashClips.Add(c);
            }
            _crashClips = crashClips.ToArray();
        }

        private void PlayCrashSound(float strength)
        {
            try
            {
                if (_crashSource == null) return;
                AudioClip clip = null;
                if (_crashClips != null && _crashClips.Length > 0)
                    clip = _crashClips[UnityEngine.Random.Range(0, _crashClips.Length)];
                if (clip == null && _sound != null)
                {
                    try
                    {
                        var susp = _sound._suspensionController;
                        if (susp == null) susp = _sound.GetComponentInChildren<SoundSuspensionController>(true);
                        if (susp != null) clip = susp.GetImpactClip();
                    }
                    catch { }
                }
                if (clip == null)
                {
                    LogOnce("crash-sound-clip", new Exception("no BTR impact clip available"));
                    return;
                }
                if (_crashSource.outputAudioMixerGroup == null)
                {
                    try
                    {
                        if (MonoBehaviourSingleton<BetterAudio>.Instantiated)
                        {
                            var mixer = MonoBehaviourSingleton<BetterAudio>.Instance.VehicleOutMixer;
                            if (mixer != null) _crashSource.outputAudioMixerGroup = mixer;
                        }
                    }
                    catch { }
                }
                float volume = Mathf.Clamp(0.6f + strength * 0.4f, 0.6f, 1f);
                _crashSource.pitch = UnityEngine.Random.Range(0.85f, 1.05f);
                _crashSource.PlayOneShot(clip, volume);
                if (!_crashSoundLogged)
                {
                    _crashSoundLogged = true;
                    Log($"crash sound played: {clip.name} vol={volume:0.00} pitch={_crashSource.pitch:0.00}");
                }
            }
            catch (Exception e) { LogOnce("crash-sound", e); }
        }

        private void PlayHorn()
        {
            if (_hornCooldown > 0f || _hornSource == null || _sound == null) return;
            var clips = _sound._readyToDepartureClips;
            if (clips == null || clips.Count == 0) return;
            var clip = clips[UnityEngine.Random.Range(0, clips.Count)];
            if (clip == null) return;
            _hornCooldown = Mathf.Max(0.6f, clip.length);
            _hornSource.PlayOneShot(clip, 1f);
        }

        private static bool TrySetDamageCoeff(IHealthController hc, float value)
        {
            if (hc == null) return false;
            try
            {
                if (hc is ActiveHealthController ahc)
                {
                    ahc.SetDamageCoeff(value);
                    return true;
                }
            }
            catch { }
            try
            {
                for (var t = hc.GetType(); t != null; t = t.BaseType)
                {
                    var p = t.GetProperty("DamageCoeff", BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
                    if (p != null && p.CanWrite)
                    {
                        p.SetValue(hc, value, null);
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private void ProtectPlayer(Player p)
        {
            try
            {
                var hc = p != null ? p.HealthController : null;
                if (hc == null) return;
                _protectedHc = hc;
                _savedDamageCoeff = hc.DamageCoeff;
                _protected = TrySetDamageCoeff(hc, 0f);
                if (!_protected) LogOnce("damage-coeff", new Exception("DamageCoeff setter not found on " + hc.GetType().Name));
            }
            catch (Exception e) { LogOnce("protect", e); }
        }

        private void RestorePlayerProtection()
        {
            if (!_protected || _protectedHc == null) { _protected = false; _protectedHc = null; return; }
            try { TrySetDamageCoeff(_protectedHc, _savedDamageCoeff); } catch { }
            _protected = false;
            _protectedHc = null;
        }

        private void HidePlayerBody(Player p)
        {
            if (p == null) return;
            try
            {
                _rendererScanBuf.Clear();
                p.GetComponentsInChildren(true, _rendererScanBuf);
                for (int i = 0; i < _rendererScanBuf.Count; i++)
                {
                    var r = _rendererScanBuf[i];
                    if (r == null || !r.enabled) continue;
                    r.enabled = false;
                    _hiddenRenderers.Add(r);
                }
            }
            catch (Exception e) { LogOnce("hide-body", e); }
        }

        private void RestorePlayerBody()
        {
            if (_hiddenRenderers.Count == 0) return;
            try
            {
                for (int i = 0; i < _hiddenRenderers.Count; i++)
                {
                    var r = _hiddenRenderers[i];
                    if (r != null) r.enabled = true;
                }
            }
            catch { }
            _hiddenRenderers.Clear();
        }

        private void DisablePlayerHitColliders(Player p)
        {
            if (p == null) return;
            try
            {
                var bones = p.PlayerBones;
                if (bones == null) return;
                var parts = bones.BodyPartColliders;
                if (parts != null)
                {
                    for (int i = 0; i < parts.Length; i++)
                        DisableOneHitCollider(parts[i] != null ? parts[i].Collider : null);
                }
                var plates = bones.ArmorPlateColliders;
                if (plates != null)
                {
                    for (int i = 0; i < plates.Length; i++)
                        DisableOneHitCollider(plates[i] != null ? plates[i].Collider : null);
                }
            }
            catch (Exception e) { LogOnce("disable-hit-colliders", e); }
        }

        private void DisableOneHitCollider(Collider c)
        {
            if (c == null || !c.enabled) return;
            if (_disabledHitColliders.Contains(c)) return;
            c.enabled = false;
            _disabledHitColliders.Add(c);
        }

        private void RestorePlayerHitColliders()
        {
            if (_disabledHitColliders.Count == 0) return;
            try
            {
                for (int i = 0; i < _disabledHitColliders.Count; i++)
                {
                    var c = _disabledHitColliders[i];
                    if (c != null) c.enabled = true;
                }
            }
            catch { }
            _disabledHitColliders.Clear();
        }

        internal void UpdateChaseCamera(Transform cam, float dt)
        {
            if (cam == null || _cfg == null) return;
            if (dt <= 0f) dt = Time.deltaTime;
            if (dt <= 0f) dt = 0.016f;
            int chaseFrame = Time.frameCount;
            if (chaseFrame == _lastChaseFrame)
            {
                // Several hooks call this in the same frame; reuse the result computed once per frame.
                if (_chaseCacheValid && ReferenceEquals(_chaseCacheCam, cam))
                {
                    cam.SetPositionAndRotation(_chaseCachePos, _chaseCacheRot);
                    return;
                }
                dt = 0.0001f;
            }
            else _lastChaseFrame = chaseFrame;
            if (!_cameraHookDiagLogged)
            {
                _cameraHookDiagLogged = true;
                Log($"camera hook active: cam={(cam != null ? cam.name : "null")} dist={_cfg.CameraDistance.Value} height={_cfg.CameraHeight.Value} fov={_cfg.CameraFov.Value} scope={_scopeViewActive}");
            }

            if (_scopeViewActive && _agsMuzzleT != null)
            {
                Vector3 gunFwd = _agsMuzzleT.up;
                if (gunFwd.sqrMagnitude > 1e-6f)
                {
                    gunFwd.Normalize();
                    Vector3 muzzleTip = _agsMuzzleT.TransformPoint(0f, BarrelLength, 0f);
                    Vector3 gunOrigin = muzzleTip;
                    if (_cfg != null) gunOrigin += transform.up * _cfg.AgsMuzzleVerticalOffset.Value;
                    float zeroDist = _cfg != null ? Mathf.Clamp(_cfg.CrosshairZeroDistance.Value, 10f, 500f) : 50f;
                    Vector3 scopeAnchor = gunOrigin + gunFwd * zeroDist;
                    Vector3 scopePos = muzzleTip + transform.up * ScopeCameraHeightAboveBarrel + gunFwd * ScopeCameraForwardOffset;
                    Vector3 scopeUp = transform.up;
                    if (Mathf.Abs(Vector3.Dot(scopeUp, gunFwd)) > 0.98f) scopeUp = transform.right;
                    Vector3 lookDir = scopeAnchor - scopePos;
                    if (lookDir.sqrMagnitude < 0.01f) lookDir = gunFwd;
                    Quaternion scopeRot = Quaternion.LookRotation(lookDir.normalized, scopeUp);
                    cam.SetPositionAndRotation(scopePos, scopeRot);
                    _chaseCacheValid = true; _chaseCacheCam = cam; _chaseCachePos = scopePos; _chaseCacheRot = scopeRot;
                    UpdateChaseCameraFov(cam, dt);
                    return;
                }
            }

            float dist = Mathf.Max(4.5f, _cfg.CameraDistance.Value);
            float camH = Mathf.Clamp(_cfg.CameraHeight.Value, 1.5f, 12f);
            float aimH = _cfg.CameraAimHeight.Value;

            Vector3 pivot = transform.position;
            Vector3 flatDir = Quaternion.Euler(0f, _camYaw, 0f) * Vector3.forward;
            Vector3 anchor = pivot + Vector3.up * camH;
            Vector3 desired = anchor - flatDir * dist;

            Vector3 dir = desired - anchor;
            float len = dir.magnitude;
            if (len > 0.05f && RaycastWorld(anchor, dir / len, len, out RaycastHit hit))
                desired = hit.point + hit.normal * 0.35f;

            if (RaycastWorld(desired + Vector3.up * 2.5f, Vector3.down, 8f, out RaycastHit gh))
                desired.y = Mathf.Max(desired.y, gh.point.y + 0.45f);

            if (!_camPosInit || (_camPos - desired).sqrMagnitude > 400f)
            {
                _camPosInit = true;
                _camPos = desired;
            }
            else
            {
                float k = 1f - Mathf.Exp(-Mathf.Max(0.1f, _cfg.CameraPosSmooth.Value) * dt);
                _camPos = Vector3.Lerp(_camPos, desired, Mathf.Clamp01(k));
            }

            Vector3 aimDir = Quaternion.Euler(_camPitch, _camYaw, 0f) * Vector3.forward;
            Vector3 aimPoint = pivot + Vector3.up * aimH + aimDir * 150f;
            Vector3 toAim = aimPoint - _camPos;
            Quaternion rot = toAim.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(toAim, Vector3.up)
                : Quaternion.Euler(_camPitch, _camYaw, 0f);
            Vector3 finalPos = _camPos;
            Quaternion finalRot = rot;
            if (_impactShake > 0.001f)
            {
                float tt = Time.time * 38f;
                float nx = Mathf.PerlinNoise(tt, 1.7f) - 0.5f;
                float ny = Mathf.PerlinNoise(5.3f, tt) - 0.5f;
                float nz = Mathf.PerlinNoise(tt, 9.1f) - 0.5f;
                Vector3 rRight = rot * Vector3.right, rUp = rot * Vector3.up;
                finalPos = _camPos + (rRight * nx + rUp * ny) * (2f * _impactShake);
                finalRot = rot * Quaternion.Euler(ny * _impactShake * 45f, nx * _impactShake * 35f, nz * _impactShake * 25f);
            }
            cam.SetPositionAndRotation(finalPos, finalRot);
            _chaseCacheValid = true; _chaseCacheCam = cam; _chaseCachePos = finalPos; _chaseCacheRot = finalRot;
            UpdateChaseCameraFov(cam, dt);
        }

        private void UpdateChaseCameraFov(Transform cam, float dt)
        {
            Camera camComp = null;
            if (cam != null)
            {
                if (ReferenceEquals(_fovCamTrans, cam)) camComp = _fovCamComp;
                if (camComp == null)
                {
                    camComp = cam.GetComponent<Camera>();
                    _fovCamTrans = cam;
                    _fovCamComp = camComp;
                }
            }
            if (camComp == null) return;
            if (_nativeFov <= 1f) _nativeFov = camComp.fieldOfView > 1f ? camComp.fieldOfView : 60f;
            _baseFov = Mathf.Clamp(_cfg.CameraFov.Value, 35f, 110f);
            float targetFov = _baseFov;
            if (_cfg.ZoomEnabled.Value && _scopeViewActive)
            {
                float minFactor = Mathf.Clamp(_cfg.ZoomFactorMin.Value, 0.05f, 1f);
                targetFov = Mathf.Lerp(_baseFov, _baseFov * minFactor, Mathf.Clamp01(_zoom));
            }
            if (_currentFov <= 1f) _currentFov = targetFov;
            _currentFov = Mathf.Lerp(_currentFov, targetFov, Mathf.Clamp01(1f - Mathf.Exp(-14f * dt)));
            camComp.fieldOfView = _currentFov;
        }

        private void RestoreCameraZoom(Player player = null)
        {
            try
            {
                var p = player != null ? player : (_player != null ? _player : GamePlayerOwner.MyPlayer);
                float restoreFov = _nativeFov > 1f ? _nativeFov : _baseFov;
                if (p != null && restoreFov > 1f)
                {
                    var pcc = p.GetComponent<PlayerCameraController>();
                    var cam = pcc != null ? pcc.Camera : null;
                    if (cam != null) cam.fieldOfView = restoreFov;
                }
            }
            catch { }
            _zoom = 0f;
            _baseFov = 0f;
            _currentFov = 0f;
            _nativeFov = 0f;
        }

        public bool CanEnter(Player player)
        {
            if (_mode != BtrMode.Parked || _destroyed || player == null) return false;
            if (player.BtrState != EPlayerBtrState.Outside) return false;
            return InEnterRange(player);
        }

        public bool InEnterRange(Player player)
        {
            if (player == null) return false;
            Vector3 local = transform.InverseTransformPoint(player.Position);
            return Mathf.Abs(local.x) <= 2.7f && local.z >= -5.2f && local.z <= 5.2f && local.y >= -1.6f && local.y <= 4.5f;
        }

        public void BeginEnter(Player player)
        {
            if (_mode != BtrMode.Parked || _destroyed || player == null) return;
            StartCoroutine(EnterRoutine(player));
        }

        public void BeginExit()
        {
            if (_mode != BtrMode.Occupied) return;
            StartCoroutine(ExitRoutine());
        }

        private static void RaiseInteractions(Player player)
        {
            BtrInteractionBridge.RaisePossibleInteractionsChanged(player);
        }

        private void ApplyBtrLook(Player player, Vector3 target, Vector3 start)
        {
            try
            {
                var mc = player.MovementContext;
                Vector2 look = mc.CalculateLookAtDirection(target, start);
                mc.SetDirectlyLookRotations(look, look);
            }
            catch (Exception e) { LogOnce("btr-look", e); }
        }

        private bool IsNativeExitLook()
        {
            return _cfg != null && string.Equals(_cfg.ExitLookMode.Value, "Native", StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyLevelExitLook(Player player, BTRSide side)
        {
            if (player == null || side == null || side._startPoint == null || side._goOutPoint == null) return;
            try
            {
                Vector3 s = _exitAnchorValid ? _exitAnchor : side._startPoint.position;
                Vector3 d = side._goOutPoint.position - side._startPoint.position;
                d.y = 0f;
                if (d.sqrMagnitude < 1e-4f) d = -transform.right;
                d.Normalize();

                float ry = s.y + 1.2f;
                try
                {
                    if (player.PlayerBones != null && player.PlayerBones.Ribcage != null)
                        ry = player.PlayerBones.Ribcage.position.y;
                }
                catch { }

                var mc = player.MovementContext;
                Vector2 look = mc.CalculateLookAtDirection(new Vector3(s.x + d.x * 10f, ry, s.z + d.z * 10f), s);
                mc.SetDirectlyLookRotations(look, look);
            }
            catch (Exception e) { LogOnce("exit-look", e); }
        }

        private static void TryApplyChaseCamera(Camera cam, string source)
        {
            try
            {
                if (cam == null) return;
                var mgr = BtrDrivableManager.Active;
                var vehicle = mgr != null ? mgr.Vehicle : null;
                if (vehicle == null || !vehicle.IsOccupied) return;
                Camera main = null;
                try
                {
                    var cm = CameraManager.Instance;
                    main = cm != null ? cm.Camera : null;
                }
                catch { }
                if (main != null && cam != main)
                {
                    string nm = cam.name ?? string.Empty;
                    if (nm.IndexOf("FPS Camera", StringComparison.OrdinalIgnoreCase) < 0) return;
                }
                vehicle.UpdateChaseCamera(cam.transform, Time.deltaTime);
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("camera-" + source, e); }
        }

        internal static void ApplyChaseCameraLateUpdate(PlayerCameraController pcc)
        {
            try
            {
                if (pcc == null) return;
                var cam = pcc.Camera;
                if (cam == null) return;
                if (!_lateHookDiagLogged)
                {
                    var mgr = BtrDrivableManager.Active;
                    if (mgr != null && mgr.Vehicle != null && mgr.Vehicle.IsOccupied)
                    {
                        _lateHookDiagLogged = true;
                        Log($"camera late hook active: cam={cam.name}");
                    }
                }
                TryApplyChaseCamera(cam, "late");
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("camera-late", e); }
        }

        internal static void ApplyChaseCameraHook(string source)
        {
            try
            {
                var cm = CameraManager.Instance;
                var cam = cm != null ? cm.Camera : null;
                if (cam == null) return;
                if (source == "renderstack" && !_renderStackHookDiagLogged)
                {
                    var mgr = BtrDrivableManager.Active;
                    if (mgr != null && mgr.Vehicle != null && mgr.Vehicle.IsOccupied)
                    {
                        _renderStackHookDiagLogged = true;
                        Log($"camera render-stack hook active: cam={cam.name}");
                    }
                }
                TryApplyChaseCamera(cam, source);
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("camera-" + source, e); }
        }
        internal static void EnsureChaseCameraHook()
        {
            try
            {
                if (_preCullHookReady) return;
                _preCullCallback = (Camera.CameraCallback)(System.Action<Camera>)OnCameraPreCull;
                Camera.onPreCull = Camera.onPreCull + _preCullCallback;
                _preCullHookReady = true;
                if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogInfo("[Btr] camera pre-cull hook installed");
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("camera-hook", e); }
        }

        private static void OnCameraPreCull(Camera cam)
        {
            TryApplyChaseCamera(cam, "precull");
        }
        private static void EnableChaseCamera(Player player)
        {
            try
            {
                if (player == null) return;
                if (player.GetComponent<PlayerCameraController>() == null)
                    PlayerCameraController.Create(player);
                EnsureChaseCameraHook();
                Log("chase camera enabled");
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("chase-on", e); }
        }

        private static void DisableChaseCamera(Player player)
        {
            try
            {
                if (player == null) return;
                var pcc = player.GetComponent<PlayerCameraController>();
                if (pcc != null && pcc._currentCameraState is BtrChaseCameraState)
                    pcc.InitiateOperation<FirstPersonCameraState>();
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("chase-off", e); }
        }

        private IEnumerator EnterRoutine(Player player)
        {
            _mode = BtrMode.Entering;
            _player = player;
            _side = ResolveSide(player);
            _view.BtrState = EBtrState.Running;
            Log("enter: start");

            try
            {
                var mc = player.MovementContext;
                player.BtrState = EPlayerBtrState.GoIn;
                RaiseInteractions(player);
                mc.IsAxesIgnored = true;
                if (player.CharacterController is SimpleCharacterController scc) scc.IsMoveIgnored = true;
                GamePlayerOwner.AddIgnoreInputCommands(_view._disabledInput);
                player.HideWeapon();

                if (_side != null && _side._startPoint != null)
                {
                    _side.UseDoor(true);
                    _exitAnchor = SideDoorAnchor(_side);
                    _exitAnchorValid = true;
                    AttachAt(player, _side._startPoint, _exitAnchor);
                    player.Teleport(_exitAnchor);
                }

                if (_sound != null)
                {
                    try { _sound.TransitToEnvironment(EnvironmentType.Outdoor, true); } catch { }
                }
                var anim = mc.PlayerAnimator;
                anim.SetBtrLayerEnabled(true);
                anim.SetBtrGoIn(false);
            }
            catch (Exception e)
            {
                BtrDrivablePlugin.Log.LogError("[Btr] enter setup failed: " + e);
                ForceEject();
                yield break;
            }

            float dur = Mathf.Max(0.2f, _view._goInDurationMs / 1000f);
            float end = Time.time + dur;
            while (Time.time < end)
            {
                if (_mode != BtrMode.Entering || _player == null) yield break;
                yield return null;
            }
            if (_player == null) { _mode = BtrMode.Parked; yield break; }

            try
            {
                _player.BtrState = EPlayerBtrState.Inside;
                Attach(_player, _seatAnchor);
                _player.Teleport(_seatAnchor.position);
                LookForward(_player);

                if (_side != null) _side.UseDoor(false);

                if (_side != null) _player.BtrInteractionSide = _side;
                _mode = BtrMode.Occupied;
                RaiseInteractions(_player);

                ProtectPlayer(_player);
                HidePlayerBody(_player);
                DisablePlayerHitColliders(_player);
                _hideScanTimer = 0.5f;

                _camYaw = FlatVehicleYaw() + _turretYaw;
                _camPitch = Mathf.Clamp(_turretPitch,
                    Mathf.Min(_cfg.CameraPitchMin.Value, -TurretMaxElevation),
                    Mathf.Max(_cfg.CameraPitchMax.Value, TurretMaxDepression));
                _aiming = false;
                _scopeViewActive = false;
                _scopeFadeIn = false;
                _scopeFade = 0f;
                _camPosInit = false;
                _zoom = DefaultAimZoom;
                _baseFov = 0f;
                _currentFov = 0f;
                _nativeFov = 0f;
                _suspVelY = 0f;
                _useLookFallback = false;
                _mouseAxisZeroTimer = 0f;
                _lookPrevInit = false;

                EnableChaseCamera(_player);
                CaptureVisionBaseline(_player);
                int startVision = _preBtrNvActive ? 1 : (_preBtrThermalActive ? 2 : 0);
                _visionMode = 0;
                if (startVision == 0) SetVisionMode(0);
                else SetVisionMode(startVision);

                _pitCompanions.Clear();
                _pitDoorOpened = false;
                _pitApproachCounter = 0;
                _pitExitingCount = 0;
                _pitExitInProgress = false;
                _nextPitScanAt = 0f;
            }
            catch (Exception e)
            {
                BtrDrivablePlugin.Log.LogError("[Btr] enter finish failed: " + e);
                ForceEject();
                yield break;
            }

            Log("enter: complete");
        }

        private IEnumerator ExitRoutine()
        {
            _mode = BtrMode.Exiting;
            _aiming = false;
            _scopeViewActive = false;
            _scopeFadeIn = false;
            _scopeFade = 0f;
            try { RefreshVisionForScope(); } catch { }
            _speed = 0f;
            StopGunSounds();
            var player = _player;
            var side = _side;
            if (side == null && player != null) side = ChooseSide(player.Position);
            _side = side;

            RestorePlayerBody();
            RestorePlayerHitColliders();
            RestorePlayerProtection();
            _lookPrevInit = false;

            if (player != null)
            {
                try { RestoreVisionBaseline(player); } catch { }
                RestoreCameraZoom(player);
                DisableChaseCamera(player);
                try
                {
                    var mc = player.MovementContext;
                    player.BtrState = EPlayerBtrState.GoOut;
                    RaiseInteractions(player);
                    if (side != null && side._startPoint != null)
                    {
                        side.UseDoor(true);
                        _exitAnchor = SideDoorAnchor(side);
                        _exitAnchorValid = true;
                        AttachAt(player, side._startPoint, _exitAnchor);
                        player.Teleport(_exitAnchor);
                    }
                    if (_cfg.VerboseLog.Value)
                    {
                        try
                        {
                            Log($"exit dbg: sideStart={side._startPoint.position} anchor={_exitAnchor} player={player.Transform.Original.position} camBone={(player.CameraPosition != null ? player.CameraPosition.position.ToString() : "null")}");
                        }
                        catch { }
                    }

                    if (_sound != null)
                    {
                        try { _sound.TransitToEnvironment(EnvironmentType.Outdoor, true); } catch { }
                        try { _sound.UpdateBtrAudioRoom(EnvironmentType.Outdoor, player); } catch { }
                    }
                    mc.PlayerAnimator.SetBtrGoOut(false);
                }
                catch (Exception e)
                {
                    BtrDrivablePlugin.Log.LogError("[Btr] exit start failed: " + e);
                }
            }

            float dur = Mathf.Max(0.2f, _view._goOutDurationMs / 1000f);
            float end = Time.time + dur;
            while (Time.time < end)
            {
                if (player == null) break;
                yield return null;
            }

            if (player != null)
            {
                try
                {
                    player.MovementContext.PlayerAnimator.SetBtrLayerEnabled(false);
                    player.Transform.Original.parent = null;
                    Vector3 outPos = ExitGroundPos(side);
                    player.Teleport(outPos);

                    if (side != null && side._goOutPoint != null && side._startPoint != null)
                    {
                        if (IsNativeExitLook())
                            ApplyBtrLook(player,
                                side._goOutPoint.position + Vector3.up * _view._goOutLookElevation,
                                side._startPoint.position);
                        else
                            ApplyLevelExitLook(player, side);
                    }
                    player.BtrState = EPlayerBtrState.Outside;
                    GamePlayerOwner.RemoveIgnoreInputCommands(_view._disabledInput);
                    if (player.CharacterController is SimpleCharacterController scc) scc.IsMoveIgnored = false;
                    player.MovementContext.IsAxesIgnored = false;
                    player.RevealWeapon();
                    RaiseInteractions(player);
                }
                catch (Exception e)
                {
                    BtrDrivablePlugin.Log.LogError("[Btr] exit finish failed: " + e);
                }
            }

            // Teammates wait until the player's own exit animation has finished, then start their exit animations.
            BeginPitCompanionsExit(side);
            float compEnd = Time.time + Mathf.Max(0.5f, _view != null ? (_view._goInDurationMs + _view._goOutDurationMs) / 1000f : 2f) + 2.5f;
            while (Time.time < compEnd && HasActivePitCompanionExit()) yield return null;
            ReleasePitCompanionsImmediate(side);
            try { if (side != null) side.UseDoor(false); } catch { }

            _view.BtrState = EBtrState.Stop;
            _player = null;
            _mode = BtrMode.Parked;
            Log("exit: complete");
        }

        private BTRSide ChooseSide(Vector3 worldPos)
        {
            var sides = _view._btrSides;
            if (sides == null) return null;
            BTRSide best = null;
            float bd = float.MaxValue;
            foreach (var s in sides)
            {
                if (s == null || s._startPoint == null) continue;
                float d = (s._startPoint.position - worldPos).sqrMagnitude;
                if (d < bd) { bd = d; best = s; }
            }
            return best;
        }

        private BTRSide ResolveSide(Player player)
        {
            try
            {
                var s = player != null ? player.BtrInteractionSide : null;
                if (s != null && OwnsSide(s) && s._startPoint != null) return s;
            }
            catch { }
            return ChooseSide(player != null ? player.Position : transform.position);
        }

        private Vector3 SideDoorAnchor(BTRSide side)
        {
            Vector3 s = side._startPoint.position;
            try
            {
                var places = side._btrPlaces;
                if (places != null && places.Length > 0)
                {
                    Vector3 sum = Vector3.zero;
                    int n = 0;
                    for (int i = 0; i < places.Length; i++)
                    {
                        var pl = places[i];
                        if (pl == null || pl.Point == null) continue;
                        sum += pl.Point.position;
                        n++;
                    }
                    if (n > 0)
                    {
                        Vector3 c = sum / n;
                        return new Vector3(s.x, s.y, c.z);
                    }
                }
            }
            catch (Exception e) { LogOnce("door-anchor", e); }
            return s;
        }

        private static void AttachAt(Player player, Transform parentAnchor, Vector3 worldPos)
        {
            if (player == null || parentAnchor == null) return;
            var t = player.Transform.Original;
            t.parent = parentAnchor;
            t.position = worldPos;
            t.localRotation = Quaternion.identity;
        }

        private static void Attach(Player player, Transform anchor)
        {
            if (player == null || anchor == null) return;
            var t = player.Transform.Original;
            t.parent = anchor;
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
        }

        private void LookForward(Player player)
        {
            try
            {
                var mc = player.MovementContext;
                Vector3 eye = _seatAnchor.position;
                Vector2 look = mc.CalculateLookAtDirection(eye + _seatAnchor.forward * 30f, eye);
                mc.SetDirectlyLookRotations(look, look);
            }
            catch (Exception e) { LogOnce("look", e); }
        }

        private Vector3 ExitGroundPos(BTRSide side)
        {
            Vector3 p = _exitAnchorValid
                ? _exitAnchor
                : (side != null && side._startPoint != null ? side._startPoint.position : transform.position + transform.right * 2.2f);
            if (RaycastWorld(p + Vector3.up * 1.6f, Vector3.down, 6f, out RaycastHit hit))
                p.y = hit.point.y + 0.05f;
            return p;
        }

        private void CheckPlayerState()
        {
            if (_player == null)
            {
                if (_mode == BtrMode.Entering || _mode == BtrMode.Exiting) _mode = BtrMode.Parked;
                return;
            }
            if (_mode != BtrMode.Occupied && _mode != BtrMode.Entering && _mode != BtrMode.Exiting) return;

            bool alive = true;
            try { alive = _player.HealthController != null && _player.HealthController.IsAlive; }
            catch { alive = true; }
            if (alive) return;

            Log("occupant died - force eject");
            StopAllCoroutines();
            ForceEject();
        }

        private void ForceEject()
        {
            StopGunSounds();
            var player = _player;
            _player = null;
            try { RestoreVisionBaseline(player); } catch { }
            try { RestoreCameraZoom(player); } catch { }
            RestorePlayerBody();
            RestorePlayerHitColliders();
            RestorePlayerProtection();
            _lookPrevInit = false;
            try
            {
                if (player != null)
                {
                    DisableChaseCamera(player);
                    try { player.MovementContext.PlayerAnimator.SetBtrLayerEnabled(false); } catch { }
                    var ot = player.Transform.Original;
                    if (ot != null) ot.parent = null;
                    Vector3 p = ExitGroundPos(_side);
                    if (player.BtrState != EPlayerBtrState.Outside)
                    {
                        player.Teleport(p);
                        try { player.BtrState = EPlayerBtrState.Outside; } catch { }
                    }
                    GamePlayerOwner.RemoveIgnoreInputCommands(_view._disabledInput);
                    if (player.CharacterController is SimpleCharacterController scc) scc.IsMoveIgnored = false;
                    if (player.MovementContext != null) player.MovementContext.IsAxesIgnored = false;
                    player.RevealWeapon();
                    RaiseInteractions(player);
                }
            }
            catch (Exception e) { BtrDrivablePlugin.Log.LogWarning("[Btr] force eject: " + e.Message); }
            try { ReleasePitCompanionsImmediate(_side); } catch { }
            try { if (_side != null) _side.UseDoor(false); } catch { }
            try { if (_view != null) _view.BtrState = EBtrState.Stop; } catch { }
            _mode = BtrMode.Parked;
        }

        internal void HandleRaidEnd()
        {
            StopGunSounds();
            try { ReleasePitCompanionsImmediate(_side); } catch { }
            _pitCompanions.Clear();
            var p = _player;
            _player = null;
            RestorePlayerBody();
            RestorePlayerHitColliders();
            RestorePlayerProtection();
            if (p == null) return;
            try
            {
                try { RestoreVisionBaseline(p); } catch { }
                RestoreCameraZoom(p);
                DisableChaseCamera(p);
                var ot = p.Transform.Original;
                if (ot != null) ot.parent = null;
                if (p.MovementContext != null)
                {
                    if (p.MovementContext.PlayerAnimator != null) p.MovementContext.PlayerAnimator.SetBtrLayerEnabled(false);
                    p.MovementContext.IsAxesIgnored = false;
                }
                if (p.CharacterController is SimpleCharacterController scc) scc.IsMoveIgnored = false;
            }
            catch { }
        }

        private static void Log(string msg)
        {
            if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogInfo("[Btr] " + msg);
        }

        private void LogOnce(string key, Exception e)
        {
            if (_loggedOnce.Add(key) && BtrDrivablePlugin.Log != null)
                BtrDrivablePlugin.Log.LogWarning($"[Btr] {key}: {e}");
        }
    }
}
