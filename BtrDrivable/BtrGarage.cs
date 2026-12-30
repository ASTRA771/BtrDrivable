using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using Comfort.Common;
using Diz.LanguageExtensions;
using EFT;
using EFT.UI;
using EFT.InventoryLogic;
using EFT.Vehicle;
using EFT.Vehicle.Vehicles;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

namespace BtrDrivable
{
    internal static class BtrGarage
    {
        private sealed class UpgradeDef
        {
            public string Key;
            public string NameZh;
            public string NameEn;
            public long Cost;
            public string BonusZh;
            public string BonusEn;
            public string DescZh;
            public string DescEn;
        }

        private sealed class UpgradeCard
        {
            public string Key;
            public Image Background;
            public Image Icon;
            public TMP_Text Name;
            public TMP_Text Cost;
        }

        private sealed class Variant
        {
            public string Name;
            public string RawName;
            public GameObject Prefab;
            public Sprite Thumb;
        }

        private sealed class VariantButton
        {
            public VariantButton(Button button, Image image, TMP_Text text, DefaultUIButton nativeButton, string rawLabel, Variant variant)
            {
                Button = button; Image = image; Text = text; NativeButton = nativeButton; RawLabel = rawLabel; Variant = variant;
            }
            public Button Button;
            public Image Image;
            public TMP_Text Text;
            public DefaultUIButton NativeButton;
            public string RawLabel;
            public Variant Variant;
        }

        private const int GarageLayer = 30;
        private const int BackgroundLayer = 31;
        private const int ThumbLayer = 29;
        private const float BackgroundQuadDistance = 40f;
        private static readonly List<Variant> Variants = new List<Variant>();
        private static readonly List<VariantButton> VariantButtons = new List<VariantButton>();
        private static readonly HashSet<string> OwnedUpgrades = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<UpgradeCard> UpgradeCards = new List<UpgradeCard>();
        private static readonly Dictionary<string, UpgradeDef> UpgradeDefs = BuildUpgradeDefs();
        private static readonly Dictionary<string, Sprite> UpgradeIcons = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
        private static readonly string[] UpgradeOrder =
        {
            BtrUpgrades.Engine, BtrUpgrades.Transmission, BtrUpgrades.Armor, BtrUpgrades.FuelTank,
            BtrUpgrades.Repair, BtrUpgrades.Traverse, BtrUpgrades.Elevation,
            BtrUpgrades.NightVision, BtrUpgrades.Thermal, BtrUpgrades.TerrainMap
        };
        private static readonly List<Action<IResult>> SpendCallbacks = new List<Action<IResult>>();
        private static TMP_Text _upgradeMoneyLabel;
        private static InventoryController _inventoryController;
        private static Profile _profile;
        private static bool _spendInFlight;
        private static float _spendDeadline;
        private static bool _upgradeUiDirty;
        private static float _nextMoneyPoll;
        private static long _lastMoney = -1;
        private static GameObject _detailRoot;
        private static UpgradeDef _detailDef;
        private static TMP_Text _detailBonus, _detailDesc, _detailPrice, _detailState;
        private static Button _detailBuyButton;
        private static DefaultUIButton _detailBuyNative;
        private static TMP_Text _detailBuyLabel;
        private static GameObject _hiddenTaskBarGo;
        private static Sprite _tabSpriteNormal, _tabSpriteHover;
        private static TMP_Text _statDurability, _statFuel, _statSpeed, _statSteer, _statElev, _statGun, _statMg;
        private const string RoubleTemplateId = "5449016a4bdc2d6f028b456f";
        private static bool _prefsLoaded;
        private static string _savedSkin = "Cleare";
        private static string PrefsPath => System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "com.astra.btrdrivable.garage.txt");
        private static Variant _selected;
        private static GameObject _uiRoot;
        private static GameObject _sceneRoot;
        private static GameObject _previewModel;
        private static Camera _previewCamera;
        private static RenderTexture _previewRT;
        private static RawImage _previewImage;
        private static Scene _garageScene;
        private static Font _font;
        private static Shader _litShader;
        private static bool _built;
        private static readonly List<AssetBundle> NativeBundles = new List<AssetBundle>();
        private static GameObject _nativeFloorPrefab, _nativeWallPrefab, _nativeCeilPrefab;
        private static bool _nativeTried;
        private static float _orbitYaw = -25f, _orbitPitch = 14f, _orbitDist = 12.5f, _orbitTargetHeight = 1.5f;
        private static bool _orbitDragging;
        private static Camera _bgCamera;
        private static RenderTexture _bgRT;
        private static GameObject _bgQuad;
        private static Material _bgQuadMat;
        private static readonly List<Transform> BokehQuads = new List<Transform>();
        private static readonly List<Transform> BackdropPanels = new List<Transform>();
        private static readonly List<RenderTexture> BackdropRTs = new List<RenderTexture>();
        private static Material _nativeWallMaterial, _nativeCeilMaterial;
        private static bool _nativeWallTried, _nativeCeilTried;
        private static GameObject _nativeButtonTemplate;
        private static GameObject _nativeTabTemplate;
        private static Vector2 _tabTemplateSize = new Vector2(110f, 42f);
        private static float _tabFontSize = 20f;
        private static Color _tabTextColor = new Color(0.84f, 0.86f, 0.84f, 1f);
        private static TMP_FontAsset _tabFontAsset;
        private static DefaultUIButton _topNativeButton;
        private static TMP_Text _selectedLabel;
        private static Texture2D _concreteTex;
        private static Texture2D _vignetteTex;
        private static Texture2D _bokehTex;
        private static Texture _nativeGlowTexture;
        private static bool _nativeGlowTried;
        private static Material _nativeFloorMaterial;
        private static bool _nativeFloorTried;
        private static Material _bokehMat;
        private static Scene _previousActiveScene;
        private static GameObject _hiddenInventoryGo;
        private static InventoryScreen _inventoryScreen;
        private static GameObject _tabButtonRoot;
        private static RectTransform _tabButtonRect;
        private static readonly Vector2 TopButtonSize = new Vector2(118f, 42f);

        internal static GameObject SelectedPrefab => _selected != null ? _selected.Prefab : null;
        internal static string SelectedName => _selected != null ? _selected.RawName : null;

        private static void HideTaskBarForGarage()
        {
            try
            {
                if (_hiddenTaskBarGo != null) return;
                var bar = UnityEngine.Object.FindObjectOfType<MenuTaskBar>();
                if (bar == null) return;
                _hiddenTaskBarGo = bar.gameObject;
                if (_hiddenTaskBarGo.activeSelf) _hiddenTaskBarGo.SetActive(false);
            }
            catch { _hiddenTaskBarGo = null; }
        }

        private static void RestoreTaskBarAfterGarage()
        {
            try { if (_hiddenTaskBarGo != null) _hiddenTaskBarGo.SetActive(true); } catch { }
            _hiddenTaskBarGo = null;
        }

        private static void HideInventoryForGarage()
        {
            try
            {
                if (_inventoryScreen != null)
                {
                    _hiddenInventoryGo = _inventoryScreen.gameObject;
                    if (_hiddenInventoryGo != null && _hiddenInventoryGo.activeSelf)
                        _hiddenInventoryGo.SetActive(false);
                }
            }
            catch { _hiddenInventoryGo = null; }
            HideTaskBarForGarage();
        }

        private static void RestoreInventoryAfterGarage()
        {
            try
            {
                if (_hiddenInventoryGo != null) _hiddenInventoryGo.SetActive(true);
            }
            catch { }
            _hiddenInventoryGo = null;
            RestoreTaskBarAfterGarage();
        }
        internal static void EnsureInventoryTab(InventoryScreen screen, object controllerObj = null)
        {
            try
            {
                _inventoryScreen = screen;
                try
                {
                    var ctrl = controllerObj as InventoryScreen.InventoryScreenController;
                    if (ctrl != null)
                    {
                        var ic = ctrl.InventoryController;
                        if (ic != null) _inventoryController = ic;
                        var pf = ctrl.Profile;
                        if (pf != null) _profile = pf;
                    }
                }
                catch { }
                try { if (screen._backButton != null) _nativeButtonTemplate = screen._backButton.gameObject; } catch { }
                try
                {
                    if (screen._tabDictionary != null)
                    {
                        Tab tpl = null;
                        try { screen._tabDictionary.TryGetValue(EInventoryTab.Overall, out tpl); } catch { tpl = null; }
                        if (tpl == null)
                        {
                            foreach (EInventoryTab t in Enum.GetValues(typeof(EInventoryTab)))
                            {
                                if (t == EInventoryTab.Unchanged) continue;
                                Tab cand;
                                if (!screen._tabDictionary.TryGetValue(t, out cand) || cand == null) continue;
                                if (cand.gameObject != null && cand.gameObject.activeInHierarchy) { tpl = cand; break; }
                            }
                        }
                        if (tpl == null)
                        {
                            foreach (EInventoryTab t in Enum.GetValues(typeof(EInventoryTab)))
                            {
                                if (t == EInventoryTab.Unchanged) continue;
                                Tab cand;
                                if (screen._tabDictionary.TryGetValue(t, out cand) && cand != null) { tpl = cand; break; }
                            }
                        }
                        Tab colorSrc = null;
                        foreach (EInventoryTab t in Enum.GetValues(typeof(EInventoryTab)))
                        {
                            if (t == EInventoryTab.Unchanged) continue;
                            Tab cand;
                            if (!screen._tabDictionary.TryGetValue(t, out cand) || cand == null) continue;
                            if (cand.gameObject == null || !cand.gameObject.activeInHierarchy) continue;
                            bool sel = false;
                            try { sel = cand._selected; } catch { }
                            if (!sel) { colorSrc = cand; break; }
                        }
                        if (tpl != null)
                        {
                            _nativeTabTemplate = tpl.gameObject;
                            var tr = tpl.GetComponent<RectTransform>();
                            if (tr != null && tr.rect.width > 1f && tr.rect.height > 1f) _tabTemplateSize = new Vector2(tr.rect.width, tr.rect.height);
                            SampleTabMetrics(tpl, false);
                            if (colorSrc != null && colorSrc != tpl) SampleTabMetrics(colorSrc, true);
                            try
                            {
                                _tabSpriteNormal = tpl._normalSprite != null ? tpl._normalSprite : (tpl._targetImage != null ? tpl._targetImage.sprite : null);
                                _tabSpriteHover = tpl._hoverSprite != null ? tpl._hoverSprite : _tabSpriteNormal;
                            }
                            catch { }
                        }
                        if (BtrDrivablePlugin.Log != null)
                            BtrDrivablePlugin.Log.LogInfo($"[Btr] garage tab sample: size={_tabTemplateSize.x:0}x{_tabTemplateSize.y:0} font={_tabFontSize:0.#} color={_tabTextColor.r:0.00},{_tabTextColor.g:0.00},{_tabTextColor.b:0.00},{_tabTextColor.a:0.00} fontAsset={(_tabFontAsset != null)}");
                    }
                }
                catch { }
                EnsureTopButton();
                UpdateTopButtonPosition();
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("garage-tab", e); }
        }

        internal static void HideInventoryTab()
        {
            _inventoryScreen = null;
            if (_tabButtonRoot != null) _tabButtonRoot.SetActive(false);
        }

        private static void SampleTabMetrics(Tab tab, bool takeColor)
        {
            if (tab == null) return;
            try
            {
                var tmps = tab.GetComponentsInChildren<TMP_Text>(true);
                if (tmps == null) return;
                for (int i = 0; i < tmps.Length; i++)
                {
                    var tmp = tmps[i];
                    if (tmp == null) continue;
                    if (tmp.fontSize > 1f) _tabFontSize = tmp.fontSize;
                    if (tmp.font != null) _tabFontAsset = tmp.font;
                    if (takeColor && tmp.color.a > 0.5f) { _tabTextColor = tmp.color; break; }
                }
            }
            catch { }
        }

        private static void EnsureTopButton()
        {
            if (_tabButtonRoot != null) { _tabButtonRoot.SetActive(true); return; }
            _tabButtonRoot = new GameObject("BtrGarageTopButtonCanvas",
                Il2CppType.Of<RectTransform>(), Il2CppType.Of<Canvas>(), Il2CppType.Of<CanvasScaler>(), Il2CppType.Of<GraphicRaycaster>());
            UnityEngine.Object.DontDestroyOnLoad(_tabButtonRoot);
            var canvas = _tabButtonRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 8500;
            var scaler = _tabButtonRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            // Native "back button" style: same DefaultUIButton clone used for the garage BACK button
            // (native font, hover highlight and click sound).
            if (_nativeButtonTemplate != null)
            {
                _topNativeButton = CreateNativeButton(_tabButtonRoot.transform, (BtrSummonController.IsChineseLocale() ? "车库" : "GARAGE"), Vector2.zero, Vector2.zero, new Vector2(0f, 0.5f), new Vector2(-1000f, -1000f), TopButtonSize, () => Open(), 22);
                if (_topNativeButton != null)
                {
                    _tabButtonRect = _topNativeButton.GetComponent<RectTransform>();
                    if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogInfo("[Btr] garage top button created (native back style)");
                    return;
                }
            }

            // Fallback: standalone overlay button (own Image + Button + TMP text) when no native template exists.
            var go = NewRectObject("BtrGarageTopButton", _tabButtonRoot.transform);
            _tabButtonRect = go.GetComponent<RectTransform>();
            _tabButtonRect.anchorMin = Vector2.zero; _tabButtonRect.anchorMax = Vector2.zero;
            _tabButtonRect.pivot = new Vector2(0f, 0.5f);
            Vector2 size = _tabTemplateSize.x > 1f && _tabTemplateSize.y > 1f ? _tabTemplateSize : TopButtonSize;
            _tabButtonRect.sizeDelta = size;
            _tabButtonRect.anchoredPosition = new Vector2(-1000f, -1000f);

            var bg = go.AddComponent<Image>();
            bg.raycastTarget = true;
            ApplyNativeSprite(bg, new Color(0.055f, 0.075f, 0.09f, 0.88f));
            var btn = go.AddComponent<Button>();
            SetupHover(btn, bg);
            try { btn.onClick.AddListener((UnityAction)(Action)(() => Open())); } catch { }
            try
            {
                var fb = go.AddComponent<ButtonFeedback>();
                fb._onPointerClickSound = true;
                fb._onPointerEnterSound = true;
            }
            catch { }

            int fontSize = Mathf.RoundToInt(Mathf.Clamp(_tabFontSize > 1f ? _tabFontSize : 20f, 12f, 28f));
            Color textCol = _tabTextColor.a > 0.05f ? _tabTextColor : new Color(0.84f, 0.86f, 0.84f, 1f);
            var label = CreateText(go.transform, (BtrSummonController.IsChineseLocale() ? "车库" : "GARAGE"), fontSize, textCol, TextAnchor.MiddleCenter);
            // Keep the TMP default font asset (already CJK-capable in-game); the tab font asset is Latin-only.
            label.enableAutoSizing = true;
            label.fontSizeMin = 10f;
            label.fontSizeMax = fontSize;
            var lrt = label.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;
            _topNativeButton = null;
            if (BtrDrivablePlugin.Log != null)
                BtrDrivablePlugin.Log.LogInfo($"[Btr] garage top button created (standalone) size={size.x:0}x{size.y:0} font={fontSize}");
        }

        internal static void Tick()
        {
            try { TickGarageUi(); } catch { }
            try
            {
                if (_tabButtonRoot == null) { UpdateOrbitInput(); return; }
                if (_inventoryScreen == null)
                {
                    if (_tabButtonRoot.activeSelf) _tabButtonRoot.SetActive(false);
                }
                else
                {
                    bool active = false;
                    try
                    {
                        var go = _inventoryScreen.gameObject;
                        active = go != null && go.activeInHierarchy;
                    }
                    catch { active = false; }
                    if (_tabButtonRoot.activeSelf != active) _tabButtonRoot.SetActive(active);
                    if (active) UpdateTopButtonPosition();
                }
            }
            catch { }
            UpdateOrbitInput();
        }

