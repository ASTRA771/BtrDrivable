using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Audio.NPC.BtrDriver;
using Audio.Vehicles;
using Audio.Vehicles.BTR;
using Comfort.Common;
using Diz.Resources;
using EFT;
using EFT.Ballistics;
using EFT.CameraControl;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.Vehicle;
using EFT.Vehicle.Vehicles;
using UnityEngine;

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
        private const float WheelDiameter = 57.5f;
        private const float WheelHeight = 0.65f;
        private const float WheelHeightOffset = -0.075f;
        private const float WheelHeightMax = 0.8f;
        private const float WheelHeightMin = 0.46f;
        private const float WheelSnapSpeed = 0.2f;
        private const float WheelSurfaceTimer = 0.3f;
        private const float GroundOffset = 0.02f;

        private const KeyCode ExitKey = KeyCode.F;

        private const float TurretPitchMin = -30f;
        private const float TurretPitchMax = 6f;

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
        private bool _preBtrNvActive, _preBtrThermalActive;

        private Ammo _ammoMg, _ammoAgs;
        private Item _itemMgWeapon, _itemAgsWeapon;
        private IBallisticsCalculator _calculator;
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
        private static Texture2D _fallbackFlashTex;
        private static Shader _fallbackFlashShader;
        private readonly List<TracerInstance> _mgTracers = new List<TracerInstance>();
        private readonly List<TracerInstance> _agsTracers = new List<TracerInstance>();
        private Transform _tracerRoot;
        private readonly RaycastHit[] _tracerHitBuf = new RaycastHit[16];

        private float _camYaw;
        private float _camPitch;
        private Vector3 _camPos;
        private bool _camPosInit;
        private float _zoom;
        private float _baseFov;
        private float _currentFov;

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
        private readonly float[] _hsBuf = new float[8];
        private readonly Vector3[] _nsBuf = new Vector3[8];
        private readonly float[] _hsSort = new float[8];

        private int _wheelCount;
        private float _wheelMountY = WheelHeight;
        private readonly Vector3[] _wheelLocal = new Vector3[8];
        private readonly bool[] _wheelHit = new bool[8];
        private readonly float[] _wheelGroundY = new float[8];
        private readonly float[] _wheelCompPrev = new float[8];
        private readonly bool[] _wheelHadContact = new bool[8];
        private readonly RaycastHit[] _rayBuf = new RaycastHit[32];

        private IHealthController _protectedHc;
        private float _savedDamageCoeff;
        private bool _protected;
        private readonly List<Renderer> _hiddenRenderers = new List<Renderer>();
        private readonly List<Renderer> _rendererScanBuf = new List<Renderer>(256);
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
        public Player Occupant => _player;
        internal BTRSide CurrentSide => _side;

        private float MaxSpeedMps => _cfg.MaxSpeedKmh.Value / 3.6f;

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
                var rb = GetComponent<Rigidbody>();
                if (rb != null) { rb.isKinematic = true; rb.useGravity = false; }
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
            CreateTracers();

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

            BuildWheelAnchors();
            SnapChassisToGround();

            Log($"setup done: wheels={AllWheels().Count} anchors={_wheelCount} mountY={_wheelMountY:0.###} seat=({_seatOffset.x:0.##},{_seatOffset.y:0.##},{_seatOffset.z:0.##})");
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
                var fld = typeof(BtrSoundController).GetField("_phraseController", BindingFlags.Instance | BindingFlags.NonPublic);
                if (fld == null) return;
                var old = fld.GetValue(sound) as IDisposable;
                fld.SetValue(sound, NoopPhraseController.Instance);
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
            string[] names = { "_lowEngineRpmLoopSource", "_highEngineRpmLoopSource", "_lowSpeedMovementLoopSource", "_highSpeedMovementLoopSource" };
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    var fld = typeof(VehicleMovementSoundContext).GetField(names[i], flags);
                    var src = fld != null ? fld.GetValue(ctx) as AudioSource : null;
                    if (src != null && src.clip != null && !src.isPlaying) src.Play();
                }
                catch { }
            }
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
            if (_sound._indoorSoundContext != null) _sound._indoorSoundContext.OverallVolume = v;
            if (_sound._outdoorSoundContext != null) _sound._outdoorSoundContext.OverallVolume = v;
        }

        private void Update()
        {
            if (_view == null || _cfg == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (dt > 0.05f) dt = 0.05f;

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

            UpdateDriving(dt, throttle, steer, handbrake, occupied);
            UpdateWheels();
            UpdatePedestrianHits();
            UpdateTracers(dt);
            UpdateAudioState(throttle, occupied);
            if (occupied && _visionMode == 2) KeepThermalFullscreen();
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

        private void KeepThermalFullscreen()
        {
            try
            {
                var cm = CameraManager.Instance;
                var tv = cm != null ? cm.ThermalVision : null;
                if (tv == null) return;
                var util = tv.ThermalVisionUtilities;
                if (util != null && util.MaskDescription != null && util.MaskDescription.Mask != _thermalFullMask)
                {
                    util.MaskDescription.Mask = GetThermalFullMask();
                    util.MaskDescription.MaskSize = 1f;
                    tv.SetMaterialProperties();
                }
                if (tv.TextureMask != null && tv.TextureMask.enabled) tv.TextureMask.enabled = false;
            }
            catch { }
        }

        private void LateUpdate()
        {
            if (_mode == BtrMode.Occupied && _visionMode == 2) KeepThermalFullscreen();
            if (_player == null) return;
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
            if (_player != null) { try { HandleRaidEnd(); } catch { } }
        }

        private void UpdateDriving(float dt, float throttle, float steerIn, bool handbrake, bool occupied)
        {
            float maxF = MaxSpeedMps;
            float maxR = _cfg.ReverseSpeedKmh.Value / 3.6f;
            float accel = _cfg.Acceleration.Value;
            float brake = _cfg.BrakeDeceleration.Value;
            bool engineDead = false;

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
            _view.CurrentSpeed = cur;

            float speedFactor = Mathf.Clamp01(Mathf.Abs(cur) / Mathf.Max(1f, maxF));
            float maxAngle = Mathf.Lerp(_cfg.SteeringLow.Value, _cfg.SteeringHigh.Value, speedFactor);
            _steerAngle = Mathf.MoveTowards(_steerAngle, steerIn * maxAngle, _cfg.SteeringSpeed.Value * dt);
            float desiredYawRate = 0f;
            if (!_airborne && Mathf.Abs(cur) > 0.05f)
                desiredYawRate = (cur / Mathf.Max(0.5f, _cfg.WheelBase.Value)) * Mathf.Tan(_steerAngle * Mathf.Deg2Rad) * Mathf.Rad2Deg;

            float steerInertia = Mathf.Max(0f, _cfg.SteeringInertia.Value);
            if (steerInertia <= 0.001f) _yawRate = desiredYawRate;
            else _yawRate = Mathf.Lerp(_yawRate, desiredYawRate, 1f - Mathf.Exp(-dt / steerInertia));
            _yaw += _yawRate * dt;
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
                bool blocked = CheckBlocked(dir, dist);
                if (!blocked) pos += flatFwd * step;
                if (blocked)
                {
                    float impact = Mathf.Abs(cur);
                    _speed = 0f;
                    _view.CurrentSpeed = 0f;
                    float now = Time.time;
                    if (impact > 1.0f && now - _lastImpactTime > 0.3f)
                    {
                        _lastImpactTime = now;
                        float f = Mathf.Clamp01(impact / 10f);

                        _speed = -Mathf.Sign(cur) * Mathf.Min(impact * 0.16f, 2.4f);
                        _view.CurrentSpeed = _speed;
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

            UpdateTerrainPhysics(dt, pos, yawRot, out Vector3 susPos, out Quaternion susRot);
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
                for (int i = 0; i < fallback.Length; i++) _wheelLocal[i] = fallback[i];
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

            var sb = new StringBuilder();
            for (int i = 0; i < _wheelCount; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append('(').Append(_wheelLocal[i].x.ToString("0.##")).Append(',').Append(_wheelLocal[i].z.ToString("0.##")).Append(')');
            }
            Log("wheel anchors: " + sb);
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
            for (int i = 0; i < _wheelCount; i++)
            {
                Vector3 anchor = basePos + yawRot * _wheelLocal[i];
                Vector3 origin = new Vector3(anchor.x, basePos.y + 4.5f, anchor.z);
                if (RaycastWorld(origin, Vector3.down, 30f, out RaycastHit hit))
                {
                    _wheelHit[i] = true;
                    _wheelGroundY[i] = hit.point.y;
                    sumX += _wheelLocal[i].x;
                    sumZ += _wheelLocal[i].z;
                    sumG += hit.point.y;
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
            }

            if (_wheelCount <= 0)
            {
                newPos = new Vector3(pos.x, transform.position.y, pos.z);
                newRot = yawRot * Quaternion.Euler(_suspPitch, 0f, _suspRoll);
                return;
            }

            float springTime = Mathf.Clamp(_cfg.SuspensionSpringTime.Value, 0.06f, 0.5f);
            float omega = 1.5f / springTime;
            const float mass = 1f;
            const float inertiaPitch = 6.8f;
            const float inertiaRoll = 1.7f;
            float k = omega * omega * mass / _wheelCount;
            float c = 2f * 0.75f * omega * mass / _wheelCount;
            float restCompression = 9.81f / (_wheelCount * k);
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

            for (int i = 0; i < _wheelCount; i++)
            {
                Vector3 local = _wheelLocal[i];
                Vector3 anchorWorld = basePos + curRot * new Vector3(local.x, 0f, local.z);
                Vector3 mountWorld = anchorWorld + curRot * (Vector3.up * _wheelMountY);
                Vector3 origin = new Vector3(mountWorld.x, mountWorld.y + 1.5f, mountWorld.z);
                if (!RaycastWorld(origin, Vector3.down, 12f, out RaycastHit hit))
                {
                    _wheelHit[i] = false;
                    _wheelHadContact[i] = false;
                    continue;
                }

                _wheelHit[i] = true;
                anyGround = true;
                float groundY = hit.point.y;
                _wheelGroundY[i] = groundY;
                float d = mountWorld.y - groundY;
                if (d > restDist + 0.05f)
                {
                    _wheelHadContact[i] = false;
                    continue;
                }

                float comp = Mathf.Clamp(restDist - d, 0f, maxCompression);
                float compRate = 0f;
                if (_wheelHadContact[i])
                {
                    compRate = Mathf.Clamp((comp - _wheelCompPrev[i]) / dt, -5f, 5f);
                }
                _wheelCompPrev[i] = comp;
                _wheelHadContact[i] = true;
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

            float ay = totalForce / mass - 9.81f;
            _suspVelY += ay * dt;
            _suspVelY = Mathf.Clamp(_suspVelY, -40f, 12f);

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
                for (int i = 0; i < _wheelCount; i++)
                {
                    if (!_wheelHit[i]) continue;
                    Vector3 local = _wheelLocal[i];
                    Vector3 mountNew = new Vector3(basePos.x, newY, basePos.z) + checkRot * new Vector3(local.x, _wheelMountY, local.z);
                    float dNew = mountNew.y - _wheelGroundY[i];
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
                if (fallSpeed > 2f)
                {
                    float lf = Mathf.Clamp01(fallSpeed / 16f);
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

        private bool CheckBlocked(Vector3 dir, float dist)
        {
            Quaternion yawRot = Quaternion.Euler(0f, _yaw, 0f);
            bool forward = Vector3.Dot(dir, yawRot * Vector3.forward) >= 0f;
            float z = forward ? 3.5f : -3.55f;
            Vector3 basePos = transform.position;
            float len = dist + 0.5f;
            float[] heights = { 0.7f, 1.2f, 1.7f };

            for (int ix = -1; ix <= 1; ix++)
            {
                Vector3 local = new Vector3(ix * 0.85f, 0f, z);
                Vector3 probe = basePos + yawRot * local;
                float groundY = basePos.y - GroundOffset;
                Vector3 downOrigin = new Vector3(probe.x, basePos.y + 4.5f, probe.z);
                if (RaycastWorld(downOrigin, Vector3.down, 15f, out RaycastHit gh)) groundY = gh.point.y;

                for (int h = 0; h < heights.Length; h++)
                {
                    Vector3 origin = new Vector3(probe.x, groundY + heights[h], probe.z);
                    if (RaycastWorld(origin, dir, len, out _, true)) return true;
                }
            }
            return false;
        }

        private bool RaycastWorld(Vector3 origin, Vector3 dir, float dist, out RaycastHit best, bool ignoreWalkable = false)
        {
            best = default;
            float bd = float.MaxValue;
            bool any = false;
            try
            {
                int count = Physics.RaycastNonAlloc(origin, dir, _rayBuf, dist, EFTHardSettings.Instance.MOVEMENT_MASK, QueryTriggerInteraction.Ignore);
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

        private void UpdateWheels()
        {
            bool moved = (transform.position - _lastWheelPos).sqrMagnitude > 5e-5f;
            _lastWheelPos = transform.position;
            bool forward = _speed >= 0f;
            float wheelSpeed = Mathf.Abs(_speed);

            _view.CurrentSpeed = _speed;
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
            if (Input.GetKeyDown(_cfg.HeadlightsKey.Value)) ToggleLights();
            if (Input.GetKeyDown(_cfg.HornKey.Value)) PlayHorn();
            if (Input.GetKeyDown(_cfg.VisionKey.Value)) CycleVisionMode();
        }

        private void CycleVisionMode()
        {
            int next = (_visionMode + 1) % 3;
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
                var nv = cm.NightVision;
                if (nv != null)
                {
                    _preBtrNvActive = nv.On;
                    _nvSnapIntensity = nv.Intensity;
                    _nvSnapMaskSize = nv.MaskSize;
                    _nvSnapNoiseIntensity = nv.NoiseIntensity;
                    _nvSnapNoiseScale = nv.NoiseScale;
                    _nvSnapColor = nv.Color;
                    _nvSnapMask = nv.Mask;
                    _visionSnapValid = true;
                }
                var tv = cm.ThermalVision;
                if (tv != null)
                {
                    _preBtrThermalActive = tv.On;
                    var u = tv.ThermalVisionUtilities;
                    if (u != null)
                    {
                        _tvSnapPalette = u.CurrentRampPalette;
                        _tvSnapDepthFade = u.DepthFade;
                        if (u.ValuesCoefs != null)
                        {
                            _tvSnapMainCoef = u.ValuesCoefs.MainTexColorCoef;
                            _tvSnapMinTemp = u.ValuesCoefs.MinimumTemperatureValue;
                            _tvSnapRampShift = u.ValuesCoefs.RampShift;
                        }
                        if (u.NoiseParameters != null) _tvSnapNoiseIntensity = u.NoiseParameters.NoiseIntensity;
                        if (u.MaskDescription != null)
                        {
                            _tvSnapMask = u.MaskDescription.Mask;
                            _tvSnapMaskSize = u.MaskDescription.MaskSize;
                        }
                    }
                    if (tv.TextureMask != null) _tvSnapTextureMaskColor = tv.TextureMask.Color;
                    _tvSnapNoisy = tv.IsNoisy;
                    _tvSnapGlitch = tv.IsGlitch;
                    _tvSnapMotion = tv.IsMotionBlurred;
                    _tvSnapFps = tv.IsFpsStuck;
                    _tvSnapPixel = tv.IsPixelated;
                    _tvSnapUnsharpRadius = tv.UnsharpRadiusBlur;
                    _tvSnapUnsharpBias = tv.UnsharpBias;
                    _visionSnapValid = true;
                }
            }
            catch (Exception e) { LogOnce("vision-capture", e); }
        }

        private void RestoreVisionBaseline(Player p)
        {
            _visionMode = 0;
            try
            {
                var cm = CameraManager.Instance;
                var nv = cm != null ? cm.NightVision : null;
                var tv = cm != null ? cm.ThermalVision : null;

                if (nv != null && nv.On) nv.StartSwitch(false);
                if (tv != null && tv.On) tv.StartSwitch(false);

                if (_visionSnapValid)
                {
                    if (nv != null)
                    {
                        nv.Intensity = _nvSnapIntensity;
                        nv.MaskSize = _nvSnapMaskSize;
                        nv.NoiseIntensity = _nvSnapNoiseIntensity;
                        nv.NoiseScale = _nvSnapNoiseScale;
                        nv.Color = _nvSnapColor;
                        nv.Mask = _nvSnapMask;
                        nv.ApplySettings();
                    }
                    if (tv != null)
                    {
                        var u = tv.ThermalVisionUtilities;
                        if (u != null)
                        {
                            u.CurrentRampPalette = _tvSnapPalette;
                            u.DepthFade = _tvSnapDepthFade;
                            if (u.ValuesCoefs != null)
                            {
                                u.ValuesCoefs.MainTexColorCoef = _tvSnapMainCoef;
                                u.ValuesCoefs.MinimumTemperatureValue = _tvSnapMinTemp;
                                u.ValuesCoefs.RampShift = _tvSnapRampShift;
                            }
                            if (u.NoiseParameters != null) u.NoiseParameters.NoiseIntensity = _tvSnapNoiseIntensity;
                            if (u.MaskDescription != null)
                            {
                                u.MaskDescription.Mask = _tvSnapMask;
                                u.MaskDescription.MaskSize = _tvSnapMaskSize;
                            }
                        }
                        if (tv.TextureMask != null) tv.TextureMask.Color = _tvSnapTextureMaskColor;
                        tv.IsNoisy = _tvSnapNoisy;
                        tv.IsGlitch = _tvSnapGlitch;
                        tv.IsMotionBlurred = _tvSnapMotion;
                        tv.IsFpsStuck = _tvSnapFps;
                        tv.IsPixelated = _tvSnapPixel;
                        tv.UnsharpRadiusBlur = _tvSnapUnsharpRadius;
                        tv.UnsharpBias = _tvSnapUnsharpBias;
                        tv.SetMaterialProperties();
                    }
                }

                if ((_preBtrNvActive || _preBtrThermalActive) && p != null)
                {
                    bool done = false;
                    try
                    {
                        var pcc = p.GetComponent<PlayerCameraController>();
                        if (pcc != null)
                        {
                            var mi = typeof(PlayerCameraController).GetMethod(_preBtrNvActive ? "method_4" : "method_5",
                                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            if (mi != null && mi.GetParameters().Length == 0)
                            {
                                mi.Invoke(pcc, null);
                                done = true;
                            }
                        }
                    }
                    catch { done = false; }
                    if (!done)
                    {
                        if (_preBtrNvActive && nv != null) nv.StartSwitch(true);
                        else if (_preBtrThermalActive && tv != null) tv.StartSwitch(true);
                    }
                }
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
            _visionMode = Mathf.Clamp(mode, 0, 2);
            bool wantNv = _visionMode == 1;
            bool wantThermal = _visionMode == 2;
            try
            {
                var cm = CameraManager.Instance;
                if (cm != null)
                {
                    var nv = cm.NightVision;
                    if (nv != null && nv.enabled)
                    {
                        if (wantNv)
                        {
                            try
                            {
                                nv.Intensity = 2.27f;
                                nv.MaskSize = 0.99f;
                                nv.NoiseIntensity = 0.02f;
                                nv.NoiseScale = 5f;
                                nv.Color = new Color(0.325f, 1f, 0.271f, 0.996f);
                                nv.SetMask(NightVisionComponent.EMask.Anvis);
                                nv.ApplySettings();
                            }
                            catch (Exception e) { LogOnce("nv-setup", e); }
                            nv.StartSwitch(true);
                        }
                        else nv.StartSwitch(false);
                    }

                    var tv = cm.ThermalVision;
                    if (tv != null && tv.enabled)
                    {
                        if (wantThermal)
                        {
                            try
                            {
                                var util = tv.ThermalVisionUtilities;
                                var t7 = GetT7ThermalTemplate();
                                if (t7 != null)
                                {
                                    if (util != null)
                                    {
                                        SelectThermalPalette(util, t7.RampPalette);
                                        util.DepthFade = t7.DepthFade;
                                        if (util.ValuesCoefs != null)
                                        {
                                            util.ValuesCoefs.MainTexColorCoef = t7.MainTexColorCoef;
                                            util.ValuesCoefs.MinimumTemperatureValue = t7.MinimumTemperatureValue;
                                            util.ValuesCoefs.RampShift = t7.RampShift;
                                        }
                                        if (util.NoiseParameters != null) util.NoiseParameters.NoiseIntensity = t7.NoiseInstensity;
                                        Texture fullMask = GetThermalFullMask();
                                        if (util.MaskDescription != null)
                                        {
                                            util.MaskDescription.Mask = fullMask;
                                            util.MaskDescription.MaskSize = 1f;
                                        }
                                    }
                                    tv.IsNoisy = t7.IsNoisy;
                                    tv.IsGlitch = t7.IsGlitch;
                                    tv.IsMotionBlurred = t7.IsMotionBlurred;
                                    tv.IsFpsStuck = t7.IsFpsStuck;
                                    tv.IsPixelated = t7.IsPixelated;
                                    try { if (tv.PixelationUtilities != null) tv.PixelationUtilities.BlockCount = t7.PixelationBlockCount; } catch { }
                                }
                                else if (util != null)
                                {
                                    SelectThermalPalette(util, ThermalVisionComponent.SelectablePalette.BlackHot);
                                    util.DepthFade = 0.03f;
                                    if (util.ValuesCoefs != null)
                                    {
                                        util.ValuesCoefs.MainTexColorCoef = 0.2f;
                                        util.ValuesCoefs.MinimumTemperatureValue = 0.25f;
                                        util.ValuesCoefs.RampShift = -0.059f;
                                    }
                                    if (util.NoiseParameters != null) util.NoiseParameters.NoiseIntensity = 0.07f;
                                    Texture fullMask = GetThermalFullMask();
                                    if (util.MaskDescription != null)
                                    {
                                        util.MaskDescription.Mask = fullMask;
                                        util.MaskDescription.MaskSize = 1f;
                                    }
                                    tv.IsNoisy = true;
                                    tv.IsGlitch = false;
                                    tv.IsMotionBlurred = true;
                                    tv.IsFpsStuck = false;
                                    tv.IsPixelated = false;
                                }
                                tv.SetMaterialProperties();
                                if (tv.TextureMask != null)
                                {
                                    tv.TextureMask.Color = Color.white;
                                    tv.TextureMask.Mask = GetThermalFullMask();
                                    tv.TextureMask.Size = 1f;
                                    tv.TextureMask.ApplySettings();
                                    tv.TextureMask.enabled = false;
                                }
                            }
                            catch (Exception e) { LogOnce("thermal-setup", e); }
                            tv.StartSwitch(true);
                        }
                        else tv.StartSwitch(false);
                    }
                }
            }
            catch (Exception e) { LogOnce("vision-toggle", e); }
            Log("vision mode: " + (_visionMode == 0 ? "off" : (_visionMode == 1 ? "night vision" : "thermal")));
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

        private void UpdateMouseControl(float dt)
        {
            if (_cfg == null) return;
            float minP = _cfg.CameraPitchMin.Value;
            float maxP = _cfg.CameraPitchMax.Value;
            float sens = _cfg.CameraMouseSensitivity.Value;

            if (_cfg.ZoomEnabled.Value)
            {
                float wheel = 0f;
                try { wheel = Input.GetAxisRaw("Mouse ScrollWheel"); } catch { }
                if (Mathf.Abs(wheel) > 0.001f)
                    _zoom = Mathf.Clamp01(_zoom + Mathf.Sign(wheel) * _cfg.ZoomStep.Value);
            }

            float fovScale = 1f;
            if (_cfg.ZoomEnabled.Value && _baseFov > 1f && _currentFov > 1f)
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
            float targetPitch = Mathf.Clamp(_camPitch, TurretPitchMin, TurretPitchMax);
            _turretYaw = Mathf.MoveTowardsAngle(_turretYaw, targetYaw, Mathf.Max(1f, _cfg.TurretYawSpeed.Value) * dt);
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
                            Log("AGS fuze arming time set to 0 (explodes on first contact)");
                        }
                    }
                    catch (Exception e) { LogOnce("ags-fuze", e); }
                }
                _weaponsReadyLogged = true;
                Log($"weapons ready: mgAmmo={(_ammoMg != null)} agsAmmo={(_ammoAgs != null)} mgWeapon={(_itemMgWeapon != null)} agsWeapon={(_itemAgsWeapon != null)}");
            }
            catch (Exception e) { LogOnce("weapons-init", e); }
        }

        private void UpdateWeapons(float dt)
        {
            if (_player == null || _view == null || _view.turret == null) return;
            if (!_cfg.MgWeaponEnabled.Value && !_cfg.AgsWeaponEnabled.Value) return;
            EnsureWeapons();

            bool mgHeld = _cfg.MgWeaponEnabled.Value && _ammoMg != null && Input.GetMouseButton(1);
            bool agsHeld = _cfg.AgsWeaponEnabled.Value && _ammoAgs != null && Input.GetMouseButton(0);

            bool snd = _cfg.WeaponSoundEnabled.Value;
            UpdateGunLoop(_mgLoopSrc, _mgTailSrc, mgHeld && snd, ref _mgWasFiring, _cfg.MgVolumeScale.Value);
            UpdateGunLoop(_agsLoopSrc, _agsTailSrc, agsHeld && snd, ref _agsWasFiring, _cfg.AgsVolumeScale.Value);

            if (mgHeld)
            {
                _mgTimer -= dt;
                int guard = 0;
                float interval = 60f / Mathf.Max(30f, _cfg.MgFireRateRpm.Value);
                while (_mgTimer <= 0f && guard++ < 3)
                {
                    FireShot(false);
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
                while (_agsTimer <= 0f && guard++ < 2)
                {
                    FireShot(true);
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
            const float maxDist = 800f;
            float best = maxDist;
            bool hitAny = false;
            try
            {
                int n = Physics.RaycastNonAlloc(camPos, rayDir, _rayBuf, maxDist, ~0, QueryTriggerInteraction.Ignore);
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

        private void FireShot(bool ags)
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
                if (calc == null) { LogOnce("no-ballistics", new Exception("ballistics calculator unavailable")); return; }
                Ammo ammo = ags ? _ammoAgs : _ammoMg;
                if (ammo == null) return;
                string profileId = _player.ProfileId;
                calc.Shoot(ammo, origin, dir, profileId, ags ? _itemAgsWeapon : _itemMgWeapon, 1f, 0);
                PlayGunFx(ags, origin, dir);
                SpawnTracer(ags, origin, dir);
                if (_cfg.VerboseLog.Value) Log($"fired {(ags ? "AGS-30" : "PKTM")} from {origin} dir {dir}");
            }
            catch (Exception e) { LogOnce("fire", e); }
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
                Log("ags muzzle barrel: " + (_agsMuzzleT != null ? "found" : "NOT FOUND (fallback to MG muzzle)"));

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
                    GameMuzzleFlash gameFlash = ags ? _agsGameFlash : _mgGameFlash;
                    if (gameFlash != null) PlayGameMuzzleFlash(gameFlash, origin, dir);
                    ShowMuzzleFlash(ags, origin, dir, gameFlash == null);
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
                        if (b.LoadAsset<Material>(assetName) != null) return b;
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
                        if (b.LoadAsset<GameObject>(prefabName) != null) return b;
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
                        try { baseMat = _gameMfMatBundle.LoadAsset<Material>(matName); } catch { }
                        if (baseMat == null)
                        {
                            try
                            {
                                foreach (var m in _gameMfMatBundle.LoadAllAssets<Material>())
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
                        try { prefab = _gameMfTemplateBundle.LoadAsset<GameObject>(tplName); } catch { }
                        if (prefab == null)
                        {
                            try
                            {
                                foreach (var g in _gameMfTemplateBundle.LoadAllAssets<GameObject>())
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
                    if (!tex.LoadImage(data, false)) { Destroy(tex); return false; }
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
                if (_fallbackFlashMesh == null) _fallbackFlashMesh = BuildFallbackFlashMesh();
                return _fallbackFlashMesh != null;
            }
            catch { return false; }
        }

        private static Mesh BuildFallbackFlashMesh()
        {
            try
            {
                Vector2[] cells = { new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 0f) };
                float[] angles = { 10f, 70f, -40f };
                float[] sizes = { 0.75f, 0.60f, 0.52f };
                float[] depth = { 0f, -0.01f, 0.01f };
                var verts = new List<Vector3>();
                var uvs = new List<Vector2>();
                var cols = new List<Color>();
                var tris = new List<int>();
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
                mesh.name = "BtrFallbackMuzzleFlashMesh";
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

                var meshGo = new GameObject("Mesh", typeof(MeshFilter), typeof(MeshRenderer));
                meshGo.transform.SetParent(rootGo.transform, false);
                meshGo.GetComponent<MeshFilter>().sharedMesh = _fallbackFlashMesh;
                var r = meshGo.GetComponent<Renderer>();
                r.material = mat;
                r.enabled = false;
                r.receiveShadows = false;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                Material inst = r.material;
                if (BtrDrivablePlugin.Log != null)
                    BtrDrivablePlugin.Log.LogInfo($"[Btr] muzzle flash using game texture fallback: {objName} shader={_fallbackFlashShader.name} scale={scale}");
                return new GameMuzzleFlash { root = rootGo.transform, renderer = r, mat = inst, active = false, fallback = true, scale = scale };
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
                    flash.root.rotation = cam != null ? cam.transform.rotation : Quaternion.LookRotation(d);
                    flash.root.localScale = Vector3.one * (0.55f * flash.scale);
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
            return new TracerInstance { t = go.transform, r = r, active = false, length = length };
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
                    var t = MakeTracerInstance("BtrTracer_MG" + i, matMg, 0.08f, 14f);
                    if (t != null) _mgTracers.Add(t);
                }
                for (int i = 0; i < 10; i++)
                {
                    var t = MakeTracerInstance("BtrTracer_AGS" + i, matAgs, 0.16f, 6f);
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
                if (tr.t != null)
                {
                    tr.t.position = origin - d * (tr.length * 0.5f);
                    tr.t.rotation = Quaternion.LookRotation(d);
                    if (!tr.t.gameObject.activeSelf) tr.t.gameObject.SetActive(true);
                }
                if (tr.r != null) tr.r.enabled = true;
            }
            catch (Exception e) { LogOnce("tracer-spawn", e); }
        }

        private bool TracerSegmentHit(Vector3 origin, Vector3 dir, float dist, out float hitDist)
        {
            hitDist = dist;
            try
            {
                int n = Physics.RaycastNonAlloc(origin, dir, _tracerHitBuf, dist, ~0, QueryTriggerInteraction.Ignore);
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

        private void UpdateTracers(float dt)
        {
            UpdateTracerPool(_mgTracers, dt);
            UpdateTracerPool(_agsTracers, dt);
        }

        private void UpdateTracerPool(List<TracerInstance> pool, float dt)
        {
            Vector3 gravity = Physics.gravity;
            for (int i = 0; i < pool.Count; i++)
            {
                var t = pool[i];
                if (!t.active) continue;
                t.vel += gravity * dt;
                Vector3 step = t.vel * dt;
                float stepDist = step.magnitude;
                if (stepDist < 1e-5f) continue;
                Vector3 stepDir = step / stepDist;
                if (TracerSegmentHit(t.pos, stepDir, stepDist, out float hitDist))
                {
                    t.pos += stepDir * hitDist;
                    t.active = false;
                    if (t.t != null)
                    {
                        t.t.position = t.pos - stepDir * (t.length * 0.5f);
                        t.t.rotation = Quaternion.LookRotation(stepDir);
                    }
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
                if (t.t != null)
                {
                    t.t.position = t.pos - stepDir * (t.length * 0.5f);
                    t.t.rotation = Quaternion.LookRotation(stepDir);
                }
            }
        }

        private void UnsubscribeGlobalBtrEvents()
        {
            if (_sound == null) return;
            try
            {
                var mi = typeof(BtrSoundController).GetMethod("method_6",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (mi != null)
                {
                    mi.Invoke(_sound, null);
                    if (_cfg.VerboseLog.Value) Log("unsubscribed global BTR sound events (method_6)");
                    return;
                }
                var fld = typeof(BtrSoundController).GetField("_unsubscribeOnDestroy",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var act = fld != null ? fld.GetValue(_sound) as Action : null;
                act?.Invoke();
                fld?.SetValue(_sound, null);
                if (_cfg.VerboseLog.Value) Log("unsubscribed global BTR sound events (fallback)");
            }
            catch (Exception e) { LogOnce("unsub-btr-events", e); }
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
                if (parts == null) return;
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
        }

        private void PlayCrashSound(float strength)
        {
            try
            {
                if (_crashSource == null || _sound == null) return;
                AudioClip clip = null;
                try
                {
                    var susp = _sound._suspensionController;
                    if (susp != null) clip = susp.GetImpactClip();
                }
                catch { }
                if (clip == null) return;
                _crashSource.pitch = UnityEngine.Random.Range(0.65f, 0.85f);
                _crashSource.PlayOneShot(clip, Mathf.Clamp(0.35f + strength * 0.75f, 0.2f, 1f));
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

            float dist = Mathf.Max(2f, _cfg.CameraDistance.Value);
            float camH = _cfg.CameraHeight.Value;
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

            if (_cfg.ZoomEnabled.Value)
            {
                var camComp = cam.GetComponent<Camera>();
                if (camComp != null)
                {
                    if (_baseFov <= 1f) _baseFov = camComp.fieldOfView > 1f ? camComp.fieldOfView : 60f;
                    float minFactor = Mathf.Clamp(_cfg.ZoomFactorMin.Value, 0.05f, 1f);
                    float targetFov = Mathf.Lerp(_baseFov, _baseFov * minFactor, Mathf.Clamp01(_zoom));
                    if (_currentFov <= 1f) _currentFov = targetFov;
                    _currentFov = Mathf.Lerp(_currentFov, targetFov, Mathf.Clamp01(1f - Mathf.Exp(-14f * dt)));
                    camComp.fieldOfView = _currentFov;
                }
            }
        }

        private void RestoreCameraZoom(Player player = null)
        {
            try
            {
                var p = player != null ? player : (_player != null ? _player : GamePlayerOwner.MyPlayer);
                if (p != null && _baseFov > 1f)
                {
                    var pcc = p.GetComponent<PlayerCameraController>();
                    var cam = pcc != null ? pcc.Camera : null;
                    if (cam != null) cam.fieldOfView = _baseFov;
                }
            }
            catch { }
            _zoom = 0f;
            _baseFov = 0f;
            _currentFov = 0f;
        }

        public bool CanEnter(Player player)
        {
            if (_mode != BtrMode.Parked || player == null) return false;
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
            if (_mode != BtrMode.Parked || player == null) return;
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

        private static void EnableChaseCamera(Player player)
        {
            try
            {
                if (player == null) return;
                var pcc = PlayerCameraController.Create(player);
                if (pcc == null) return;
                var fld = typeof(PlayerCameraController).GetField("_currentCameraState", BindingFlags.Instance | BindingFlags.NonPublic);
                if (fld == null) { BtrDrivablePlugin.LogOnce("cam-field", new MissingFieldException("_currentCameraState")); return; }
                var cur = fld.GetValue(pcc) as CameraState;
                if (cur is BtrChaseCameraState) return;
                try { cur?.OnExit(); } catch { }
                var st = new BtrChaseCameraState(pcc);
                fld.SetValue(pcc, st);
                st.OnEnter();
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
                if (pcc == null) return;
                var fld = typeof(PlayerCameraController).GetField("_currentCameraState", BindingFlags.Instance | BindingFlags.NonPublic);
                var cur = fld != null ? fld.GetValue(pcc) as CameraState : null;
                if (cur is BtrChaseCameraState)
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
                _camPitch = Mathf.Clamp(_turretPitch, _cfg.CameraPitchMin.Value, _cfg.CameraPitchMax.Value);
                _camPosInit = false;
                _zoom = 0f;
                _baseFov = 0f;
                _currentFov = 0f;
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
            try { if (_side != null) _side.UseDoor(false); } catch { }
            try { if (_view != null) _view.BtrState = EBtrState.Stop; } catch { }
            _mode = BtrMode.Parked;
        }

        internal void HandleRaidEnd()
        {
            StopGunSounds();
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