        private static void UpdateTopButtonPosition()
        {
            try
            {
                if (_tabButtonRect == null || _inventoryScreen == null) return;
                if (_inventoryScreen._tabDictionary == null) return;
                float bestX = float.MinValue, bestY = 0f;
                foreach (EInventoryTab tab in Enum.GetValues(typeof(EInventoryTab)))
                {
                    if (tab == EInventoryTab.Unchanged) continue;
                    Tab tabComp;
                    if (!_inventoryScreen._tabDictionary.TryGetValue(tab, out tabComp) || tabComp == null) continue;
                    var go = tabComp.gameObject;
                    if (go == null || !go.activeInHierarchy) continue;
                    var rt = go.GetComponent<RectTransform>();
                    if (rt == null) continue;
                    Vector3 world = rt.TransformPoint(new Vector3(rt.rect.xMax, rt.rect.center.y, 0f));
                    Vector2 sp = RectTransformUtility.WorldToScreenPoint(null, world);
                    if (sp.x > bestX)
                    {
                        bestX = sp.x;
                        bestY = sp.y;
                    }
                }
                if (bestX == float.MinValue) return;
                _tabButtonRect.sizeDelta = _tabTemplateSize;
                _tabButtonRect.anchoredPosition = new Vector2(bestX + 10f, bestY);
            }
            catch { }
        }
        internal static void CloseIfOpen()
        {
            if (_uiRoot != null) Close();
        }

        private const string TinCan2QuestId = "62b7a200b7c0f1e2a3d41002";

        internal static bool HasVehicleAccess()
        {
            try
            {
                var pf = _profile;
                if (pf == null) return false;
                var quests = pf.QuestsData;
                if (quests == null) return false;
                for (int i = 0; i < quests.Count; i++)
                {
                    var q = quests[i];
                    if (q == null) continue;
                    if (q.Id == TinCan2QuestId && q.Status == EFT.Quests.EQuestStatus.Success) return true;
                }
            }
            catch { }
            return false;
        }

        private static void BuildLockedUI()
        {
            _uiRoot = new GameObject("BtrGarageCanvas",
                Il2CppType.Of<RectTransform>(), Il2CppType.Of<Canvas>(), Il2CppType.Of<CanvasScaler>(), Il2CppType.Of<GraphicRaycaster>());
            UnityEngine.Object.DontDestroyOnLoad(_uiRoot);
            var canvas = _uiRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 9000;
            var scaler = _uiRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var bgGo = NewRectObject("InputBlocker", _uiRoot.transform);
            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one; bgRt.offsetMin = Vector2.zero; bgRt.offsetMax = Vector2.zero;
            var bg = bgGo.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.001f);
            bg.raycastTarget = true;

            bool zh = BtrSummonController.IsChineseLocale();
            var title = CreateText(_uiRoot.transform, zh ? "车库" : "GARAGE", 44, new Color(0.88f, 0.88f, 0.84f, 1f), TextAnchor.MiddleLeft);
            var trt = title.GetComponent<RectTransform>();
            trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(0f, 1f); trt.pivot = new Vector2(0f, 1f);
            trt.anchoredPosition = new Vector2(72f, -26f); trt.sizeDelta = new Vector2(520f, 60f);

            Image closeBg; TMP_Text closeTxt; DefaultUIButton closeNat;
            CreateButton(_uiRoot.transform, zh ? "返回" : "BACK", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-54f, -26f), new Vector2(190f, 52f), new Color(0.24f, 0.14f, 0.14f, 1f), () => Close(), out closeBg, out closeTxt, out closeNat);

            var msg = CreateText(_uiRoot.transform, zh ? "尚未拥有载具" : "VEHICLE NOT OWNED", 40, new Color(0.86f, 0.86f, 0.82f, 1f), TextAnchor.MiddleCenter);
            var mrt = msg.GetComponent<RectTransform>();
            mrt.anchorMin = new Vector2(0.5f, 0.5f); mrt.anchorMax = new Vector2(0.5f, 0.5f); mrt.pivot = new Vector2(0.5f, 0.5f);
            mrt.anchoredPosition = new Vector2(0f, 30f); mrt.sizeDelta = new Vector2(1200f, 60f);

            var hint = CreateText(_uiRoot.transform, zh ? "完成「铁皮罐头 - 2」后解锁车库" : "Complete \"Tin Can - 2\" to unlock the garage", 24, new Color(0.60f, 0.61f, 0.59f, 1f), TextAnchor.MiddleCenter);
            var hrt = hint.GetComponent<RectTransform>();
            hrt.anchorMin = new Vector2(0.5f, 0.5f); hrt.anchorMax = new Vector2(0.5f, 0.5f); hrt.pivot = new Vector2(0.5f, 0.5f);
            hrt.anchoredPosition = new Vector2(0f, -30f); hrt.sizeDelta = new Vector2(1200f, 40f);

            _uiRoot.SetActive(true);
        }

        internal static void Open()
        {
            try
            {
                EnsureVariants();
                if (!HasVehicleAccess())
                {
                    if (_uiRoot == null)
                    {
                        Cursor.visible = true;
                        Cursor.lockState = CursorLockMode.None;
                        _spendInFlight = false;
                        _upgradeUiDirty = false;
                        HideInventoryForGarage();
                        BuildLockedUI();
                        if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogInfo("[Btr] garage opened (locked: vehicle not owned)");
                    }
                    else _uiRoot.SetActive(true);
                    return;
                }
                if (_uiRoot != null)
                {
                    _uiRoot.SetActive(true);
                    _upgradeUiDirty = true;
                    RefreshPreview();
                    return;
                }
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
                _spendInFlight = false;
                _upgradeUiDirty = false;
                HideInventoryForGarage();
                BuildPreviewScene();
                BuildUI();
                RefreshPreview();
                if (BtrDrivablePlugin.Log != null)
                    BtrDrivablePlugin.Log.LogInfo($"[Btr] garage opened; variants={Variants.Count} selected={(_selected != null ? _selected.RawName : "none")} upgrades={OwnedUpgrades.Count} roubles={_lastMoney}");
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("garage-open", e); }
        }

        internal static void Close()
        {
            try
            {
                if (_uiRoot != null) { UnityEngine.Object.Destroy(_uiRoot); _uiRoot = null; }
                if (_previewCamera != null) { UnityEngine.Object.Destroy(_previewCamera.gameObject); _previewCamera = null; }
                if (_sceneRoot != null) { UnityEngine.Object.Destroy(_sceneRoot); _sceneRoot = null; }
                _previewModel = null; _previewImage = null; _selectedLabel = null;
                VariantButtons.Clear();
                UpgradeCards.Clear();
                _upgradeMoneyLabel = null;
                CloseUpgradeDetail();
                _spendInFlight = false;
                _upgradeUiDirty = false;
                if (_previewRT != null) { try { _previewRT.Release(); } catch { } UnityEngine.Object.Destroy(_previewRT); _previewRT = null; }
                if (_bgRT != null) { try { _bgRT.Release(); } catch { } UnityEngine.Object.Destroy(_bgRT); _bgRT = null; }
                _bgCamera = null; _bgQuad = null; _bgQuadMat = null;
                BokehQuads.Clear();
                BackdropPanels.Clear();
                if (_garageScene.IsValid()) { try { SceneManager.UnloadSceneAsync(_garageScene); } catch { } }
                try
                {
                    if (_previousActiveScene.IsValid()) SceneManager.SetActiveScene(_previousActiveScene);
                }
                catch { }
                RestoreInventoryAfterGarage();
                _built = false;
                _orbitDragging = false;
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("garage-close", e); }
        }

        private static void EnsureVariants()
        {
            if (Variants.Count > 0) return;
            string[] keys = { "Cleare", "Dirt", "HeavyDirt", "Tarcola" };
            bool zhV = BtrSummonController.IsChineseLocale();
            string[] labels = zhV ? new[] { "干净", "泥污", "重度泥污", "TARKOLA" } : new[] { "CLEAN", "DIRT", "HEAVY DIRT", "TARKOLA" };
            for (int i = 0; i < keys.Length; i++)
            {
                string k = keys[i];
                try
                {
                    var pf = Resources.Load<GameObject>("BTRTemplates/Client/BTRView/Variants/" + k + "/BTRView" + k);
                    if (pf != null)
                        Variants.Add(new Variant { RawName = k, Name = labels[i], Prefab = pf });
                }
                catch { }
            }
            if (Variants.Count == 0)
            {
                try
                {
                    var all = Resources.LoadAll<GameObject>("BTRTemplates/Client/BTRView/Variants");
                    if (all != null)
                        for (int i = 0; i < all.Length && Variants.Count < 4; i++)
                            if (all[i] != null) Variants.Add(new Variant { RawName = all[i].name, Name = all[i].name, Prefab = all[i] });
                }
                catch { }
            }
            LoadPrefs();
            for (int i = 0; i < Variants.Count; i++)
            {
                if (string.Equals(Variants[i].RawName, _savedSkin, StringComparison.OrdinalIgnoreCase))
                {
                    _selected = Variants[i];
                    break;
                }
            }
            if (_selected == null && BtrDrivablePlugin.Cfg != null)
            {
                string want = BtrDrivablePlugin.Cfg.Skin.Value;
                for (int i = 0; i < Variants.Count; i++)
                    if (Variants[i].RawName.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0) { _selected = Variants[i]; break; }
            }
            if (_selected == null && Variants.Count > 0) _selected = Variants[0];
        }

        internal static void LoadPrefs()
        {
            if (_prefsLoaded) return;
            _prefsLoaded = true;
            try
            {
                if (!System.IO.File.Exists(PrefsPath)) return;
                var lines = System.IO.File.ReadAllLines(PrefsPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = (lines[i] ?? string.Empty).Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (string.Equals(k, "skin", StringComparison.OrdinalIgnoreCase)) _savedSkin = v;
                    else if (string.Equals(k, "upgrade", StringComparison.OrdinalIgnoreCase) && v.Length > 0) OwnedUpgrades.Add(v);
                }
            }
            catch { }
        }

        internal static void SavePrefs()
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("# BTR Drivable garage preferences");
                sb.AppendLine("skin=" + (_selected != null ? _selected.RawName : _savedSkin));
                foreach (var u in OwnedUpgrades) sb.AppendLine("upgrade=" + u);
                System.IO.File.WriteAllText(PrefsPath, sb.ToString());
            }
            catch (Exception e) { LogWarning("[Btr] garage prefs save failed: " + e.Message); }
        }

        internal static bool UpgradeOwned(string key)
        {
            LoadPrefs();
            return OwnedUpgrades.Contains(key);
        }


        private static string PrettyName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "BTR-82A";
            if (raw.IndexOf("Tarcola", StringComparison.OrdinalIgnoreCase) >= 0) return "BTR-82A · Tarcola";
            if (raw.IndexOf("HeavyDirt", StringComparison.OrdinalIgnoreCase) >= 0) return "BTR-82A · HeavyDirt";
            if (raw.IndexOf("Dirt", StringComparison.OrdinalIgnoreCase) >= 0) return "BTR-82A · Dirt";
            if (raw.IndexOf("Cleare", StringComparison.OrdinalIgnoreCase) >= 0) return "BTR-82A · Cleare";
            return raw;
        }

        private static Font GetFont()
        {
            if (_font != null) return _font;
            try { _font = Font.CreateDynamicFontFromOSFont("Microsoft YaHei", 24); } catch { }
            if (_font == null) { try { _font = Font.CreateDynamicFontFromOSFont("SimHei", 24); } catch { } }
            if (_font == null) { try { _font = Font.CreateDynamicFontFromOSFont("Arial", 24); } catch { } }
            if (_font == null) { try { _font = Font.GetDefault(); } catch { } }
            return _font;
        }

        private static GameObject NewRectObject(string name, Transform parent)
        {
            var go = new GameObject(name, Il2CppType.Of<RectTransform>());
            if (parent != null) go.transform.SetParent(parent, false);
            return go;
        }

        private static TextAlignmentOptions ToTmpAlignment(TextAnchor a)
        {
            switch (a)
            {
                case TextAnchor.UpperLeft: return TextAlignmentOptions.TopLeft;
                case TextAnchor.UpperCenter: return TextAlignmentOptions.Top;
                case TextAnchor.UpperRight: return TextAlignmentOptions.TopRight;
                case TextAnchor.MiddleLeft: return TextAlignmentOptions.Left;
                case TextAnchor.MiddleCenter: return TextAlignmentOptions.Center;
                case TextAnchor.MiddleRight: return TextAlignmentOptions.Right;
                case TextAnchor.LowerLeft: return TextAlignmentOptions.BottomLeft;
                case TextAnchor.LowerCenter: return TextAlignmentOptions.Bottom;
                case TextAnchor.LowerRight: return TextAlignmentOptions.BottomRight;
                default: return TextAlignmentOptions.Center;
            }
        }

        private static TMP_Text CreateText(Transform parent, string text, int size, Color color, TextAnchor align)
        {
            var go = NewRectObject("Text", parent);
            var t = go.AddComponent<TextMeshProUGUI>();
            try { t.font = TMP_Settings.defaultFontAsset; } catch { }
            t.fontSize = size;
            t.color = color;
            t.alignment = ToTmpAlignment(align);
            t.text = text;
            t.raycastTarget = false;
            return t;
        }


        private static DefaultUIButton CreateNativeButton(Transform parent, string label, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 size, Action onClick, int fontSize)
        {
            return CreateNativeButtonEx(parent, label, anchorMin, anchorMax, pivot, anchoredPos, size, onClick, fontSize, null);
        }

        private static DefaultUIButton CreateNativeButtonEx(Transform parent, string label, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 size, Action onClick, int fontSize, Sprite icon)
        {
            if (_nativeButtonTemplate == null) return null;
            try
            {
                var go = UnityEngine.Object.Instantiate(_nativeButtonTemplate, parent, false);
                go.name = "NativeBtn_" + label;
                go.SetActive(true);
                var rt = go.GetComponent<RectTransform>();
                if (rt != null)
                {
                    rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; rt.pivot = pivot;
                    rt.anchoredPosition = anchoredPos; rt.sizeDelta = size;
                }
                var db = go.GetComponent<DefaultUIButton>();
                if (db == null) { UnityEngine.Object.Destroy(go); return null; }
                try { db.OnClick.RemoveAllListeners(); } catch { }
                try { db.OnClick.AddListener((UnityAction)(Action)onClick); } catch { }
                try { db.SetRawText(label, fontSize); } catch { }
                try { if (icon != null) db.SetIcon(icon, icon); } catch { }
                try { db.Interactable = true; } catch { }
                return db;
            }
            catch (Exception e) { LogWarning("[Btr] native button failed: " + e.Message); return null; }
        }
        private static Button CreateButton(Transform parent, string label, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 anchoredPos, Vector2 size, Color bg, Action onClick, out Image bgImage, out TMP_Text labelText, out DefaultUIButton nativeBtn)
        {
            var nb = CreateNativeButton(parent, label, anchorMin, anchorMax, pivot, anchoredPos, size, onClick, 22);
            if (nb != null)
            {
                bgImage = null; labelText = null; nativeBtn = nb;
                return null;
            }
            nativeBtn = null;
            var go = NewRectObject("Btn_" + label, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos; rt.sizeDelta = size;
            bgImage = go.AddComponent<Image>();
            bgImage.color = bg;
            bgImage.raycastTarget = true;
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = bgImage;
            btn.transition = Selectable.Transition.ColorTint;
            try { btn.onClick.AddListener((UnityAction)(Action)onClick); } catch { }
            labelText = CreateText(go.transform, label, 22, new Color(0.94f, 0.94f, 0.9f, 1f), TextAnchor.MiddleCenter);
            var trt = labelText.GetComponent<RectTransform>();
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
            return btn;
        }

        private static void ApplyNativeSprite(Image img, Color fallback)
        {
            if (img == null) return;
            try
            {
                if (_tabSpriteNormal != null)
                {
                    img.sprite = _tabSpriteNormal;
                    img.type = _tabSpriteNormal.border.sqrMagnitude > 0.01f ? Image.Type.Sliced : Image.Type.Simple;
                    img.color = Color.white;
                    return;
                }
            }
            catch { }
            img.color = fallback;
        }

        private static void SetupHover(Button btn, Image bg)
        {
            if (btn == null || bg == null) return;
            try
            {
                btn.targetGraphic = bg;
                if (_tabSpriteHover != null && _tabSpriteNormal != null)
                {
                    bg.sprite = _tabSpriteNormal;
                    btn.transition = Selectable.Transition.SpriteSwap;
                    var ss = btn.spriteState;
                    ss.highlightedSprite = _tabSpriteHover;
                    ss.pressedSprite = _tabSpriteHover;
                    ss.selectedSprite = _tabSpriteNormal;
                    ss.disabledSprite = _tabSpriteNormal;
                    btn.spriteState = ss;
                }
                else
                {
                    btn.transition = Selectable.Transition.ColorTint;
                    var cb = btn.colors;
                    cb.normalColor = new Color(0.78f, 0.78f, 0.78f, 1f);
                    cb.highlightedColor = Color.white;
                    cb.pressedColor = Color.white;
                    cb.selectedColor = new Color(0.78f, 0.78f, 0.78f, 1f);
                    cb.disabledColor = new Color(0.5f, 0.5f, 0.5f, 1f);
                    cb.colorMultiplier = 1f;
                    cb.fadeDuration = 0.06f;
                    btn.colors = cb;
                }
            }
            catch { }
        }

        private static void BuildUI()
        {
            _uiRoot = new GameObject("BtrGarageCanvas",
                Il2CppType.Of<RectTransform>(), Il2CppType.Of<Canvas>(), Il2CppType.Of<CanvasScaler>(), Il2CppType.Of<GraphicRaycaster>());
            UnityEngine.Object.DontDestroyOnLoad(_uiRoot);
            var canvas = _uiRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 9000;
            var scaler = _uiRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var bgGo = NewRectObject("InputBlocker", _uiRoot.transform);
            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero; bgRt.anchorMax = Vector2.one; bgRt.offsetMin = Vector2.zero; bgRt.offsetMax = Vector2.zero;
            var bg = bgGo.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.001f);
            bg.raycastTarget = true;

            var title = CreateText(_uiRoot.transform, (BtrSummonController.IsChineseLocale() ? "车库" : "GARAGE"), 44, new Color(0.88f, 0.88f, 0.84f, 1f), TextAnchor.MiddleLeft);
            var trt = title.GetComponent<RectTransform>();
            trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(0f, 1f); trt.pivot = new Vector2(0f, 1f);
            trt.anchoredPosition = new Vector2(72f, -26f); trt.sizeDelta = new Vector2(520f, 60f);

            _selectedLabel = CreateText(_uiRoot.transform, "", 24, new Color(0.60f, 0.61f, 0.59f, 1f), TextAnchor.MiddleLeft);
            var srt = _selectedLabel.GetComponent<RectTransform>();
            srt.anchorMin = new Vector2(0f, 1f); srt.anchorMax = new Vector2(0f, 1f); srt.pivot = new Vector2(0f, 1f);
            srt.anchoredPosition = new Vector2(74f, -88f); srt.sizeDelta = new Vector2(760f, 40f);

            Image closeBg; TMP_Text closeTxt; DefaultUIButton closeNat;
            CreateButton(_uiRoot.transform, (BtrSummonController.IsChineseLocale() ? "返回" : "BACK"), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-54f, -26f), new Vector2(190f, 52f), new Color(0.24f, 0.14f, 0.14f, 1f), () => Close(), out closeBg, out closeTxt, out closeNat);

            // Appearance list (left column with thumbnails) and component upgrades (bottom strip).
            BuildAppearanceColumn();
            BuildUpgradePanel();
            BuildStatusPanel();
            _uiRoot.SetActive(true);
        }

        private static string TwoLineLabel(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            int sp = raw.IndexOf(' ');
            if (sp <= 0) return raw;
            return raw.Substring(0, sp) + "\n" + raw.Substring(sp + 1);
        }

        private static void BuildAppearanceColumn()
        {
            var header = CreateText(_uiRoot.transform, (BtrSummonController.IsChineseLocale() ? "外观" : "APPEARANCE"), 20, new Color(0.82f, 0.83f, 0.80f, 1f), TextAnchor.MiddleLeft);
            var hrt = header.GetComponent<RectTransform>();
            hrt.anchorMin = new Vector2(0f, 0.5f); hrt.anchorMax = new Vector2(0f, 0.5f); hrt.pivot = new Vector2(0f, 0.5f);
            hrt.anchoredPosition = new Vector2(40f, 205f); hrt.sizeDelta = new Vector2(256f, 30f);

            if (Variants.Count == 0)
            {
                var none = CreateText(_uiRoot.transform, (BtrSummonController.IsChineseLocale() ? "未找到 BTR 外观资源" : "BTR appearance assets not found"), 20, Color.gray, TextAnchor.MiddleLeft);
                var nrt = none.GetComponent<RectTransform>();
                nrt.anchorMin = new Vector2(0f, 0.5f); nrt.anchorMax = new Vector2(0f, 0.5f); nrt.pivot = new Vector2(0f, 0.5f);
                nrt.anchoredPosition = new Vector2(40f, 146f); nrt.sizeDelta = new Vector2(256f, 32f);
                return;
            }

            const float entryW = 252f, entryH = 86f, spacing = 10f;
            for (int i = 0; i < Variants.Count; i++)
            {
                int idx = i;
                var v = Variants[i];
                string label = TwoLineLabel(v.Name);
                var go = NewRectObject("VariantEntry_" + v.RawName, _uiRoot.transform);
                var rt = go.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0f, 0.5f); rt.anchorMax = new Vector2(0f, 0.5f); rt.pivot = new Vector2(0f, 0.5f);
                rt.anchoredPosition = new Vector2(40f, 146f - i * (entryH + spacing));
                rt.sizeDelta = new Vector2(entryW, entryH);
                var frame = go.AddComponent<Image>();
                frame.raycastTarget = true;
                ApplyNativeSprite(frame, new Color(0.075f, 0.08f, 0.085f, 0.86f));
                var btn = go.AddComponent<Button>();
                SetupHover(btn, frame);
                try { btn.onClick.AddListener((UnityAction)(Action)(() => SelectVariant(idx))); } catch { }
                try
                {
                    var fb = go.AddComponent<ButtonFeedback>();
                    fb._onPointerClickSound = true;
                    fb._onPointerEnterSound = true;
                }
                catch { }

                var thumbGo = NewRectObject("Thumb", go.transform);
                var trt = thumbGo.GetComponent<RectTransform>();
                trt.anchorMin = new Vector2(0f, 0.5f); trt.anchorMax = new Vector2(0f, 0.5f); trt.pivot = new Vector2(0f, 0.5f);
                trt.anchoredPosition = new Vector2(4f, 0f); trt.sizeDelta = new Vector2(128f, 78f);
                var thumb = thumbGo.AddComponent<Image>();
                thumb.raycastTarget = false;
                if (v.Thumb != null) { thumb.sprite = v.Thumb; thumb.color = Color.white; }
                else { thumb.color = new Color(0.30f, 0.30f, 0.30f, 1f); }

                var txt = CreateText(go.transform, label, 18, new Color(0.80f, 0.81f, 0.78f, 1f), TextAnchor.MiddleLeft);
                txt.lineSpacing = -2f;
                var txtRt = txt.GetComponent<RectTransform>();
                txtRt.anchorMin = new Vector2(0f, 0.5f); txtRt.anchorMax = new Vector2(0f, 0.5f); txtRt.pivot = new Vector2(0f, 0.5f);
                txtRt.anchoredPosition = new Vector2(140f, 0f); txtRt.sizeDelta = new Vector2(106f, 78f);

                VariantButtons.Add(new VariantButton(btn, frame, txt, null, label, v));
            }
        }

        private static void BuildUpgradePanel()
        {
            const float panelH = 190f;
            var panelGo = NewRectObject("UpgradePanel", _uiRoot.transform);
            var prt = panelGo.GetComponent<RectTransform>();
            prt.anchorMin = new Vector2(0f, 0f); prt.anchorMax = new Vector2(1f, 0f); prt.pivot = new Vector2(0.5f, 0f);
            prt.sizeDelta = new Vector2(-72f, panelH);
            prt.anchoredPosition = new Vector2(0f, 18f);
            var bg = panelGo.AddComponent<Image>();
            bg.color = new Color(0.02f, 0.021f, 0.024f, 0.88f);
            bg.raycastTarget = true;

            var line = NewRectObject("TopLine", panelGo.transform);
            var lrt = line.GetComponent<RectTransform>();
            lrt.anchorMin = new Vector2(0f, 1f); lrt.anchorMax = new Vector2(1f, 1f); lrt.pivot = new Vector2(0.5f, 1f);
            lrt.sizeDelta = new Vector2(0f, 2f); lrt.anchoredPosition = Vector2.zero;
            var lineImg = line.AddComponent<Image>();
            lineImg.color = new Color(1f, 1f, 1f, 0.14f);
            lineImg.raycastTarget = false;

            var title = CreateText(panelGo.transform, (BtrSummonController.IsChineseLocale() ? "组件升级" : "COMPONENT UPGRADES"), 20, new Color(0.86f, 0.86f, 0.82f, 1f), TextAnchor.MiddleLeft);
            var trt = title.GetComponent<RectTransform>();
            trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(0f, 1f); trt.pivot = new Vector2(0f, 1f);
            trt.anchoredPosition = new Vector2(16f, -6f); trt.sizeDelta = new Vector2(520f, 28f);

            _upgradeMoneyLabel = CreateText(panelGo.transform, "", 20, new Color(0.86f, 0.86f, 0.82f, 1f), TextAnchor.MiddleRight);
            var mrt = _upgradeMoneyLabel.GetComponent<RectTransform>();
            mrt.anchorMin = new Vector2(1f, 1f); mrt.anchorMax = new Vector2(1f, 1f); mrt.pivot = new Vector2(1f, 1f);
            mrt.anchoredPosition = new Vector2(-16f, -6f); mrt.sizeDelta = new Vector2(520f, 28f);

            UpgradeCards.Clear();
            bool zh = BtrSummonController.IsChineseLocale();
            int n = UpgradeOrder.Length;
            const float padX = 16f, gap = 8f, cardH = 124f;
            float panelW = 1920f - 72f;
            float cardW = (panelW - padX * 2f - gap * (n - 1)) / n;
            for (int i = 0; i < n; i++)
            {
                UpgradeDef def;
                if (!UpgradeDefs.TryGetValue(UpgradeOrder[i], out def) || def == null) continue;
                var cardGo = NewRectObject("UpgradeCard_" + def.Key, panelGo.transform);
                var crt = cardGo.GetComponent<RectTransform>();
                crt.anchorMin = new Vector2(0f, 0f); crt.anchorMax = new Vector2(0f, 0f); crt.pivot = new Vector2(0f, 0f);
                crt.anchoredPosition = new Vector2(padX + i * (cardW + gap), 10f);
                crt.sizeDelta = new Vector2(cardW, cardH);
                var cbg = cardGo.AddComponent<Image>();
                cbg.raycastTarget = true;
                ApplyNativeSprite(cbg, new Color(0.105f, 0.11f, 0.115f, 0.94f));
                var btn = cardGo.AddComponent<Button>();
                SetupHover(btn, cbg);
                var captured = def;
                try { btn.onClick.AddListener((UnityAction)(Action)(() => OpenUpgradeDetail(captured))); } catch { }
                try
                {
                    var fb = cardGo.AddComponent<ButtonFeedback>();
                    fb._onPointerClickSound = true;
                    fb._onPointerEnterSound = true;
                }
                catch { }

                var iconGo = NewRectObject("Icon", cardGo.transform);
                var irt = iconGo.GetComponent<RectTransform>();
                irt.anchorMin = new Vector2(0.5f, 1f); irt.anchorMax = new Vector2(0.5f, 1f); irt.pivot = new Vector2(0.5f, 1f);
                irt.anchoredPosition = new Vector2(0f, -7f); irt.sizeDelta = new Vector2(44f, 44f);
                var iconImg = iconGo.AddComponent<Image>();
                iconImg.raycastTarget = false;
                iconImg.sprite = GetUpgradeIconSprite(def.Key);
                iconImg.color = Color.white;

                var nameTxt = CreateText(cardGo.transform, zh ? def.NameZh : def.NameEn, 16, new Color(0.86f, 0.86f, 0.82f, 1f), TextAnchor.MiddleCenter);
                nameTxt.enableAutoSizing = true; nameTxt.fontSizeMin = 11f; nameTxt.fontSizeMax = 16f;
                var nrt = nameTxt.GetComponent<RectTransform>();
                nrt.anchorMin = new Vector2(0f, 1f); nrt.anchorMax = new Vector2(1f, 1f); nrt.pivot = new Vector2(0.5f, 1f);
                nrt.anchoredPosition = new Vector2(0f, -53f); nrt.sizeDelta = new Vector2(-8f, 22f);

                var costTxt = CreateText(cardGo.transform, "", 14, new Color(0.84f, 0.84f, 0.80f, 1f), TextAnchor.MiddleCenter);
                costTxt.enableAutoSizing = true; costTxt.fontSizeMin = 9f; costTxt.fontSizeMax = 14f;
                var crt2 = costTxt.GetComponent<RectTransform>();
                crt2.anchorMin = new Vector2(0f, 0f); crt2.anchorMax = new Vector2(1f, 0f); crt2.pivot = new Vector2(0.5f, 0f);
                crt2.anchoredPosition = new Vector2(0f, 6f); crt2.sizeDelta = new Vector2(-8f, 20f);

                UpgradeCards.Add(new UpgradeCard { Key = def.Key, Background = cbg, Icon = iconImg, Name = nameTxt, Cost = costTxt });
            }
            _upgradeUiDirty = true;
        }

        /// <summary>Resolves key placeholders ({REPAIR} / {EXTRACT} / {VISION}) in upgrade texts using the current F12 key binds.</summary>
        private static string UpgradeKeyText(string text, bool zh)
        {
            if (string.IsNullOrEmpty(text)) return text;
            try
            {
                var cfg = BtrDrivablePlugin.Cfg;
                if (cfg == null) return text;
                if (text.IndexOf('{') < 0) return text;
                text = text.Replace("{REPAIR}", BtrConfig.KeyLabel(cfg.RepairKey.Value, zh));
                text = text.Replace("{EXTRACT}", BtrConfig.KeyLabel(cfg.ExtractKey.Value, zh));
                text = text.Replace("{VISION}", BtrConfig.KeyLabel(cfg.VisionKey.Value, zh));
            }
            catch { }
            return text;
        }

        private static Dictionary<string, UpgradeDef> BuildUpgradeDefs()
        {
            var defs = new Dictionary<string, UpgradeDef>(StringComparer.OrdinalIgnoreCase);
            Action<string, string, string, long, string, string, string, string> add = (key, zhName, enName, cost, bonusZh, bonusEn, descZh, descEn) =>
                defs[key] = new UpgradeDef { Key = key, NameZh = zhName, NameEn = enName, Cost = cost, BonusZh = bonusZh, BonusEn = bonusEn, DescZh = descZh, DescEn = descEn };
            add(BtrUpgrades.Engine, "发动机", "ENGINE", 1000000,
                "前进 / 倒车极速  +20%", "Forward / reverse top speed  +20%",
                "升级涡轮增压与排气系统，让这台 15 吨的钢铁巨兽跑得更快。", "Upgraded turbo and exhaust let this 15-tonne beast move faster.");
            add(BtrUpgrades.Transmission, "传动装置", "TRANSMISSION", 1000000,
                "转向角度与转向速率  +20%", "Steering angle and steering rate  +20%",
                "强化变速箱与转向机构，车身转向更灵活、响应更快。", "Reinforced gearbox and steering linkages make the hull turn faster and more responsively.");
            add(BtrUpgrades.Armor, "加固装甲", "REINFORCED ARMOR", 1000000,
                "车体耐久上限  +50%", "Hull durability  +50%",
                "在车体关键部位加装附加装甲板，显著提升耐久上限。", "Additional armour plates bolted onto key areas significantly raise hull durability.");
            add(BtrUpgrades.FuelTank, "大型油箱", "LARGE FUEL TANK", 1000000,
                "油箱容量  +50%", "Fuel capacity  +50%",
                "换装大容量油箱，长途奔袭与绕图机动更从容。", "A larger fuel tank gives the BTR much more range between refuels.");
            add(BtrUpgrades.Repair, "紧急维修", "EMERGENCY REPAIR", 1000000,
                "解锁：按住 {REPAIR} 5 秒回复 25% 耐久（冷却 30 秒）", "Unlocks: hold {REPAIR} for 5s to restore 25% hull (30s cooldown)",
                "车载应急损管套件。车体受损时可在战局中临时抢修，每次回复四分之一耐久。", "On-board damage control kit. Patch up the hull mid-raid for a quarter of its durability.");
            add(BtrUpgrades.Traverse, "方向机", "TURRET TRAVERSE", 1000000,
                "炮塔方向转速  +40%", "Turret traverse speed  +40%",
                "更换高转速炮塔方向机，炮塔跟随瞄准更快。", "A faster traverse drive makes the turret track your aim more quickly.");
            add(BtrUpgrades.Elevation, "高低机", "TURRET ELEVATION", 1000000,
                "炮塔仰角 +15°，俯角 +3°", "Turret elevation +15°, depression +3°",
                "改进高低机行程，扩大对空与对地射界。", "Extended elevation gear enlarges the turret's firing arc, both up and down.");
            add(BtrUpgrades.NightVision, "夜视仪", "NIGHT VISION", 1000000,
                "解锁：开镜时按 {VISION} 切换夜视", "Unlocks: press {VISION} while scoped for night vision",
                "加装车长夜视仪，改善夜间观察与瞄准能力。", "Adds a commander's night vision device for better observation and aiming at night.");
            add(BtrUpgrades.Thermal, "热成像", "THERMAL IMAGING", 10000000,
                "解锁：开镜时按 {VISION} 切换热成像", "Unlocks: press {VISION} while scoped for thermal imaging",
                "加装热成像模块，在黑夜与烟雾中也能锁定目标。", "Adds a thermal imaging module so targets stand out in darkness and smoke.");
            add(BtrUpgrades.TerrainMap, "地形图", "TERRAIN MAP", 1000000,
                "解锁：在载具内按住 {EXTRACT} 5 秒直接撤离战局", "Unlocks: hold {EXTRACT} for 5s inside the vehicle to extract",
                "车载地形图与撤离引导系统。在载具内长按 {EXTRACT} 确认撤离点，5 秒后直接撤离当前战局。", "On-board terrain map and extraction guidance. Hold {EXTRACT} inside the vehicle for 5 seconds to leave the raid directly.");
            return defs;
        }

        private static void TickGarageUi()
        {
            if (_uiRoot == null) return;
            if (_upgradeUiDirty) { _upgradeUiDirty = false; RefreshUpgradeUI(); }
            if (_spendInFlight && Time.unscaledTime > _spendDeadline)
            {
                _spendInFlight = false;
                _upgradeUiDirty = true;
                LogWarning("[Btr] garage: rouble transaction timed out");
            }
            if (!_spendInFlight && Time.unscaledTime >= _nextMoneyPoll)
            {
                _nextMoneyPoll = Time.unscaledTime + 1.5f;
                long m = CountRoubles(GetStash());
                if (m != _lastMoney) { _lastMoney = m; RefreshUpgradeUI(); }
            }
        }

        private static void UpdateMoneyLabel()
        {
            _lastMoney = CountRoubles(GetStash());
            if (_upgradeMoneyLabel != null)
            {
                bool zh = BtrSummonController.IsChineseLocale();
                _upgradeMoneyLabel.text = (zh ? "卢布  " : "ROUBLES  ") + (_lastMoney >= 0 ? FormatRub(_lastMoney) : "--");
            }
        }

        private static void RefreshUpgradeUI()
        {
            UpdateMoneyLabel();
            bool zh = BtrSummonController.IsChineseLocale();
            long money = _lastMoney;
            bool native = _tabSpriteNormal != null;
            for (int i = 0; i < UpgradeCards.Count; i++)
            {
                var card = UpgradeCards[i];
                if (card == null) continue;
                UpgradeDef def;
                if (!UpgradeDefs.TryGetValue(card.Key, out def) || def == null) continue;
                bool owned = OwnedUpgrades.Contains(card.Key);
                bool afford = !owned && money >= def.Cost;
                if (card.Background != null)
                {
                    if (native)
                        card.Background.color = owned ? new Color(0.74f, 0.92f, 0.78f, 1f) : (afford ? Color.white : new Color(0.60f, 0.60f, 0.60f, 1f));
                    else
                        card.Background.color = owned ? new Color(0.075f, 0.11f, 0.085f, 0.92f)
                            : (afford ? new Color(0.105f, 0.11f, 0.115f, 0.94f) : new Color(0.062f, 0.064f, 0.068f, 0.88f));
                }
                if (card.Icon != null)
                    card.Icon.color = owned ? new Color(0.58f, 0.86f, 0.60f, 1f) : (afford ? new Color(0.86f, 0.86f, 0.82f, 1f) : new Color(0.42f, 0.42f, 0.40f, 0.95f));
                if (card.Cost != null)
                {
                    if (owned)
                    {
                        card.Cost.text = zh ? "已安装" : "INSTALLED";
                        card.Cost.color = new Color(0.58f, 0.86f, 0.60f, 1f);
                    }
                    else
                    {
                        card.Cost.text = FormatRub(def.Cost);
                        card.Cost.color = afford ? new Color(0.86f, 0.86f, 0.82f, 1f) : new Color(0.52f, 0.52f, 0.50f, 1f);
                    }
                }
            }
            RefreshStatusPanel();
            RefreshUpgradeDetail();
        }

        private static void BuildStatusPanel()
        {
            bool zh = BtrSummonController.IsChineseLocale();
            var panel = NewRectObject("StatusPanel", _uiRoot.transform);
            var prt = panel.GetComponent<RectTransform>();
            prt.anchorMin = new Vector2(1f, 0.5f); prt.anchorMax = new Vector2(1f, 0.5f); prt.pivot = new Vector2(1f, 0.5f);
            prt.anchoredPosition = new Vector2(-36f, 40f); prt.sizeDelta = new Vector2(300f, 306f);
            var bg = panel.AddComponent<Image>();
            bg.raycastTarget = false;
            ApplyNativeSprite(bg, new Color(0.02f, 0.021f, 0.024f, 0.85f));

            var title = CreateText(panel.transform, zh ? "载具状态" : "VEHICLE STATUS", 18, new Color(0.86f, 0.86f, 0.82f, 1f), TextAnchor.MiddleLeft);
            var trt = title.GetComponent<RectTransform>();
            trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(0f, 1f); trt.pivot = new Vector2(0f, 1f);
            trt.anchoredPosition = new Vector2(16f, -10f); trt.sizeDelta = new Vector2(268f, 26f);

            var sep = NewRectObject("Sep", panel.transform);
            var seprt = sep.GetComponent<RectTransform>();
            seprt.anchorMin = new Vector2(0f, 1f); seprt.anchorMax = new Vector2(1f, 1f); seprt.pivot = new Vector2(0.5f, 1f);
            seprt.anchoredPosition = new Vector2(0f, -40f); seprt.sizeDelta = new Vector2(-28f, 1f);
            var sepImg = sep.AddComponent<Image>();
            sepImg.color = new Color(1f, 1f, 1f, 0.12f);
            sepImg.raycastTarget = false;

            float y = -48f;
            _statDurability = AddStatusRow(panel.transform, ref y, zh ? "耐久" : "DURABILITY");
            _statFuel = AddStatusRow(panel.transform, ref y, zh ? "燃料" : "FUEL");
            _statSpeed = AddStatusRow(panel.transform, ref y, zh ? "极速" : "TOP SPEED");
            _statSteer = AddStatusRow(panel.transform, ref y, zh ? "转向" : "STEERING");
            _statElev = AddStatusRow(panel.transform, ref y, zh ? "俯仰" : "ELEVATION");
            _statGun = AddStatusRow(panel.transform, ref y, zh ? "2A72 主炮" : "2A72 MAIN GUN");
            _statMg = AddStatusRow(panel.transform, ref y, zh ? "PKTM 机枪" : "PKTM MG");
        }

        private static TMP_Text AddStatusRow(Transform parent, ref float y, string label)
        {
            var lab = CreateText(parent, label, 14, new Color(0.62f, 0.63f, 0.60f, 1f), TextAnchor.MiddleLeft);
            lab.enableAutoSizing = true; lab.fontSizeMin = 9f; lab.fontSizeMax = 14f;
            var lrt = lab.GetComponent<RectTransform>();
            lrt.anchorMin = new Vector2(0f, 1f); lrt.anchorMax = new Vector2(0f, 1f); lrt.pivot = new Vector2(0f, 1f);
            lrt.anchoredPosition = new Vector2(16f, y); lrt.sizeDelta = new Vector2(170f, 22f);
            var val = CreateText(parent, "", 14, new Color(0.86f, 0.86f, 0.82f, 1f), TextAnchor.MiddleRight);
            val.enableAutoSizing = true; val.fontSizeMin = 9f; val.fontSizeMax = 14f;
            var vrt = val.GetComponent<RectTransform>();
            vrt.anchorMin = new Vector2(1f, 1f); vrt.anchorMax = new Vector2(1f, 1f); vrt.pivot = new Vector2(1f, 1f);
            vrt.anchoredPosition = new Vector2(-16f, y); vrt.sizeDelta = new Vector2(120f, 22f);
            y -= 28f;
            return val;
        }

        private static void RefreshStatusPanel()
        {
            try
            {
                var cfg = BtrDrivablePlugin.Cfg;
                if (cfg == null) return;
                bool zh = BtrSummonController.IsChineseLocale();
                float hp = Mathf.Max(1f, cfg.VehicleHealth.Value) * BtrUpgrades.ArmorHealthMul;
                float fuel = Mathf.Max(1f, cfg.FuelCapacity.Value) * BtrUpgrades.FuelCapacityMul;
                float top = cfg.MaxSpeedKmh.Value * BtrUpgrades.EngineSpeedMul;
                float rev = cfg.ReverseSpeedKmh.Value * BtrUpgrades.EngineSpeedMul;
                float low = cfg.SteeringLow.Value * BtrUpgrades.SteeringMul;
                float high = cfg.SteeringHigh.Value * BtrUpgrades.SteeringMul;
                float elev = Mathf.Clamp(cfg.TurretElevation.Value + BtrUpgrades.ElevationAdd, 0f, 80f);
                float depr = Mathf.Clamp(cfg.TurretDepression.Value + BtrUpgrades.DepressionAdd, 0f, 30f);
                string unit = zh ? "发" : "rds";
                if (_statDurability != null) _statDurability.text = Mathf.RoundToInt(hp).ToString();
                if (_statFuel != null) _statFuel.text = Mathf.RoundToInt(fuel) + " L";
                if (_statSpeed != null) _statSpeed.text = Mathf.RoundToInt(top) + " / " + Mathf.RoundToInt(rev) + " km/h";
                if (_statSteer != null) _statSteer.text = low.ToString("0.#") + "° / " + high.ToString("0.#") + "°";
                if (_statElev != null) _statElev.text = "+" + Mathf.RoundToInt(elev) + "° / -" + Mathf.RoundToInt(depr) + "°";
                if (_statGun != null) _statGun.text = Mathf.Max(0, cfg.AgsAmmoLimit.Value) + " " + unit;
                if (_statMg != null) _statMg.text = Mathf.Max(0, cfg.MgAmmoLimit.Value) + " " + unit;
            }
            catch { }
        }

        private static void PlayPurchaseSound()
        {
            try
            {
                var gs = UnityEngine.Object.FindObjectOfType<GUISounds>();
                if (gs != null) { gs.PlayUISound(EUISoundType.TradeOperationComplete); return; }
                LogWarning("[Btr] garage: GUISounds not found for purchase sound");
            }
            catch (Exception e) { LogWarning("[Btr] garage purchase sound failed: " + e.Message); }
        }

        private static void TryBuyUpgrade(UpgradeDef def)
        {
            if (def == null) return;
            if (OwnedUpgrades.Contains(def.Key)) return;
            if (_spendInFlight) return;
            _spendInFlight = true;
            _spendDeadline = Time.unscaledTime + 12f;
            SpendRoubles(def.Cost, ok =>
            {
                _spendInFlight = false;
                if (ok)
                {
                    OwnedUpgrades.Add(def.Key);
                    SavePrefs();
                    PlayPurchaseSound();
                    if (BtrDrivablePlugin.Log != null)
                        BtrDrivablePlugin.Log.LogInfo($"[Btr] garage upgrade purchased: {def.Key} cost={def.Cost} total_owned={OwnedUpgrades.Count}");
                }
                else
                {
                    LogWarning($"[Btr] garage upgrade purchase failed: {def.Key} cost={def.Cost}");
                }
                _upgradeUiDirty = true;
            });
        }

        private static Stash GetStash()
        {
            try
            {
                var ic = _inventoryController;
                if (ic != null)
                {
                    var inv = ic.Inventory;
                    if (inv != null) return inv.Stash;
                }
            }
            catch { }
            try
            {
                var pf = _profile;
                if (pf != null)
                {
                    var inv = pf.Inventory;
                    if (inv != null) return inv.Stash;
                }
            }
            catch { }
            return null;
        }

        private static bool IsRouble(Item item)
        {
            if (item == null) return false;
            try { return string.Equals(item.TemplateId.ToString(), RoubleTemplateId, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        private static long CountRoubles(Stash stash)
        {
            if (stash == null) return -1;
            long sum = 0;
            try
            {
                foreach (var item in stash.GetAllItems())
                {
                    if (!IsRouble(item)) continue;
                    int c = item.StackObjectsCount;
                    if (c > 0) sum += c;
                }
            }
            catch (Exception e) { LogWarning("[Btr] garage: rouble count failed: " + e.Message); return -1; }
            return sum;
        }

        private static Item FindLargestRoubleStack(Stash stash)
        {
            Item best = null;
            int bestCount = 0;
            if (stash == null) return null;
            try
            {
                foreach (var item in stash.GetAllItems())
                {
                    if (!IsRouble(item)) continue;
                    int c = item.StackObjectsCount;
                    if (c > bestCount) { best = item; bestCount = c; }
                }
            }
            catch { }
            return best;
        }

        private static string FormatRub(long v)
        {
            try { return v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture); }
            catch { return v.ToString(); }
        }

        private static void SpendRoubles(long cost, Action<bool> done)
        {
            try
            {
                var ic = _inventoryController;
                var stash = GetStash();
                if (ic == null || stash == null)
                {
                    LogWarning("[Btr] garage: inventory controller unavailable; cannot spend roubles");
                    done(false);
                    return;
                }
                long have = CountRoubles(stash);
                if (have < cost) { done(false); return; }
                SpendCallbacks.Clear();
                StepSpend(cost, ic, done);
            }
            catch (Exception e)
            {
                LogWarning("[Btr] garage: spend failed: " + e.Message);
                done(false);
            }
        }

        private static void StepSpend(long remaining, InventoryController ic, Action<bool> done)
        {
            if (remaining <= 0) { done(true); return; }
            var stack = FindLargestRoubleStack(GetStash());
            if (stack == null)
            {
                LogWarning("[Btr] garage: no rouble stack available while spending (remaining=" + remaining + ")");
                done(false);
                return;
            }
            int cnt = stack.StackObjectsCount;
            if (remaining >= cnt)
            {
                OperationResult op;
                try
                {
                    var r = ItemManipulator.Remove(stack, ic, true);
                    if (r.Failed) { LogWarning("[Btr] garage: remove rouble stack rejected: " + r.Error); done(false); return; }
                    op = r;
                }
                catch (Exception e) { LogWarning("[Btr] garage: rouble remove failed: " + e.Message); done(false); return; }
                long left = remaining - cnt;
                RunRoubleTransaction(op, ic, result =>
                {
                    if (result == null || !result.Succeed)
                    {
                        LogWarning("[Btr] garage: rouble remove transaction failed: " + (result != null ? result.Error : "null"));
                        done(false);
                        return;
                    }
                    if (left > 0) StepSpend(left, ic, done);
                    else done(true);
                });
                return;
            }
            // Partial stack: split the cost into a free stash cell (SplitResult is an accepted network
            // operation), then remove that split stack with a second transaction.
            SplitRoublePartial(stack, (int)remaining, ic, done);
        }

        private static bool TrySplitRoublesToFreeCell(Item stack, int take, InventoryController ic, out OperationResult op, out string error)
        {
            op = null;
            error = null;
            var stash = GetStash();
            var grid = stash != null ? stash.Grid : null;
            if (grid == null) { error = "stash grid unavailable"; return false; }
            int w = grid.GridWidth, h = grid.GridHeight;
            if (w <= 0 || h <= 0) { error = "stash grid has invalid size"; return false; }
            bool[] used = null;
            try { used = BuildGridOccupancy(stash, grid, w, h); } catch { used = null; }
            int tried = 0;
            string lastErr = null;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (used != null && used[y * w + x]) continue;
                    try
                    {
                        var addr = grid.CreateItemAddress(new LocationInGrid(x, y, ItemRotation.Horizontal));
                        var r = ItemManipulator.SplitExact(stack, take, addr, ic, ic, true);
                        if (r.Succeeded) { op = r; return true; }
                        lastErr = r.Error != null ? r.Error.ToString() : "rejected";
                    }
                    catch (Exception e) { lastErr = e.Message; }
                    tried++;
                    if (tried > 3000) { error = "no free stash cell found"; return false; }
                }
            }
            error = lastErr != null ? lastErr : "no free stash cell found";
            return false;
        }

        private static bool[] BuildGridOccupancy(Stash stash, Grid grid, int w, int h)
        {
            var used = new bool[w * h];
            long gridPtr = ((Il2CppObjectBase)grid).Pointer.ToInt64();
            foreach (var item in stash.GetAllItems())
            {
                try
                {
                    if (item == null || item.Parent == null) continue;
                    var addr = ((Il2CppObjectBase)item.Parent).TryCast<GridItemAddress>();
                    if (addr == null) continue;
                    var g = addr.Grid;
                    if (g == null || ((Il2CppObjectBase)g).Pointer.ToInt64() != gridPtr) continue;
                    var loc = addr.LocationInGrid;
                    if (loc == null) continue;
                    int iw = Mathf.Max(1, item.Width), ih = Mathf.Max(1, item.Height);
                    if (loc.r == ItemRotation.Vertical) { int t = iw; iw = ih; ih = t; }
                    for (int yy = loc.y; yy < loc.y + ih; yy++)
                        for (int xx = loc.x; xx < loc.x + iw; xx++)
                            if (xx >= 0 && yy >= 0 && xx < w && yy < h) used[yy * w + xx] = true;
                }
                catch { }
            }
            return used;
        }

        private static void SplitRoublePartial(Item stack, int take, InventoryController ic, Action<bool> done)
        {
            try
            {
                OperationResult op;
                string err;
                if (!TrySplitRoublesToFreeCell(stack, take, ic, out op, out err))
                {
                    LogWarning("[Btr] garage: split rouble stack rejected: " + err);
                    done(false);
                    return;
                }
                RunRoubleTransaction(op, ic, result =>
                {
                    if (result == null || !result.Succeed)
                    {
                        LogWarning("[Btr] garage: rouble split transaction failed: " + (result != null ? result.Error : "null"));
                        done(false);
                        return;
                    }
                    var splitStack = FindRoubleStackByCount(GetStash(), take, stack);
                    if (splitStack == null)
                    {
                        LogWarning("[Btr] garage: split rouble stack not found after transaction");
                        done(false);
                        return;
                    }
                    try
                    {
                        var rr = ItemManipulator.Remove(splitStack, ic, true);
                        if (rr.Failed) { LogWarning("[Btr] garage: remove split rouble stack rejected: " + rr.Error); done(false); return; }
                        OperationResult rop = rr;
                        RunRoubleTransaction(rop, ic, result2 =>
                        {
                            if (result2 == null || !result2.Succeed)
                            {
                                LogWarning("[Btr] garage: remove split rouble transaction failed: " + (result2 != null ? result2.Error : "null"));
                                done(false);
                                return;
                            }
                            done(true);
                        });
                    }
                    catch (Exception e) { LogWarning("[Btr] garage: remove split rouble failed: " + e.Message); done(false); }
                });
            }
            catch (Exception e) { LogWarning("[Btr] garage: split rouble failed: " + e.Message); done(false); }
        }

        private static void RunRoubleTransaction(OperationResult op, InventoryController ic, Action<IResult> onDone)
        {
            Action<IResult> cb = null;
            cb = (IResult result) =>
            {
                try { SpendCallbacks.Remove(cb); } catch { }
                try { onDone(result); }
                catch (Exception e) { LogWarning("[Btr] garage: rouble callback failed: " + e.Message); }
            };
            SpendCallbacks.Add(cb);
            try { ic.TryRunNetworkTransaction(op, cb); }
            catch (Exception e)
            {
                try { SpendCallbacks.Remove(cb); } catch { }
                LogWarning("[Btr] garage: rouble network transaction failed: " + e.Message);
                try { onDone(null); } catch { }
            }
        }

        private static Item FindRoubleStackByCount(Stash stash, int count, Item exclude)
        {
            if (stash == null) return null;
            try
            {
                foreach (var item in stash.GetAllItems())
                {
                    if (!IsRouble(item)) continue;
                    if (exclude != null && ((Il2CppObjectBase)item).Pointer == ((Il2CppObjectBase)exclude).Pointer) continue;
                    if (item.StackObjectsCount == count) return item;
                }
            }
            catch { }
            return null;
        }

        private static void AddDetailBar(Transform parent, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size, Color c)
        {
            var go = NewRectObject("Bar", parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = aMin; rt.anchorMax = aMax; rt.pivot = pivot;
            rt.anchoredPosition = pos; rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.color = c;
            img.raycastTarget = false;
        }

        private static void CloseUpgradeDetail()
        {
            try { if (_detailRoot != null) UnityEngine.Object.Destroy(_detailRoot); } catch { }
            _detailRoot = null;
            _detailDef = null;
            _detailBonus = null; _detailDesc = null; _detailPrice = null; _detailState = null;
            _detailBuyButton = null; _detailBuyNative = null; _detailBuyLabel = null;
        }

        private static void OnDetailBuyClick()
        {
            if (_detailDef == null) return;
            if (OwnedUpgrades.Contains(_detailDef.Key)) return;
            if (_spendInFlight) return;
            TryBuyUpgrade(_detailDef);
            RefreshUpgradeDetail();
        }

        private static void OpenUpgradeDetail(UpgradeDef def)
        {
            if (def == null || _uiRoot == null) return;
            CloseUpgradeDetail();
            try
            {
                _detailDef = def;
                bool zh = BtrSummonController.IsChineseLocale();
                float w = 780f, h = 460f;
                _detailRoot = NewRectObject("UpgradeDetailOverlay", _uiRoot.transform);
                var ort = _detailRoot.GetComponent<RectTransform>();
                ort.anchorMin = Vector2.zero; ort.anchorMax = Vector2.one; ort.offsetMin = Vector2.zero; ort.offsetMax = Vector2.zero;
                var dim = _detailRoot.AddComponent<Image>();
                dim.color = new Color(0f, 0f, 0f, 0.62f);
                dim.raycastTarget = true;
                var dimBtn = _detailRoot.AddComponent<Button>();
                dimBtn.targetGraphic = dim;
                dimBtn.transition = Selectable.Transition.None;
                try { dimBtn.onClick.AddListener((UnityAction)(Action)(() => CloseUpgradeDetail())); } catch { }

                var win = NewRectObject("Window", _detailRoot.transform);
                var wrt = win.GetComponent<RectTransform>();
                wrt.anchorMin = new Vector2(0.5f, 0.5f); wrt.anchorMax = new Vector2(0.5f, 0.5f); wrt.pivot = new Vector2(0.5f, 0.5f);
                wrt.anchoredPosition = new Vector2(0f, 34f); wrt.sizeDelta = new Vector2(w, h);
                var wbg = win.AddComponent<Image>();
                wbg.raycastTarget = true;
                ApplyNativeSprite(wbg, new Color(0.026f, 0.028f, 0.031f, 0.985f));
                var wbtn = win.AddComponent<Button>();
                wbtn.targetGraphic = wbg;
                wbtn.transition = Selectable.Transition.None;
                try { wbtn.onClick.RemoveAllListeners(); } catch { }

                AddDetailBar(win.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 0f), new Vector2(0f, 2f), new Color(1f, 1f, 1f, 0.16f));
                AddDetailBar(win.transform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 0f), new Vector2(0f, 1f), new Color(1f, 1f, 1f, 0.08f));

                var iconGo = NewRectObject("Icon", win.transform);
                var irt = iconGo.GetComponent<RectTransform>();
                irt.anchorMin = new Vector2(0f, 1f); irt.anchorMax = new Vector2(0f, 1f); irt.pivot = new Vector2(0f, 1f);
                irt.anchoredPosition = new Vector2(28f, -26f); irt.sizeDelta = new Vector2(72f, 72f);
                var iconImg = iconGo.AddComponent<Image>();
                iconImg.raycastTarget = false;
                iconImg.sprite = GetUpgradeIconSprite(def.Key);
                iconImg.color = new Color(0.86f, 0.86f, 0.82f, 1f);

                var title = CreateText(win.transform, zh ? def.NameZh : def.NameEn, 28, new Color(0.88f, 0.88f, 0.84f, 1f), TextAnchor.MiddleLeft);
                var trt = title.GetComponent<RectTransform>();
                trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(0f, 1f); trt.pivot = new Vector2(0f, 1f);
                trt.anchoredPosition = new Vector2(116f, -22f); trt.sizeDelta = new Vector2(400f, 36f);
                _detailState = CreateText(win.transform, "", 16, new Color(0.80f, 0.81f, 0.78f, 1f), TextAnchor.MiddleRight);
                var strt = _detailState.GetComponent<RectTransform>();
                strt.anchorMin = new Vector2(1f, 1f); strt.anchorMax = new Vector2(1f, 1f); strt.pivot = new Vector2(1f, 1f);
                strt.anchoredPosition = new Vector2(-28f, -30f); strt.sizeDelta = new Vector2(300f, 24f);

                AddDetailBar(win.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -112f), new Vector2(-56f, 1f), new Color(1f, 1f, 1f, 0.10f));

                var bLabel = CreateText(win.transform, zh ? "加成" : "BONUS", 14, new Color(0.50f, 0.51f, 0.49f, 1f), TextAnchor.MiddleLeft);
                var blrt = bLabel.GetComponent<RectTransform>();
                blrt.anchorMin = new Vector2(0f, 1f); blrt.anchorMax = new Vector2(0f, 1f); blrt.pivot = new Vector2(0f, 1f);
                blrt.anchoredPosition = new Vector2(28f, -126f); blrt.sizeDelta = new Vector2(300f, 20f);

                _detailBonus = CreateText(win.transform, UpgradeKeyText(zh ? def.BonusZh : def.BonusEn, zh), 21, new Color(0.86f, 0.90f, 0.78f, 1f), TextAnchor.UpperLeft);
                _detailBonus.enableWordWrapping = true;
                var brt = _detailBonus.GetComponent<RectTransform>();
                brt.anchorMin = new Vector2(0f, 1f); brt.anchorMax = new Vector2(0f, 1f); brt.pivot = new Vector2(0f, 1f);
                brt.anchoredPosition = new Vector2(28f, -152f); brt.sizeDelta = new Vector2(w - 56f, 34f);

                var dLabel = CreateText(win.transform, zh ? "介绍" : "DESCRIPTION", 14, new Color(0.50f, 0.51f, 0.49f, 1f), TextAnchor.MiddleLeft);
                var dlrt = dLabel.GetComponent<RectTransform>();
                dlrt.anchorMin = new Vector2(0f, 1f); dlrt.anchorMax = new Vector2(0f, 1f); dlrt.pivot = new Vector2(0f, 1f);
                dlrt.anchoredPosition = new Vector2(28f, -198f); dlrt.sizeDelta = new Vector2(300f, 20f);

                _detailDesc = CreateText(win.transform, UpgradeKeyText(zh ? def.DescZh : def.DescEn, zh), 17, new Color(0.72f, 0.73f, 0.70f, 1f), TextAnchor.UpperLeft);
                _detailDesc.enableWordWrapping = true;
                _detailDesc.lineSpacing = 4f;
                var drt = _detailDesc.GetComponent<RectTransform>();
                drt.anchorMin = new Vector2(0f, 1f); drt.anchorMax = new Vector2(0f, 1f); drt.pivot = new Vector2(0f, 1f);
                drt.anchoredPosition = new Vector2(28f, -224f); drt.sizeDelta = new Vector2(w - 56f, 96f);

                _detailPrice = CreateText(win.transform, "", 16, new Color(0.86f, 0.86f, 0.82f, 1f), TextAnchor.UpperLeft);
                _detailPrice.enableAutoSizing = true;
                _detailPrice.fontSizeMin = 10f;
                _detailPrice.fontSizeMax = 17f;
                _detailPrice.enableWordWrapping = true;
                var prt2 = _detailPrice.GetComponent<RectTransform>();
                prt2.anchorMin = new Vector2(0f, 0f); prt2.anchorMax = new Vector2(0f, 0f); prt2.pivot = new Vector2(0f, 0f);
                prt2.anchoredPosition = new Vector2(28f, 24f); prt2.sizeDelta = new Vector2(w - 28f - 190f - 12f - 170f - 28f - 16f, 52f);

                // Native (original) buttons + sounds: BUY and CLOSE.
                Image buyBg; TMP_Text buyLbl; DefaultUIButton buyNat;
                _detailBuyButton = CreateButton(win.transform, zh ? "购买" : "BUY",
                    new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(w - 28f - 190f - 12f - 170f, 22f), new Vector2(190f, 50f),
                    new Color(0.10f, 0.11f, 0.115f, 0.94f), () => OnDetailBuyClick(), out buyBg, out buyLbl, out buyNat);
                _detailBuyNative = buyNat;
                _detailBuyLabel = buyLbl;
                Image closeBg; TMP_Text closeLbl; DefaultUIButton closeNat;
                CreateButton(win.transform, zh ? "关闭" : "CLOSE",
                    new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(w - 28f - 170f, 22f), new Vector2(170f, 50f),
                    new Color(0.10f, 0.11f, 0.115f, 0.94f), () => CloseUpgradeDetail(), out closeBg, out closeLbl, out closeNat);

                RefreshUpgradeDetail();
            }
            catch (Exception e) { LogWarning("[Btr] garage detail open failed: " + e.Message); }
        }

        private static void RefreshUpgradeDetail()
        {
            if (_detailRoot == null || _detailDef == null) return;
            try
            {
                bool zh = BtrSummonController.IsChineseLocale();
                bool owned = OwnedUpgrades.Contains(_detailDef.Key);
                long money = _lastMoney;
                bool afford = !owned && money >= _detailDef.Cost;
                if (_detailBonus != null) _detailBonus.text = UpgradeKeyText(zh ? _detailDef.BonusZh : _detailDef.BonusEn, zh);
                if (_detailDesc != null) _detailDesc.text = UpgradeKeyText(zh ? _detailDef.DescZh : _detailDef.DescEn, zh);
                if (_detailPrice != null)
                    _detailPrice.text = (zh ? "价格  " : "PRICE  ") + FormatRub(_detailDef.Cost) +
                        "      " + (zh ? "持有  " : "ROUBLES  ") + (money >= 0 ? FormatRub(money) : "--");
                if (_detailState != null)
                {
                    if (owned) { _detailState.text = zh ? "已安装" : "INSTALLED"; _detailState.color = new Color(0.58f, 0.86f, 0.60f, 1f); }
                    else if (_spendInFlight) { _detailState.text = zh ? "购买中…" : "PROCESSING…"; _detailState.color = new Color(0.80f, 0.81f, 0.78f, 1f); }
                    else if (afford) { _detailState.text = zh ? "可购买" : "AVAILABLE"; _detailState.color = new Color(0.80f, 0.81f, 0.78f, 1f); }
                    else { _detailState.text = zh ? "卢布不足" : "NOT ENOUGH ROUBLES"; _detailState.color = new Color(0.60f, 0.58f, 0.54f, 1f); }
                }
                string buyLabel = owned ? (zh ? "已安装" : "INSTALLED") : (zh ? "购买" : "BUY");
                bool canClick = !owned && afford && !_spendInFlight;
                if (_detailBuyNative != null)
                {
                    try { _detailBuyNative.SetRawText(buyLabel, 22); _detailBuyNative.Interactable = canClick; } catch { }
                }
                else if (_detailBuyButton != null)
                {
                    try { _detailBuyButton.interactable = canClick; } catch { }
                    if (_detailBuyLabel != null) _detailBuyLabel.text = buyLabel;
                }
            }
            catch { }
        }

        private static void LogWarning(string msg)
        {
            try { if (BtrDrivablePlugin.Log != null) BtrDrivablePlugin.Log.LogWarning(msg); } catch { }
        }

        private static GameObject LoadNativePrefab(string relPath)
        {
            try
            {
                string full = System.IO.Path.Combine(Application.dataPath, "StreamingAssets", "Windows", relPath);
                if (!System.IO.File.Exists(full)) { LogWarning("[Btr] garage bundle missing: " + relPath); return null; }
                var bundle = AssetBundle.LoadFromFile(full);
                if (bundle == null) { LogWarning("[Btr] garage bundle load failed: " + relPath); return null; }
                NativeBundles.Add(bundle);
                GameObject best = null;
                float bestScore = 0f;
                var all = bundle.LoadAllAssets();
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        var o = all[i];
                        if (o == null) continue;
                        var go = o.TryCast<GameObject>();
                        if (go == null) continue;
                        var rs = go.GetComponentsInChildren<Renderer>(true);
                        if (rs == null || rs.Length == 0) continue;
                        Bounds b = rs[0].bounds;
                        for (int j = 1; j < rs.Length; j++) if (rs[j] != null) b.Encapsulate(rs[j].bounds);
                        float score = b.size.x * b.size.y * b.size.z;
                        if (best == null || score > bestScore) { best = go; bestScore = score; }
                    }
                }
                if (best == null) { LogWarning("[Btr] garage bundle has no renderable prefab: " + relPath); return null; }
                return best;
            }
            catch (Exception e) { LogWarning("[Btr] garage native prefab failed: " + relPath + " :: " + e.Message); return null; }
        }

        private static void EnsureNativeHideoutPrefabs()
        {
            if (_nativeTried) return;
            _nativeTried = true;
            const string b = "assets/content/location_objects/00_hideout/prefabs/customization/";
            _nativeFloorPrefab = LoadNativePrefab(b + "floors/floor_concrete.bundle");
            _nativeWallPrefab = null;
            _nativeCeilPrefab = null;
            try
            {
                if (BtrDrivablePlugin.Log != null)
                    BtrDrivablePlugin.Log.LogInfo($"[Btr] garage native hideout floor: loaded={(_nativeFloorPrefab != null)}");
            }
            catch { }
        }
        private static GameObject PlaceNativeTile(Transform root, GameObject prefab, string name, Vector3 center, Vector3 targetSize, Quaternion? rot = null)
        {
            if (prefab == null) return null;
            try
            {
                var inst = UnityEngine.Object.Instantiate(prefab);
                inst.name = name + "_src";
                foreach (var mb in inst.GetComponentsInChildren<MonoBehaviour>(true)) { if (mb != null) mb.enabled = false; }
                foreach (var col in inst.GetComponentsInChildren<Collider>(true)) { if (col != null) col.enabled = false; }
                foreach (var rb in inst.GetComponentsInChildren<Rigidbody>(true)) { if (rb != null) { rb.isKinematic = true; rb.useGravity = false; } }
                SetLayer(inst, GarageLayer);
                inst.transform.position = Vector3.zero;
                inst.transform.rotation = Quaternion.identity;

                bool hasBounds = false;
                Bounds bounds = new Bounds(Vector3.zero, Vector3.zero);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if (r == null) continue;
                    if (!hasBounds) { bounds = r.bounds; hasBounds = true; }
                    else bounds.Encapsulate(r.bounds);
                }
                if (!hasBounds) { UnityEngine.Object.Destroy(inst); return null; }

                Vector3 size = bounds.size;
                Vector3 scale = new Vector3(
                    targetSize.x / Mathf.Max(0.001f, size.x),
                    targetSize.y / Mathf.Max(0.001f, size.y),
                    targetSize.z / Mathf.Max(0.001f, size.z));

                var wrapper = new GameObject(name);
                wrapper.transform.SetParent(root, false);
                wrapper.transform.localPosition = center;
                wrapper.transform.localRotation = rot.HasValue ? rot.Value : Quaternion.identity;
                wrapper.layer = GarageLayer;
                inst.transform.SetParent(wrapper.transform, false);
                inst.transform.localScale = scale;
                inst.transform.localPosition = -Vector3.Scale(bounds.center, scale);
                inst.transform.localRotation = Quaternion.identity;
                return wrapper;
            }
            catch (Exception e) { LogWarning("[Btr] garage native tile failed: " + e.Message); return null; }
        }

        private static bool TryBuildNativeFloor(Transform root)
        {
            EnsureNativeHideoutPrefabs();
            if (_nativeFloorPrefab == null) return false;
            const int cols = 11;
            const int rows = 11;
            const float tile = 4.0f;
            float startX = -(cols - 1) * tile * 0.5f;
            float startZ = -(rows - 1) * tile * 0.5f;
            for (int ix = 0; ix < cols; ix++)
            {
                for (int iz = 0; iz < rows; iz++)
                {
                    var tileGo = PlaceNativeTile(root, _nativeFloorPrefab, $"Floor_{ix}_{iz}",
                        new Vector3(startX + ix * tile, -0.10f, startZ + iz * tile),
                        new Vector3(tile + 0.03f, 0.20f, tile + 0.03f));
                    if (tileGo != null) SetLayer(tileGo, BackgroundLayer);
                }
            }
            return true;
        }
        private static void UpdateOrbitCamera()
        {
            if (_previewCamera == null) return;
            float pitch = Mathf.Clamp(_orbitPitch, 2f, 34f);
            float dist = Mathf.Clamp(_orbitDist, 4.0f, 18.0f);
            Vector3 target = new Vector3(0f, _orbitTargetHeight, 0f);
            Vector3 offset = Quaternion.Euler(pitch, _orbitYaw, 0f) * new Vector3(0f, 0f, -dist);
            _previewCamera.transform.position = target + offset;
            _previewCamera.transform.rotation = Quaternion.LookRotation(target - _previewCamera.transform.position, Vector3.up);
            float aspect = (float)Screen.width / Mathf.Max(1, Screen.height);
            try { _previewCamera.aspect = aspect; } catch { }
            Vector3 camPos = _previewCamera.transform.position;
            FaceBackdropPanels(camPos);
            for (int i = 0; i < BokehQuads.Count; i++)
            {
                var q = BokehQuads[i];
                if (q == null) continue;
                Vector3 d = q.position - camPos;
                if (d.sqrMagnitude > 0.001f) q.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
            }
        }

        private static void FaceBackdropPanels(Vector3 camPos)
        {
            for (int i = 0; i < BackdropPanels.Count; i++)
            {
                var p = BackdropPanels[i];
                if (p == null) continue;
                Vector3 d = p.position - camPos;
                if (d.sqrMagnitude > 0.001f) p.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
            }
        }
        private static void ZoomBy(float delta)
        {
            _orbitDist = Mathf.Clamp(_orbitDist + delta, 4.0f, 18.0f);
            UpdateOrbitCamera();
        }
        private static void UpdateOrbitInput()
        {
            try
            {
                if (_uiRoot == null || _previewCamera == null) { _orbitDragging = false; return; }
                Vector3 mouse = Input.mousePosition;
                float ui = Screen.height / 1080f;
                bool inViewArea = mouse.y > 215f * ui && mouse.y < Screen.height - 90f * ui && mouse.x > 300f * ui;
                bool rightDown = Input.GetMouseButton(1);
                bool leftDown = Input.GetMouseButton(0) && inViewArea;
                if (Input.GetMouseButtonDown(1) || (Input.GetMouseButtonDown(0) && inViewArea)) _orbitDragging = true;
                if (_orbitDragging)
                {
                    if (!rightDown && !leftDown) _orbitDragging = false;
                    else
                    {
                        float mx = 0f, my = 0f;
                        try { mx = Input.GetAxis("Mouse X"); my = Input.GetAxis("Mouse Y"); } catch { }
                        if (Mathf.Abs(mx) > 0.0001f || Mathf.Abs(my) > 0.0001f)
                        {
                            _orbitYaw += mx * 4.0f;
                            _orbitPitch -= my * 3.0f;
                            _orbitPitch = Mathf.Clamp(_orbitPitch, 2f, 34f);
                            UpdateOrbitCamera();
                        }
                    }
                }
                float wheel = 0f;
                try { wheel = Input.GetAxis("Mouse ScrollWheel"); } catch { }
                if (Mathf.Abs(wheel) > 0.001f) ZoomBy(-wheel * 1.8f);
            }
            catch { }
        }
        private static Shader GetLitShader()
        {
            if (_litShader != null) return _litShader;
            try { _litShader = Shader.Find("Standard"); } catch { }
            if (_litShader == null) { try { _litShader = Shader.Find("Legacy Shaders/Diffuse"); } catch { } }
            if (_litShader == null) { try { _litShader = Shader.Find("Sprites/Default"); } catch { } }
            return _litShader;
        }

        private static Material MakeMat(Color c, float metallic = 0f, float smooth = 0.25f)
        {
            var sh = GetLitShader();
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var m = new Material(sh);
            try { if (m.HasProperty("_Color")) m.color = c; } catch { }
            try { if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c); } catch { }
            try { if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic); } catch { }
            try { if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth); } catch { }
            return m;
        }

        private static void SetLayer(GameObject go, int layer)
        {
            if (go == null) return;
            try
            {
                foreach (var t in go.GetComponentsInChildren<Transform>(true)) if (t != null) t.gameObject.layer = layer;
            }
            catch { }
        }

        private static GameObject AddBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            try { var col = go.GetComponent<Collider>(); if (col != null) UnityEngine.Object.Destroy(col); } catch { }
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot.HasValue ? rot.Value : Quaternion.identity;
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            if (r != null) { r.material = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; }
            go.layer = GarageLayer;
            return go;
        }

        private static void AddLight(Transform parent, string name, Vector3 pos, float intensity, float range, Color color, LightType type, float spotAngle = 70f, Vector3? euler = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = euler.HasValue ? Quaternion.Euler(euler.Value) : Quaternion.identity;
            var l = go.AddComponent<Light>();
            l.type = type;
            l.intensity = intensity;
            l.range = range;
            l.color = color;
            l.shadows = LightShadows.None;
            if (type == LightType.Spot) l.spotAngle = spotAngle;
            l.enabled = true;
            go.layer = GarageLayer;
        }

        private static Material MakeUnlitMat(Color c)
        {
            Shader sh = null;
            try { sh = Shader.Find("Sprites/Default"); } catch { }
            if (sh == null) { try { sh = Shader.Find("Unlit/Color"); } catch { } }
            if (sh == null) sh = GetLitShader();
            var m = new Material(sh);
            try { if (m.HasProperty("_Color")) m.SetColor("_Color", c); } catch { }
            try { m.color = c; } catch { }
            return m;
        }

        private static void AddFakeBlob(Transform parent, string name, Vector3 pos, Vector3 scale, Color color, PrimitiveType prim = PrimitiveType.Sphere)
        {
            try
            {
                var go = GameObject.CreatePrimitive(prim);
                go.name = name;
                var col = go.GetComponent<Collider>();
                if (col != null) UnityEngine.Object.Destroy(col);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = pos;
                go.transform.localScale = scale;
                var r = go.GetComponent<MeshRenderer>();
                if (r != null)
                {
                    r.material = MakeUnlitMat(color);
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                go.layer = BackgroundLayer;
            }
            catch { }
        }

        private static void BuildFakeBlurredLights(Transform parent)
        {
            Color warm = new Color(1f, 0.62f, 0.30f, 1f);
            Color cool = new Color(0.38f, 0.62f, 1f, 1f);
            Color white = new Color(1f, 0.9f, 0.78f, 1f);
            Color dim = new Color(0.75f, 0.34f, 0.18f, 1f);
            for (int i = 0; i < 26; i++)
            {
                float ang = (i * 13.8f + 7f) * Mathf.Deg2Rad;
                float radius = 15f + (i % 5) * 2.6f;
                float y = 1.6f + ((i * 7) % 9) * 0.72f;
                float size = 1.1f + (i % 4) * 0.75f;
                Color c = (i % 5 == 0) ? cool : ((i % 4 == 0) ? white : ((i % 7 == 0) ? dim : warm));
                AddFakeBlob(parent, "FakeLight_" + i, new Vector3(Mathf.Cos(ang) * radius, y, Mathf.Sin(ang) * radius), new Vector3(size, size, size), c);
            }
            // Wide soft overhead strips far in the background.
            AddFakeBlob(parent, "FakeStrip_0", new Vector3(-7f, 10.5f, 17f), new Vector3(14f, 0.9f, 0.9f), new Color(1f, 0.88f, 0.68f, 1f), PrimitiveType.Cube);
            AddFakeBlob(parent, "FakeStrip_1", new Vector3(8f, 11.5f, -16f), new Vector3(16f, 0.8f, 0.8f), new Color(0.68f, 0.82f, 1f, 1f), PrimitiveType.Cube);
            AddFakeBlob(parent, "FakeStrip_2", new Vector3(-18f, 8.5f, -2f), new Vector3(0.9f, 7f, 0.9f), new Color(1f, 0.55f, 0.35f, 1f), PrimitiveType.Cube);
        }

        private static Material LoadNativeMaterialFromBundle(string relPath, string nameHint)
        {
            try
            {
                string full = System.IO.Path.Combine(Application.dataPath, "StreamingAssets", "Windows", relPath);
                if (!System.IO.File.Exists(full)) { LogWarning("[Btr] garage native bundle missing: " + relPath); return null; }
                var bundle = AssetBundle.LoadFromFile(full);
                if (bundle == null) { LogWarning("[Btr] garage native bundle failed: " + relPath); return null; }
                NativeBundles.Add(bundle);
                Material best = null;
                string bestName = "";
                var all = bundle.LoadAllAssets();
                if (all != null)
                {
                    for (int i = 0; i < all.Length; i++)
                    {
                        var o = all[i];
                        if (o == null) continue;
                        var mat = o.TryCast<Material>();
                        if (mat == null) continue;
                        string nm = mat.name ?? string.Empty;
                        bool hint = !string.IsNullOrEmpty(nameHint) && nm.IndexOf(nameHint, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (hint) { best = mat; bestName = nm; break; }
                        if (best == null) { best = mat; bestName = nm; }
                    }
                }
                if (best == null) { LogWarning("[Btr] garage native material not found: " + relPath); return null; }
                var clone = new Material(best);
                try
                {
                    if (BtrDrivablePlugin.Log != null)
                        BtrDrivablePlugin.Log.LogInfo($"[Btr] garage native material: {bestName} shader={(clone.shader != null ? clone.shader.name : "null")} tex={(clone.mainTexture != null ? clone.mainTexture.name : "null")}");
                }
                catch { }
                return clone;
            }
            catch (Exception e) { LogWarning("[Btr] garage native material failed: " + relPath + " :: " + e.Message); return null; }
        }

        private static Texture GetNativeGlowTexture()
        {
            if (_nativeGlowTried) return _nativeGlowTexture;
            _nativeGlowTried = true;
            try
            {
                var mat = LoadNativeMaterialFromBundle("assets/systems/effects/muzzleflash/muzzleflash.bundle", "MuzzleFlash");
                if (mat != null)
                {
                    var tex = mat.mainTexture;
                    if (tex != null)
                    {
                        _nativeGlowTexture = tex;
                        try
                        {
                            if (BtrDrivablePlugin.Log != null)
                                BtrDrivablePlugin.Log.LogInfo($"[Btr] garage native glow texture: {tex.name}");
                        }
                        catch { }
                        return _nativeGlowTexture;
                    }
                }
            }
            catch { }
            LogWarning("[Btr] garage native glow texture unavailable");
            return null;
        }

        private static Material GetNativeFloorMaterial()
        {
            if (_nativeFloorTried) return _nativeFloorMaterial;
            _nativeFloorTried = true;
            _nativeFloorMaterial = LoadNativeMaterialFromBundle("assets/content/location_objects/00_hideout/prefabs/customization/floors/floor_concrete.bundle", "concrete");
            return _nativeFloorMaterial;
        }
        private static Texture2D GetConcreteTexture()
        {
            if (_concreteTex != null) return _concreteTex;
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, false);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            tex.name = "BtrGarageConcrete";
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    float n1 = Mathf.PerlinNoise(u * 5.0f + 11.3f, v * 5.0f + 7.7f);
                    float n2 = Mathf.PerlinNoise(u * 17.0f + 3.1f, v * 17.0f + 19.2f);
                    float n3 = Mathf.PerlinNoise(u * 43.0f + 29.7f, v * 43.0f + 5.4f);
                    float g = 0.34f + n1 * 0.18f + (n2 - 0.5f) * 0.10f + (n3 - 0.5f) * 0.05f;
                    g = Mathf.Clamp(g, 0.18f, 0.62f);
                    px[y * size + x] = new Color(g, g, g * 1.02f, 1f);
                }
            }
            tex.SetPixels(px);
            tex.Apply(true, false);
            _concreteTex = tex;
            return tex;
        }

        private static Texture2D GetVignetteTexture()
        {
            if (_vignetteTex != null) return _vignetteTex;
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.name = "BtrGarageVignette";
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx * 0.82f + dy * dy);
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.42f, 1.08f, r));
                    px[y * size + x] = new Color(0.005f, 0.007f, 0.01f, a * 0.88f);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, false);
            _vignetteTex = tex;
            return tex;
        }

        private static Texture2D GetBokehTexture()
        {
            if (_bokehTex != null) return _bokehTex;
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.name = "BtrGarageBokeh";
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f;
                    float dy = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    a = a * a * (3f - 2f * a);
                    a *= 0.80f;
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, false);
            _bokehTex = tex;
            return tex;
        }

        private static Material GetNativeWallMaterial()
        {
            if (_nativeWallTried) return _nativeWallMaterial;
            _nativeWallTried = true;
            _nativeWallMaterial = LoadNativeMaterialFromBundle("assets/content/location_objects/00_hideout/prefabs/customization/walls/wall_concrete.bundle", "concrete");
            return _nativeWallMaterial;
        }

        private static Material GetNativeCeilMaterial()
        {
            if (_nativeCeilTried) return _nativeCeilMaterial;
            _nativeCeilTried = true;
            _nativeCeilMaterial = LoadNativeMaterialFromBundle("assets/content/location_objects/00_hideout/prefabs/customization/ceilings/ceiling_concrete.bundle", "concrete");
            return _nativeCeilMaterial;
        }

        private static RenderTexture MakeBlurredNativeTexture(Texture src, int w, int h)
        {
            if (src == null) return null;
            try
            {
                var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
                rt.name = "BtrGarageBackdropBlur_" + src.name;
                rt.filterMode = FilterMode.Bilinear;
                rt.wrapMode = TextureWrapMode.Repeat;
                try { rt.Create(); } catch { }
                try { Graphics.Blit(src, rt); } catch { }
                BackdropRTs.Add(rt);
                return rt;
            }
            catch { return null; }
        }

        private static void BuildBlurredBackdropPanels(Transform parent)
        {
            BackdropPanels.Clear();
            var textures = new List<Texture>();
            try
            {
                var fm = GetNativeFloorMaterial();
                if (fm != null && fm.mainTexture != null) textures.Add(fm.mainTexture);
            }
            catch { }
            try
            {
                var wm = GetNativeWallMaterial();
                if (wm != null && wm.mainTexture != null) textures.Add(wm.mainTexture);
            }
            catch { }
            try
            {
                var cm = GetNativeCeilMaterial();
                if (cm != null && cm.mainTexture != null) textures.Add(cm.mainTexture);
            }
            catch { }
            var blurred = new List<Texture>();
            for (int i = 0; i < textures.Count; i++)
            {
                var rt = MakeBlurredNativeTexture(textures[i], 96, 96);
                if (rt != null) blurred.Add(rt);
            }
            if (blurred.Count == 0) { LogWarning("[Btr] garage blurred backdrop textures unavailable"); return; }
            Color[] tints =
            {
                new Color(0.19f, 0.21f, 0.25f, 0.52f),
                new Color(0.24f, 0.20f, 0.16f, 0.46f),
                new Color(0.15f, 0.18f, 0.23f, 0.55f),
                new Color(0.21f, 0.19f, 0.18f, 0.44f)
            };
            float[] heights = { 5.5f, 7.6f, 6.2f, 8.4f, 5.2f, 7.2f, 6.6f, 8.0f };
            for (int i = 0; i < 8; i++)
            {
                try
                {
                    float ang = (i * 45f + 18f) * Mathf.Deg2Rad;
                    float radius = 30f + (i % 3) * 3.2f;
                    var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    q.name = "BlurredScenePanel_" + i;
                    var col = q.GetComponent<Collider>();
                    if (col != null) UnityEngine.Object.Destroy(col);
                    q.transform.SetParent(parent, false);
                    q.transform.localPosition = new Vector3(Mathf.Cos(ang) * radius, heights[i % heights.Length], Mathf.Sin(ang) * radius);
                    q.transform.localScale = new Vector3(30f + (i % 2) * 6f, 17f + (i % 3) * 2f, 1f);
                    q.layer = GarageLayer;
                    var tex = blurred[i % blurred.Count];
                    var m = MakeUnlitMat(tints[i % tints.Length]);
                    try { if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex); } catch { }
                    try { m.mainTexture = tex; } catch { }
                    try { m.mainTextureScale = new Vector2(1.4f, 1.2f); } catch { }
                    var r = q.GetComponent<MeshRenderer>();
                    if (r != null)
                    {
                        r.material = m;
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        r.receiveShadows = false;
                    }
                    BackdropPanels.Add(q.transform);
                }
                catch { }
            }
            try
            {
                if (BtrDrivablePlugin.Log != null)
                    BtrDrivablePlugin.Log.LogInfo($"[Btr] garage blurred native backdrop panels={BackdropPanels.Count} textures={blurred.Count}");
            }
            catch { }
        }
        private static void AddBokehLight(Transform parent, string name, Vector3 pos, float size, Color color)
        {
            try
            {
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = name;
                var c = q.GetComponent<Collider>();
                if (c != null) UnityEngine.Object.Destroy(c);
                q.transform.SetParent(parent, false);
                q.transform.localPosition = pos;
                q.transform.localScale = new Vector3(size, size, 1f);
                q.layer = GarageLayer;
                var r = q.GetComponent<MeshRenderer>();
                if (r != null)
                {
                    var glowTex = GetNativeGlowTexture();
                    if (glowTex == null) { UnityEngine.Object.Destroy(q); return; }
                    var m = MakeUnlitMat(color);
                    try { if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", glowTex); } catch { }
                    try { m.mainTexture = glowTex; } catch { }
                    r.material = m;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                BokehQuads.Add(q.transform);
            }
            catch { }
        }

        private static void BuildDarkBokehLights(Transform parent)
        {
            BokehQuads.Clear();
            Color warm = new Color(1f, 0.55f, 0.26f, 0.75f);
            Color cool = new Color(0.32f, 0.55f, 1f, 0.62f);
            Color white = new Color(1f, 0.84f, 0.62f, 0.55f);
            Color deep = new Color(0.72f, 0.26f, 0.12f, 0.62f);
            for (int i = 0; i < 30; i++)
            {
                float ang = (i * 12.3f + 4f) * Mathf.Deg2Rad;
                float radius = 22f + (i % 6) * 4.2f;
                float y = 1.0f + ((i * 5) % 10) * 0.85f;
                float size = 1.1f + (i % 4) * 0.9f;
                Color c = (i % 5 == 0) ? cool : ((i % 4 == 0) ? white : ((i % 7 == 0) ? deep : warm));
                AddBokehLight(parent, "Bokeh_" + i, new Vector3(Mathf.Cos(ang) * radius, y, Mathf.Sin(ang) * radius), size, c);
            }
        }
        private static void BuildPreviewScene()
        {
            try
            {
                _previousActiveScene = SceneManager.GetActiveScene();
                _garageScene = SceneManager.CreateScene("BtrGarageLocation");
            }
            catch { _garageScene = default; }
            _sceneRoot = new GameObject("BtrGarageSceneRoot");
            if (_garageScene.IsValid()) { try { SceneManager.MoveGameObjectToScene(_sceneRoot, _garageScene); } catch { } }
            var root = _sceneRoot.transform;

            // Large dark concrete floor rendered in true 3D perspective by the main fullscreen camera.
            try
            {
                var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
                floor.name = "GarageConcreteFloor";
                var fc = floor.GetComponent<Collider>();
                if (fc != null) UnityEngine.Object.Destroy(fc);
                floor.transform.SetParent(root, false);
                floor.transform.localPosition = new Vector3(0f, 0f, 0f);
                floor.transform.localScale = new Vector3(10f, 1f, 10f); // 100m x 100m
                floor.layer = GarageLayer;
                Material fm = GetNativeFloorMaterial();
                if (fm != null) fm = new Material(fm);
                if (fm != null)
                {
                    try { fm.mainTextureScale = new Vector2(18f, 18f); } catch { }
                    try { fm.color = new Color(0.68f, 0.69f, 0.72f, 1f); } catch { }
                }
                else
                {
                    fm = MakeMat(new Color(0.16f, 0.17f, 0.19f), 0.02f, 0.16f);
                    LogWarning("[Btr] garage native concrete material unavailable; using plain dark material");
                }
                var fr = floor.GetComponent<MeshRenderer>();
                if (fr != null)
                {
                    fr.material = fm;
                    fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    fr.receiveShadows = false;
                }
            }
            catch (Exception e) { LogWarning("[Btr] garage floor failed: " + e.Message); }

            BuildDarkBokehLights(root);
            // The blurred backdrop panels were removed: they read as large light rectangles behind the vehicle.

            // Studio light box: three wide spotlights in a row light the hull as one long rectangle.
            Color boxCol = new Color(1f, 0.97f, 0.92f, 1f);
            AddLight(root, "BoxLightFront", new Vector3(0f, 7.2f, -2.7f), 3.1f, 17f, boxCol, LightType.Spot, 82f, new Vector3(90f, 0f, 0f));
            AddLight(root, "BoxLightMid", new Vector3(0f, 7.4f, 0.2f), 3.1f, 17f, boxCol, LightType.Spot, 82f, new Vector3(90f, 0f, 0f));
            AddLight(root, "BoxLightRear", new Vector3(0f, 7.2f, 3.1f), 3.1f, 17f, boxCol, LightType.Spot, 82f, new Vector3(90f, 0f, 0f));
            AddLight(root, "SideFill", new Vector3(6.5f, 3.2f, -3.0f), 0.9f, 12f, new Color(0.86f, 0.90f, 1f), LightType.Point);
            AddLight(root, "SideFill2", new Vector3(-6.5f, 3.2f, 3.0f), 0.9f, 12f, new Color(0.86f, 0.90f, 1f), LightType.Point);
            AddLight(root, "UnderFill", new Vector3(0f, 1.6f, 0f), 0.55f, 8f, new Color(0.90f, 0.88f, 0.84f), LightType.Point);

            _previewRT = null;
            var camGo = new GameObject("BtrGarageFullscreenCamera");
            camGo.transform.SetParent(root, false);
            camGo.layer = GarageLayer;
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.006f, 0.008f, 0.012f, 1f);
            cam.fieldOfView = 40f;
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 140f;
            cam.cullingMask = 1 << GarageLayer;
            cam.depth = 1000f;
            cam.targetTexture = null;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            cam.enabled = true;
            _previewCamera = cam;
            _bgCamera = null; _bgRT = null; _bgQuad = null; _bgQuadMat = null;

            _orbitYaw = -34f; _orbitPitch = 16f; _orbitDist = 11.6f; _orbitDragging = false;
            UpdateOrbitCamera();
            GenerateThumbnails();
            if (_previewImage != null) { _previewImage.texture = null; _previewImage = null; }
            if (_garageScene.IsValid())
            {
                try { SceneManager.SetActiveScene(_garageScene); } catch { }
            }
        }

        private static void SelectVariant(int index)
        {
            try
            {
                if (index < 0 || index >= Variants.Count) return;
                bool changed = !ReferenceEquals(_selected, Variants[index]);
                _selected = Variants[index];
                _savedSkin = _selected.RawName;
                SavePrefs();
                if (changed && BtrDrivablePlugin.Log != null)
                    BtrDrivablePlugin.Log.LogInfo("[Btr] garage skin selected (applies next spawn): " + _selected.RawName);
                RefreshPreview();
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("garage-select", e); }
        }

        private static void UpdateButtonColors()
        {
            for (int i = 0; i < VariantButtons.Count; i++)
            {
                var vb = VariantButtons[i];
                if (vb == null) continue;
                bool sel = _selected != null && ReferenceEquals(vb.Variant, _selected);
                if (vb.Image != null)
                    vb.Image.color = _tabSpriteNormal != null
                        ? (sel ? Color.white : new Color(0.72f, 0.72f, 0.72f, 1f))
                        : (sel ? new Color(0.82f, 0.82f, 0.78f, 1f) : new Color(0.075f, 0.08f, 0.085f, 0.86f));
                if (vb.Text != null)
                {
                    vb.Text.text = vb.RawLabel;
                    vb.Text.color = sel ? new Color(1f, 0.97f, 0.88f, 1f) : new Color(0.70f, 0.71f, 0.68f, 1f);
                }
            }
            if (_selectedLabel != null)
                _selectedLabel.text = _selected != null ? (BtrSummonController.IsChineseLocale() ? "当前外观: " : "CURRENT: ") + _selected.Name : (BtrSummonController.IsChineseLocale() ? "当前外观: -" : "CURRENT: -");
        }

        private static void RefreshPreview()
        {
            try
            {
                UpdateButtonColors();
                if (_sceneRoot == null) return;
                if (_previewModel != null) { _previewModel.SetActive(false); UnityEngine.Object.Destroy(_previewModel); _previewModel = null; }
                if (_selected == null || _selected.Prefab == null) return;
                var go = UnityEngine.Object.Instantiate(_selected.Prefab);
                go.name = "BtrGaragePreview";
                go.transform.SetParent(_sceneRoot.transform, false);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                PreparePreviewModel(go, out Bounds bounds, out float targetHeight);
                _previewModel = go;
                _orbitTargetHeight = targetHeight;
                UpdateOrbitCamera();
            }
            catch (Exception e) { BtrDrivablePlugin.LogOnce("garage-preview", e); }
        }

        private static void PreparePreviewModel(GameObject go, out Bounds bounds, out float targetHeight)
        {
            bounds = new Bounds(Vector3.zero, Vector3.zero);
            targetHeight = 1.5f;
            if (go == null) return;
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) { if (mb != null) mb.enabled = false; }
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) { if (c != null) c.enabled = false; }
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) { if (rb != null) { rb.isKinematic = true; rb.useGravity = false; } }
            // Particle systems / trails / lights are not MonoBehaviours: they would keep rendering
            // (exhaust puffs, muzzle effects...) and read as black blocks on the light backdrop.
            try
            {
                foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (ps == null) continue;
                    try { ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); } catch { }
                    ps.gameObject.SetActive(false);
                }
            }
            catch { }
            try { foreach (var tr in go.GetComponentsInChildren<TrailRenderer>(true)) { if (tr != null) tr.enabled = false; } } catch { }
            try { foreach (var lr in go.GetComponentsInChildren<LineRenderer>(true)) { if (lr != null) lr.enabled = false; } } catch { }
            try { foreach (var lt in go.GetComponentsInChildren<Light>(true)) { if (lt != null) lt.enabled = false; } } catch { }
            SetLayer(go, GarageLayer);

            bool hasBounds = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || !r.enabled) continue;
                if (!hasBounds) { bounds = r.bounds; hasBounds = true; }
                else bounds.Encapsulate(r.bounds);
            }
            float bottomY = hasBounds ? bounds.min.y : 0f;
            try
            {
                float wheelBottom = float.MaxValue;
                bool hasWheel = false;
                var wheels = go.GetComponentsInChildren<VehicleWheelsBase>(true);
                if (wheels != null)
                {
                    for (int wi = 0; wi < wheels.Length; wi++)
                    {
                        var w = wheels[wi];
                        if (w == null) continue;
                        var wrs = w.GetComponentsInChildren<Renderer>(true);
                        for (int ri = 0; ri < wrs.Length; ri++)
                        {
                            var r = wrs[ri];
                            if (r == null) continue;
                            float y = r.bounds.min.y;
                            if (y < wheelBottom) wheelBottom = y;
                            hasWheel = true;
                        }
                    }
                }
                if (hasWheel && wheelBottom < float.MaxValue) bottomY = wheelBottom;
            }
            catch { }
            Vector3 shift = new Vector3(-bounds.center.x, 0.01f - bottomY, -bounds.center.z);
            go.transform.position += shift;
            targetHeight = hasBounds ? Mathf.Clamp(bounds.size.y * 0.45f, 1.15f, 2.0f) : 1.5f;
        }

        private static void GenerateThumbnails()
        {
            if (_sceneRoot == null || _previewCamera == null || Variants.Count == 0) return;
            bool any = false;
            for (int i = 0; i < Variants.Count; i++)
                if (Variants[i] != null && Variants[i].Thumb == null && Variants[i].Prefab != null) { any = true; break; }
            if (!any) return;

            const int W = 256, H = 160;
            RenderTexture rt = null;
            Transform floorTr = null;
            bool floorWasActive = true;
            var hiddenQuads = new List<KeyValuePair<Transform, bool>>();
            var savedSelected = _selected;
            float savedYaw = _orbitYaw, savedPitch = _orbitPitch, savedDist = _orbitDist, savedTarget = _orbitTargetHeight;
            Color savedBg = Color.black;
            float savedAspect = 1f;
            float savedFov = 40f;
            bool cameraDirty = false;
            int made = 0;
            try
            {
                // Hide floor + bokeh so the thumbnail is the vehicle on a plain grey backdrop.
                try { floorTr = _sceneRoot.transform.Find("GarageConcreteFloor"); } catch { }
                if (floorTr != null) { floorWasActive = floorTr.gameObject.activeSelf; floorTr.gameObject.SetActive(false); }
                for (int i = 0; i < BokehQuads.Count; i++)
                {
                    var q = BokehQuads[i];
                    if (q == null) continue;
                    hiddenQuads.Add(new KeyValuePair<Transform, bool>(q, q.gameObject.activeSelf));
                    q.gameObject.SetActive(false);
                }
                for (int i = 0; i < BackdropPanels.Count; i++)
                {
                    var q = BackdropPanels[i];
                    if (q == null) continue;
                    hiddenQuads.Add(new KeyValuePair<Transform, bool>(q, q.gameObject.activeSelf));
                    q.gameObject.SetActive(false);
                }

                rt = new RenderTexture(W, H, 16, RenderTextureFormat.ARGB32);
                rt.name = "BtrGarageThumbRT";
                rt.antiAliasing = 1;
                rt.filterMode = FilterMode.Bilinear;
                rt.wrapMode = TextureWrapMode.Clamp;
                try { rt.Create(); } catch { }

                savedBg = _previewCamera.backgroundColor;
                savedAspect = _previewCamera.aspect;
                savedFov = _previewCamera.fieldOfView;
                _previewCamera.backgroundColor = new Color(0.46f, 0.46f, 0.46f, 1f);
                _previewCamera.fieldOfView = 26f;
                _previewCamera.targetTexture = rt;
                cameraDirty = true;

                for (int i = 0; i < Variants.Count; i++)
                {
                    var v = Variants[i];
                    if (v == null || v.Thumb != null || v.Prefab == null) continue;
                    try
                    {
                        // Reuse the exact preview pipeline (RefreshPreview) so the thumbnail shows the painted skin.
                        _selected = v;
                        RefreshPreview();
                        _orbitYaw = -34f; _orbitPitch = 16f;
                        _orbitDist = Mathf.Max(4.2f, _orbitTargetHeight * 4.4f);
                        UpdateOrbitCamera();
                        _previewCamera.aspect = (float)W / H;
                        _previewCamera.Render();

                        var prevActive = RenderTexture.active;
                        RenderTexture.active = rt;
                        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, false);
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
                        tex.Apply(false, false);
                        RenderTexture.active = prevActive;
                        tex.wrapMode = TextureWrapMode.Clamp;
                        tex.filterMode = FilterMode.Bilinear;
                        tex.name = "BtrGarageThumb_" + v.RawName;
                        v.Thumb = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f);
                        made++;
                    }
                    catch (Exception e) { LogWarning("[Btr] garage thumb failed: " + (v != null ? v.RawName : "?") + " :: " + e.Message); }
                }
            }
            catch (Exception e) { LogWarning("[Btr] garage thumbnails failed: " + e.Message); }
            finally
            {
                try
                {
                    if (cameraDirty && _previewCamera != null)
                    {
                        _previewCamera.targetTexture = null;
                        _previewCamera.backgroundColor = savedBg;
                        _previewCamera.fieldOfView = savedFov;
                        _previewCamera.aspect = savedAspect;
                    }
                }
                catch { }
                try
                {
                    _selected = savedSelected;
                    _orbitYaw = savedYaw; _orbitPitch = savedPitch; _orbitDist = savedDist; _orbitTargetHeight = savedTarget;
                    if (_sceneRoot != null) RefreshPreview();
                }
                catch { }
                try { if (floorTr != null) floorTr.gameObject.SetActive(floorWasActive); } catch { }
                for (int i = 0; i < hiddenQuads.Count; i++)
                {
                    try { if (hiddenQuads[i].Key != null) hiddenQuads[i].Key.gameObject.SetActive(hiddenQuads[i].Value); } catch { }
                }
                if (rt != null) { try { rt.Release(); } catch { } UnityEngine.Object.Destroy(rt); }
                try
                {
                    if (BtrDrivablePlugin.Log != null)
                        BtrDrivablePlugin.Log.LogInfo($"[Btr] garage thumbnails generated={made} total={Variants.Count}");
                }
                catch { }
            }
        }

        private static Sprite GetUpgradeIconSprite(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            Sprite sp;
            if (UpgradeIcons.TryGetValue(key, out sp)) return sp;
            try
            {
                const int S = 48;
                var p = new IconPainter(S);
                Color amber = new Color(1f, 1f, 1f, 1f);
                Color dim = new Color(0.70f, 0.70f, 0.70f, 1f);
                Color cut = new Color(0f, 0f, 0f, 0f);
                switch (key)
                {
                    case BtrUpgrades.Engine:
                        p.Gear(24f, 24f, 17.5f, 12.5f, 6.5f, 8, 21f, amber);
                        break;
                    case BtrUpgrades.Transmission:
                        p.Rect(12, 10, 17, 38, amber);
                        p.Rect(31, 10, 36, 38, amber);
                        p.Rect(12, 21, 36, 27, amber);
                        p.Rect(21, 10, 27, 21, dim);
                        break;
                    case BtrUpgrades.Armor:
                        p.Shield(24f, 6f, 17f, 15f, 20f, amber);
                        p.Shield(24f, 13f, 10.5f, 9f, 11f, new Color(0.10f, 0.12f, 0.10f, 1f));
                        break;
                    case BtrUpgrades.FuelTank:
                        p.Rect(10, 16, 38, 41, amber);
                        p.Rect(14, 9, 24, 16, amber);
                        p.Rect(32, 11, 38, 17, amber);
                        p.Line(17f, 21f, 31f, 36f, 2.6f, new Color(0.10f, 0.10f, 0.08f, 1f));
                        p.Line(31f, 21f, 17f, 36f, 2.6f, new Color(0.10f, 0.10f, 0.08f, 1f));
                        break;
                    case BtrUpgrades.Repair:
                        p.Rect(19, 8, 29, 40, amber);
                        p.Rect(8, 19, 40, 29, amber);
                        p.Rect(22.5f, 13, 25.5f, 35, new Color(0.10f, 0.10f, 0.08f, 1f));
                        p.Rect(13, 22.5f, 35, 25.5f, new Color(0.10f, 0.10f, 0.08f, 1f));
                        break;
                    case BtrUpgrades.Traverse:
                        p.Arc(24f, 24f, 13.5f, 3.8f, 24f, 336f, amber);
                        p.Tri(33f, 18f, 42f, 24f, 33f, 30f, amber);
                        break;
                    case BtrUpgrades.Elevation:
                        p.Tri(24f, 7f, 41f, 30f, 7f, 30f, amber);
                        p.Tri(24f, 16f, 33f, 30f, 15f, 30f, cut);
                        p.Rect(8, 34, 40, 39, dim);
                        break;
                    case BtrUpgrades.Rangefinder:
                        p.Ring(24f, 24f, 14f, 11.2f, amber);
                        p.Rect(22.8f, 24, 25.2f, 38, amber);
                        p.Rect(10, 22.8f, 19, 25.2f, amber);
                        p.Rect(29, 22.8f, 38, 25.2f, amber);
                        p.Disc(24f, 24f, 2.6f, amber);
                        break;
                    case BtrUpgrades.NightVision:
                        p.Disc(15f, 27f, 9.5f, amber);
                        p.Disc(33f, 27f, 9.5f, amber);
                        p.Rect(18, 22, 30, 27, amber);
                        p.Rect(20, 12, 28, 18, amber);
                        p.Disc(15f, 27f, 5.5f, new Color(0.08f, 0.09f, 0.10f, 1f));
                        p.Disc(33f, 27f, 5.5f, new Color(0.08f, 0.09f, 0.10f, 1f));
                        break;
                    case BtrUpgrades.TerrainMap:
                        p.Rect(7, 13, 17, 36, amber);
                        p.Rect(18, 10, 30, 38, amber);
                        p.Rect(31, 13, 41, 36, dim);
                        p.Disc(24f, 20f, 4.2f, new Color(0.10f, 0.10f, 0.08f, 1f));
                        p.Tri(20.5f, 22f, 27.5f, 22f, 24f, 29.5f, new Color(0.10f, 0.10f, 0.08f, 1f));
                        break;
                    case BtrUpgrades.Thermal:
                        p.Rect(8, 10, 40, 13, amber);
                        p.Rect(8, 35, 40, 38, amber);
                        p.Rect(8, 10, 11, 38, amber);
                        p.Rect(37, 10, 40, 38, amber);
                        p.Ring(26f, 24f, 10f, 8f, dim);
                        p.Disc(26f, 24f, 5.4f, amber);
                        p.Disc(26f, 24f, 2.4f, new Color(1f, 0.95f, 0.75f, 1f));
                        break;
                    default:
                        p.Disc(24f, 24f, 12f, amber);
                        break;
                }
                sp = p.ToSprite("BtrUpgradeIcon_" + key);
                if (sp != null) UpgradeIcons[key] = sp;
                return sp;
            }
            catch (Exception e)
            {
                LogWarning("[Btr] garage icon failed: " + key + " :: " + e.Message);
                return null;
            }
        }

        private sealed class IconPainter
        {
            private readonly int _s;
            private readonly Color[] _px;
            private readonly int _n;

            public IconPainter(int size)
            {
                _s = size;
                _n = size * size;
                _px = new Color[_n];
                for (int i = 0; i < _n; i++) _px[i] = new Color(0f, 0f, 0f, 0f);
            }

            private void Set(int x, int yTop, Color c)
            {
                if (x < 0 || yTop < 0 || x >= _s || yTop >= _s) return;
                _px[(_s - 1 - yTop) * _s + x] = c;
            }

            public void Rect(float x0, float y0, float x1, float y1, Color c)
            {
                int ix0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, x1)));
                int ix1 = Mathf.Min(_s - 1, Mathf.CeilToInt(Mathf.Max(x0, x1)) - 1);
                int iy0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, y1)));
                int iy1 = Mathf.Min(_s - 1, Mathf.CeilToInt(Mathf.Max(y0, y1)) - 1);
                for (int y = iy0; y <= iy1; y++)
                    for (int x = ix0; x <= ix1; x++) Set(x, y, c);
            }

            public void Disc(float cx, float cy, float r, Color c)
            {
                float r2 = r * r;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - r)), x1 = Mathf.Min(_s - 1, Mathf.CeilToInt(cx + r));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - r)), y1 = Mathf.Min(_s - 1, Mathf.CeilToInt(cy + r));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                        if (dx * dx + dy * dy <= r2) Set(x, y, c);
                    }
            }

            public void Ring(float cx, float cy, float ro, float ri, Color c)
            {
                float ro2 = ro * ro, ri2 = ri * ri;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - ro)), x1 = Mathf.Min(_s - 1, Mathf.CeilToInt(cx + ro));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - ro)), y1 = Mathf.Min(_s - 1, Mathf.CeilToInt(cy + ro));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                        float d2 = dx * dx + dy * dy;
                        if (d2 <= ro2 && d2 >= ri2) Set(x, y, c);
                    }
            }

            public void Line(float x0, float y0, float x1, float y1, float thick, Color c)
            {
                float half = thick * 0.5f;
                int bx0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, x1) - thick)), bx1 = Mathf.Min(_s - 1, Mathf.CeilToInt(Mathf.Max(x0, x1) + thick));
                int by0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, y1) - thick)), by1 = Mathf.Min(_s - 1, Mathf.CeilToInt(Mathf.Max(y0, y1) + thick));
                float vx = x1 - x0, vy = y1 - y0;
                float len2 = vx * vx + vy * vy;
                if (len2 < 0.0001f) return;
                for (int y = by0; y <= by1; y++)
                    for (int x = bx0; x <= bx1; x++)
                    {
                        float px = x + 0.5f - x0, py = y + 0.5f - y0;
                        float t = Mathf.Clamp01((px * vx + py * vy) / len2);
                        float qx = px - vx * t, qy = py - vy * t;
                        if (qx * qx + qy * qy <= half * half) Set(x, y, c);
                    }
            }

            public void Tri(float x1, float y1, float x2, float y2, float x3, float y3, Color c)
            {
                int bx0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x1, Mathf.Min(x2, x3))));
                int bx1 = Mathf.Min(_s - 1, Mathf.CeilToInt(Mathf.Max(x1, Mathf.Max(x2, x3))));
                int by0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y1, Mathf.Min(y2, y3))));
                int by1 = Mathf.Min(_s - 1, Mathf.CeilToInt(Mathf.Max(y1, Mathf.Max(y2, y3))));
                for (int y = by0; y <= by1; y++)
                    for (int x = bx0; x <= bx1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        float d1 = (px - x2) * (y1 - y2) - (x1 - x2) * (py - y2);
                        float d2 = (px - x3) * (y2 - y3) - (x2 - x3) * (py - y3);
                        float d3 = (px - x1) * (y3 - y1) - (x3 - x1) * (py - y1);
                        bool hasNeg = d1 < 0f || d2 < 0f || d3 < 0f;
                        bool hasPos = d1 > 0f || d2 > 0f || d3 > 0f;
                        if (!(hasNeg && hasPos)) Set(x, y, c);
                    }
            }

            public void Arc(float cx, float cy, float r, float thick, float a0, float a1, Color c)
            {
                float half = thick * 0.5f;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - r - thick)), x1 = Mathf.Min(_s - 1, Mathf.CeilToInt(cx + r + thick));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - r - thick)), y1 = Mathf.Min(_s - 1, Mathf.CeilToInt(cy + r + thick));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        if (Mathf.Abs(d - r) > half) continue;
                        float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                        if (ang < 0f) ang += 360f;
                        if (ang >= a0 && ang <= a1) Set(x, y, c);
                    }
            }

            public void Gear(float cx, float cy, float ro, float ri, float hub, int teeth, float toothDeg, Color c)
            {
                float step = 360f / Mathf.Max(1, teeth);
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - ro)), x1 = Mathf.Min(_s - 1, Mathf.CeilToInt(cx + ro));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - ro)), y1 = Mathf.Min(_s - 1, Mathf.CeilToInt(cy + ro));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        if (d > ro) continue;
                        if (d < hub - 2.6f) continue;
                        if (d >= hub - 2.6f && d <= hub) { Set(x, y, c); continue; }
                        if (d > hub && d <= ri) continue;
                        if (d > ri && d <= ri + 2.4f) { Set(x, y, c); continue; }
                        if (d > ri + 2.4f)
                        {
                            float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                            if (ang < 0f) ang += 360f;
                            float m = ang % step;
                            if (Mathf.Abs(m - step * 0.5f) <= toothDeg * 0.5f) Set(x, y, c);
                        }
                    }
            }

            public void Shield(float cx, float topY, float halfW, float shoulderY, float height, Color c)
            {
                float bottomY = topY + height;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - halfW)), x1 = Mathf.Min(_s - 1, Mathf.CeilToInt(cx + halfW));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(topY - 2f)), y1 = Mathf.Min(_s - 1, Mathf.CeilToInt(bottomY + 2f));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        float t = Mathf.InverseLerp(topY, shoulderY, py);
                        float hw = Mathf.Lerp(halfW * 0.28f, halfW, Mathf.Clamp01(t));
                        bool inside = py >= topY && py <= bottomY && Mathf.Abs(px - cx) <= hw;
                        if (py > shoulderY)
                        {
                            float k = Mathf.Clamp01((py - shoulderY) / Mathf.Max(0.001f, bottomY - shoulderY));
                            inside = Mathf.Abs(px - cx) <= halfW * (1f - k) * 0.999f + 0.2f && py <= bottomY;
                        }
                        if (inside) Set(x, y, c);
                    }
            }

            public Sprite ToSprite(string name)
            {
                var tex = new Texture2D(_s, _s, TextureFormat.RGBA32, false, false);
                tex.name = name;
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.SetPixels(_px);
                tex.Apply(false, false);
                return Sprite.Create(tex, new Rect(0, 0, _s, _s), new Vector2(0.5f, 0.5f), 100f);
            }
        }
    }
    internal sealed class BtrGarageTicker : MonoBehaviour
    {
        public BtrGarageTicker(IntPtr pointer) : base(pointer) { }
        private void Update() { BtrGarage.Tick(); }
    }
}