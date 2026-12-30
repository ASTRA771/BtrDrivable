using EFT.CameraControl;
using UnityEngine;

namespace BtrDrivable
{
    public partial class DrivableBtr
    {
        private string _reticleHexCache;
        private float _reticleOpacityCache = -1f;
        private Color _reticleColor = new Color(0.33f, 1f, 0.55f, 0.9f);

        private static Texture2D _reticleTex;
        private static float _reticleTexScale = -1f;
        private static float _reticleHalfW, _reticleHalfH;

        private GUIStyle _hudStyleLeft;
        private GUIStyle _hudStyleRight;
        private float _hudStyleScale = -1f;
        private bool _hudChinese;
        private Font _hudFont;
        private GUIStyle _countdownStyle;
        private float _countdownStyleScale = -1f;
        private bool _countdownChinese;
        private GUIStyle _extractCountStyle;
        private float _extractCountStyleScale = -1f;
        private bool _extractCountChinese;
        private Texture2D _scopeReticleTex;
        private Texture2D _scopeVignetteTex;
        private float _scopeReticleScale = -1f;
        private float _scopeHalfW, _scopeHalfH;
        private Texture2D _hullIconTex;
        private GUIStyle _digitalStyle;
        private GUIStyle _digitalSmallStyle;
        private float _digitalStyleScale = -1f;

        private void OnGUI()
        {
            if (_view == null || _cfg == null) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            if (_mode == BtrMode.Occupied)
            {
                // Overlays are drawn below our own HUD panels and hidden while the game cursor / UI is visible.
                if (!IsUiCursorActive)
                {
                    if (_scopeViewActive && !_destroyed) DrawAimOverlay();
                    else if (_cfg.ShowCrosshair.Value) DrawTurretCrosshair();
                }
                if (_cfg.ShowHud.Value)
                {
                    DrawVehicleStatusHud();
                    DrawAbilityHud();
                    if (_destroyed && !_destroyedExplosionTriggered && _destroyedAtTime >= 0f)
                        DrawExplosionCountdown();
                }
                if (!IsUiCursorActive) DrawExtractionCountdown();
                if (_scopeFade > 0.001f)
                    DrawBox(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, Mathf.Clamp01(_scopeFade)));
            }
        }

        private void DrawVehicleStatusHud()
        {
            float s = Screen.height / 1080f;
            bool zh = BtrSummonController.IsChineseLocale();
            if (_hudStyleLeft == null || Mathf.Abs(_hudStyleScale - s) > 0.001f || _hudChinese != zh)
            {
                _hudStyleScale = s;
                _hudChinese = zh;
                int fontSize = Mathf.Max(10, Mathf.RoundToInt(15f * s));
                _hudStyleLeft = new GUIStyle(GUI.skin.label)
                {
                    fontSize = fontSize,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleLeft,
                    clipping = TextClipping.Overflow,
                    wordWrap = false
                };
                if (zh)
                {
                    Font f = null;
                    try
                    {
                        f = Font.CreateDynamicFontFromOSFont(
                            new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "NSimSun", "Arial Unicode MS" }, fontSize);
                    }
                    catch { }
                    if (f != null)
                    {
                        _hudFont = f;
                        _hudStyleLeft.font = f;
                    }
                }
                _hudStyleRight = new GUIStyle(_hudStyleLeft) { alignment = TextAnchor.MiddleRight };
            }

            float w = 332f * s, h = 154f * s;
            float x = Mathf.Clamp(_cfg.HudPosX.Value, 0f, 100f) * 0.01f * Screen.width;
            float y = Mathf.Clamp(_cfg.HudPosY.Value, 0f, 100f) * 0.01f * Screen.height;
            x = Mathf.Clamp(x, 0f, Mathf.Max(0f, Screen.width - w - 6f * s));
            y = Mathf.Clamp(y, 0f, Mathf.Max(0f, Screen.height - h - 6f * s));
            float pad = 12f * s;
            float barW = w - pad * 2f;
            float barH = 8f * s;

            float hullFrac = Mathf.Clamp01(_health / MaxVehicleHealth);
            float fuelFrac = Mathf.Clamp01(_fuel / MaxFuelLiters);

            string status;
            Color statusCol;
            Color accent;
            if (_destroyed)
            {
                status = zh ? "已损毁" : "DESTROYED";
                statusCol = new Color(0.96f, 0.26f, 0.22f, 1f);
                accent = statusCol;
            }
            else if (_fuel <= 0.001f)
            {
                status = zh ? "无燃料" : "NO FUEL";
                statusCol = new Color(0.96f, 0.58f, 0.2f, 1f);
                accent = statusCol;
            }
            else if (_refuelActive)
            {
                status = zh ? "补给中" : "REFUELING";
                statusCol = new Color(0.45f, 0.92f, 0.55f, 1f);
                accent = statusCol;
            }
            else if (_health < MaxVehicleHealth * RearFireHealthThreshold)
            {
                status = zh ? "起火" : "ON FIRE";
                statusCol = new Color(1f, 0.42f, 0.15f, 1f);
                accent = new Color(0.95f, 0.45f, 0.15f, 0.95f);
            }
            else if (_health < MaxVehicleHealth * 0.3f)
            {
                status = zh ? "受损" : "DAMAGED";
                statusCol = new Color(0.96f, 0.58f, 0.2f, 1f);
                accent = new Color(0.85f, 0.65f, 0.3f, 0.9f);
            }
            else
            {
                status = zh ? "就绪" : "READY";
                statusCol = new Color(0.72f, 0.88f, 0.74f, 1f);
                accent = new Color(0.45f, 0.78f, 0.52f, 0.85f);
            }

            DrawBox(new Rect(x, y, w, h), new Color(0f, 0f, 0f, 0.5f));
            DrawBox(new Rect(x, y, 3f * s, h), accent);

            Color hullCol = Color.white;
            Color fuelCol = Color.white;

            float titleY = y + 5f * s;
            DrawHudText(new Rect(x + pad, titleY, barW, 22f * s), "BTR-82A", new Color(0.92f, 0.95f, 0.92f, 1f), _hudStyleLeft, s);
            DrawHudText(new Rect(x + pad, titleY, barW, 22f * s), status, statusCol, _hudStyleRight, s);

            string hullLabel = zh ? "车体" : "HULL";
            string fuelLabel = zh ? "燃料" : "FUEL";
            float row1 = y + 29f * s;
            string hullText = hullLabel + "  " + Mathf.CeilToInt(_health) + " / " + Mathf.RoundToInt(MaxVehicleHealth);
            DrawHudText(new Rect(x + pad, row1, barW, 22f * s), hullText, Color.white, _hudStyleLeft, s);
            var bar1 = new Rect(x + pad, row1 + 23f * s, barW, barH);
            DrawBox(bar1, new Color(0.14f, 0.14f, 0.14f, 0.9f));
            if (hullFrac > 0f) DrawBox(new Rect(bar1.x, bar1.y, bar1.width * hullFrac, bar1.height), hullCol);

            float row2 = y + 64f * s;
            string fuelText = fuelLabel + "  " + _fuel.ToString("0.0") + " / " + Mathf.RoundToInt(MaxFuelLiters) + " L";
            DrawHudText(new Rect(x + pad, row2, barW, 22f * s), fuelText, Color.white, _hudStyleLeft, s);
            var bar2 = new Rect(x + pad, row2 + 23f * s, barW, barH);
            DrawBox(bar2, new Color(0.14f, 0.14f, 0.14f, 0.9f));
            if (fuelFrac > 0f) DrawBox(new Rect(bar2.x, bar2.y, bar2.width * fuelFrac, bar2.height), fuelCol);

            int agsMax = _cfg != null ? _cfg.AgsAmmoLimit.Value : 50;
            int mgMax = _cfg != null ? _cfg.MgAmmoLimit.Value : 500;
            float row3 = y + 101f * s;
            float row4 = y + 124f * s;
            string agsText = (zh ? "[1] 2A72 主炮  " : "[1] 2A72  ") + _agsAmmo + " / " + agsMax;
            string mgText = (zh ? "[2] PKTM 机枪  " : "[2] PKTM  ") + _mgAmmo + " / " + mgMax;
            Color agsCol = _agsAmmo > 0 ? Color.white : new Color(0.94f, 0.3f, 0.24f, 1f);
            Color mgCol = _mgAmmo > 0 ? Color.white : new Color(0.94f, 0.3f, 0.24f, 1f);
            Color selectedOutline = new Color(1f, 1f, 1f, 0.95f);
            if (_agsSelected)
                DrawOutline(new Rect(x + pad - 5f * s, row3 - 1f * s, barW + 10f * s, 24f * s), selectedOutline, 1.8f * s);
            else
                DrawOutline(new Rect(x + pad - 5f * s, row4 - 1f * s, barW + 10f * s, 24f * s), selectedOutline, 1.8f * s);
            DrawHudText(new Rect(x + pad, row3, barW, 22f * s), agsText, agsCol, _hudStyleLeft, s);
            DrawHudText(new Rect(x + pad, row4, barW, 22f * s), mgText, mgCol, _hudStyleLeft, s);
        }

        private void DrawAimOverlay()
        {
            float s = Screen.height / 1080f;
            DrawScopeVignette();
            EnsureReticleColor();
            Color col = _reticleColor;
            if (_cfg.ShowCrosshair.Value) DrawScopeReticle(s, col);
            DrawHullHeading(s, col);
            if (BtrUpgrades.RangefinderUnlocked) DrawRangefinder(s, col);
        }

        private void DrawAbilityHud()
        {
            bool repair = BtrUpgrades.RepairUnlocked;
            bool terrain = BtrUpgrades.TerrainMapUnlocked;
            if ((!repair && !terrain) || _hudStyleLeft == null || _hudStyleRight == null) return;
            float s = Screen.height / 1080f;
            bool zh = BtrSummonController.IsChineseLocale();
            int rows = (repair ? 1 : 0) + (terrain ? 1 : 0);
            float w = 332f * s;
            float h = (12f + rows * 22f + 8f) * s;
            float x = Mathf.Clamp(_cfg.HudPosX.Value, 0f, 100f) * 0.01f * Screen.width;
            float y = Mathf.Clamp(_cfg.HudPosY.Value, 0f, 100f) * 0.01f * Screen.height;
            x = Mathf.Clamp(x, 0f, Mathf.Max(0f, Screen.width - w - 6f * s));
            float hudH = 154f * s;
            float yTop = Mathf.Clamp(y, 0f, Mathf.Max(0f, Screen.height - hudH - 6f * s));
            float y2 = yTop + hudH + 6f * s;
            if (y2 + h > Screen.height - 4f * s) y2 = Mathf.Max(4f * s, yTop - h - 6f * s);
            float pad = 12f * s;
            DrawBox(new Rect(x, y2, w, h), new Color(0f, 0f, 0f, 0.5f));
            DrawBox(new Rect(x, y2, 3f * s, h), new Color(0.45f, 0.78f, 0.52f, 0.85f));
            float rowY = y2 + 6f * s;
            Color labelCol = new Color(0.9f, 0.93f, 0.9f, 1f);
            if (repair)
            {
                string repairKeyLabel = BtrConfig.KeyLabel(_cfg.RepairKey.Value, zh);
                string label = zh ? "维修 [按住 " + repairKeyLabel + "]" : "REPAIR [HOLD " + repairKeyLabel + "]";
                string state;
                Color col;
                if (_repairHolding)
                {
                    float remaining = Mathf.Max(0f, BtrUpgrades.RepairHoldSeconds - _repairHold);
                    state = remaining.ToString("0.0") + "s";
                    col = new Color(0.55f, 0.92f, 0.6f, 1f);
                }
                else if (_repairCooldown > 0f)
                {
                    state = (zh ? "冷却 " : "CD ") + Mathf.CeilToInt(_repairCooldown) + "s";
                    col = new Color(0.96f, 0.6f, 0.3f, 1f);
                }
                else if (_destroyed || _health >= MaxVehicleHealth - 0.5f)
                {
                    state = zh ? "完好" : "OK";
                    col = new Color(0.7f, 0.74f, 0.72f, 0.95f);
                }
                else
                {
                    state = zh ? "就绪" : "READY";
                    col = new Color(0.72f, 0.88f, 0.74f, 1f);
                }
                DrawHudText(new Rect(x + pad, rowY, w - pad * 2f, 22f * s), label, labelCol, _hudStyleLeft, s);
                DrawHudText(new Rect(x + pad, rowY, w - pad * 2f, 22f * s), state, col, _hudStyleRight, s);
                rowY += 22f * s;
            }
            if (terrain)
            {
                string extractKeyLabel = BtrConfig.KeyLabel(_cfg.ExtractKey.Value, zh);
                string label = zh ? "撤离 [按住 " + extractKeyLabel + "]" : "EXTRACT [HOLD " + extractKeyLabel + "]";
                string state;
                Color col;
                if (_extracting)
                {
                    state = zh ? "撤离中…" : "EXTRACTING…";
                    col = new Color(0.55f, 0.92f, 0.6f, 1f);
                }
                else if (_extractHolding)
                {
                    float remaining = Mathf.Max(0f, BtrUpgrades.ExtractHoldSeconds - _extractHold);
                    state = remaining.ToString("0.0") + "s";
                    col = new Color(0.55f, 0.92f, 0.6f, 1f);
                }
                else
                {
                    state = zh ? "就绪" : "READY";
                    col = new Color(0.72f, 0.88f, 0.74f, 1f);
                }
                DrawHudText(new Rect(x + pad, rowY, w - pad * 2f, 22f * s), label, labelCol, _hudStyleLeft, s);
                DrawHudText(new Rect(x + pad, rowY, w - pad * 2f, 22f * s), state, col, _hudStyleRight, s);
                rowY += 22f * s;
            }
        }

        private void DrawScopeVignette()
        {
            if (_scopeVignetteTex == null) EnsureScopeVignette();
            if (_scopeVignetteTex == null) return;
            var old = GUI.color;
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), _scopeVignetteTex, ScaleMode.StretchToFill, true);
            GUI.color = old;
        }

        private void EnsureScopeVignette()
        {
            const int w = 256, h = 144;
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float ny = ((y + 0.5f) / h) * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float nx = ((x + 0.5f) / w) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.58f, 1.28f, r));
                    a = Mathf.Clamp01(a * 0.95f + Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.02f, 1.38f, r)) * 0.4f);
                    px[y * w + x] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
            tex.SetPixels32(px);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.Apply(false, false);
            _scopeVignetteTex = tex;
        }

        private void DrawScopeReticle(float s, Color col)
        {
            DrawCornerBrackets(s, new Color(0f, 0f, 0f, 0.32f * col.a), 1.2f * s);
            DrawCornerBrackets(s, col, 0f);
            EnsureScopeReticle(s);
            if (_scopeReticleTex == null) return;
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            float w = _scopeHalfW * 2f, h = _scopeHalfH * 2f;
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.32f * col.a);
            GUI.DrawTexture(new Rect(cx - _scopeHalfW + 1.4f * s, cy - _scopeHalfH + 1.4f * s, w, h), _scopeReticleTex);
            GUI.color = col;
            GUI.DrawTexture(new Rect(cx - _scopeHalfW, cy - _scopeHalfH, w, h), _scopeReticleTex);
            GUI.color = old;
        }

        private static void DrawCornerBrackets(float s, Color color, float offset)
        {
            float cx = Screen.width * 0.5f + offset;
            float cy = Screen.height * 0.5f + offset;
            float halfW = Screen.width * 0.24f;
            float halfH = Screen.height * 0.24f;
            float len = 46f * s;
            float th = 2.2f * s;
            float l = cx - halfW, r = cx + halfW - th, t = cy - halfH, b = cy + halfH - th;
            DrawBox(new Rect(r - len + th, t, len, th), color);
            DrawBox(new Rect(r, t, th, len), color);
            DrawBox(new Rect(l, t, len, th), color);
            DrawBox(new Rect(l, t, th, len), color);
            DrawBox(new Rect(l, b - len + th, th, len), color);
            DrawBox(new Rect(l, b, len, th), color);
            DrawBox(new Rect(r, b - len + th, th, len), color);
            DrawBox(new Rect(r - len + th, b, len, th), color);
        }

        private void EnsureScopeReticle(float s)
        {
            if (_scopeReticleTex != null && Mathf.Abs(_scopeReticleScale - s) < 0.001f) return;
            _scopeReticleScale = s;
            const float halfW = 340f;
            const float halfH = 120f;
            _scopeHalfW = halfW * s;
            _scopeHalfH = halfH * s;
            const int sup = 2;
            int texW = Mathf.Max(8, Mathf.CeilToInt(halfW * 2f * s * sup));
            int texH = Mathf.Max(8, Mathf.CeilToInt(halfH * 2f * s * sup));
            var px = new Color32[texW * texH];
            Color32 on = new Color32(255, 255, 255, 255);
            Color32 off = new Color32(255, 255, 255, 0);
            float invSup = 1f / sup;
            float R = 26f * s, lt = 2.0f * s, dotR = 2.8f * s;
            for (int ty = 0; ty < texH; ty++)
            {
                float y = ((ty + 0.5f) * invSup) - _scopeHalfH;
                for (int tx = 0; tx < texW; tx++)
                {
                    float x = ((tx + 0.5f) * invSup) - _scopeHalfW;
                    float ax = Mathf.Abs(x), ay = Mathf.Abs(y);
                    float rr = Mathf.Sqrt(x * x + y * y);
                    bool hit = false;
                    if (rr <= dotR) hit = true;
                    else if (Mathf.Abs(rr - R) <= lt * 0.5f) hit = true;
                    else if (ay <= lt * 0.5f && ax >= R + 8f * s && ax <= R + 72f * s) hit = true;
                    else if (ax <= lt * 0.5f && ay >= R + 12f * s && ay <= R + 56f * s) hit = true;
                    else if (Mathf.Abs(ay - 15f * s) <= lt * 0.5f && ax >= R + 72f * s && ax <= R + 152f * s) hit = true;
                    else if (ay <= lt * 0.5f && ax >= R + 188f * s && ax <= R + 304f * s) hit = true;
                    px[ty * texW + tx] = hit ? on : off;
                }
            }
            var tex = new Texture2D(texW, texH, TextureFormat.RGBA32, false, false);
            tex.SetPixels32(px);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.Apply(false, false);
            _scopeReticleTex = tex;
        }

        private void EnsureHullIconTexture()
        {
            if (_hullIconTex != null) return;
            const int N = 64;
            var px = new Color32[N * N];
            Color32 on = new Color32(255, 255, 255, 255);
            Color32 off = new Color32(0, 0, 0, 0);
            float[] pts = { 22f, 8f, 42f, 8f, 49f, 19f, 49f, 47f, 42f, 57f, 22f, 57f, 15f, 47f, 15f, 19f };
            for (int y = 0; y < N; y++)
            {
                for (int x = 0; x < N; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    bool hit = false;
                    for (int i = 0; i < 8 && !hit; i++)
                    {
                        int j = (i + 1) & 7;
                        if (DistToSeg(fx, fy, pts[i * 2], pts[i * 2 + 1], pts[j * 2], pts[j * 2 + 1]) <= 1.8f) hit = true;
                    }
                    float dc = Mathf.Sqrt((fx - 32f) * (fx - 32f) + (fy - 32f) * (fy - 32f));
                    if (Mathf.Abs(dc - 8f) <= 1.7f) hit = true;
                    px[y * N + x] = hit ? on : off;
                }
            }
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false, false);
            tex.SetPixels32(px);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.Apply(false, false);
            _hullIconTex = tex;
        }

        private void EnsureDigitalStyles(float s)
        {
            if (_digitalStyle != null && _digitalSmallStyle != null && Mathf.Abs(_digitalStyleScale - s) < 0.001f) return;
            _digitalStyleScale = s;
            int bigSize = Mathf.Max(10, Mathf.RoundToInt(21f * s));
            int smallSize = Mathf.Max(8, Mathf.RoundToInt(13f * s));
            Font big = null, small = null;
            try { big = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Courier New", "Lucida Console", "Arial" }, bigSize); } catch { }
            try { small = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Courier New", "Lucida Console", "Arial" }, smallSize); } catch { }
            _digitalStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = bigSize,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Overflow,
                wordWrap = false
            };
            if (big != null) _digitalStyle.font = big;
            _digitalSmallStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = smallSize,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Overflow,
                wordWrap = false
            };
            if (small != null) _digitalSmallStyle.font = small;
        }

        private void DrawHullHeading(float s, Color col)
        {
            EnsureHullIconTexture();
            if (_hullIconTex == null) return;
            float size = 58f * s;
            float scx = Screen.width * 0.5f;
            float scy = Screen.height * 0.5f;
            float ix = scx - 252f * s - size * 0.5f;
            float iy = scy - 168f * s - size * 0.5f;
            float cx = ix + size * 0.5f, cy = iy + size * 0.5f;
            float hullYaw = FlatVehicleYaw();
            float rel = Mathf.DeltaAngle(_camYaw, hullYaw);
            Matrix4x4 oldM = GUI.matrix;
            Color oldC = GUI.color;
            GUIUtility.RotateAroundPivot(rel, new Vector2(cx, cy));
            float off = 1.4f * s;
            GUI.color = new Color(0f, 0f, 0f, 0.35f * col.a);
            GUI.DrawTexture(new Rect(ix + off, iy + off, size, size), _hullIconTex);
            GUI.color = col;
            GUI.DrawTexture(new Rect(ix, iy, size, size), _hullIconTex);
            GUI.matrix = oldM;
            GUI.color = oldC;
            // Fixed upward line = current turret/aim direction; the rotated hull icon shows the hull heading relative to it.
            DrawBox(new Rect(cx - 1.2f * s, cy - size * 0.62f, 2.4f * s, size * 0.62f), col);
            DrawBox(new Rect(cx - 3.2f * s, cy - 3.2f * s, 6.4f * s, 6.4f * s), col);
            EnsureDigitalStyles(s);
            string heading = "HDG " + Mathf.RoundToInt(Mathf.Repeat(hullYaw, 360f)).ToString("000");
            DrawHudText(new Rect(ix - 18f * s, iy + size + 1f * s, size + 36f * s, 18f * s), heading, col, _digitalSmallStyle, s);
        }

        private void DrawRangefinder(float s, Color col)
        {
            EnsureDigitalStyles(s);
            float rfW = 96f * s;
            float boxH = 30f * s;
            float totalH = 52f * s;
            float rx = Screen.width * 0.5f + 126f * s;
            float ry = Screen.height * 0.5f + 78f * s;
            rx = Mathf.Min(rx, Screen.width - rfW - 16f * s);
            ry = Mathf.Min(ry, Screen.height - totalH - 16f * s);
            Rect box = new Rect(rx, ry, rfW, boxH);
            DrawBox(box, new Color(0.45f, 0.78f, 0.52f, 0.88f));
            bool hasRange = TryGetAimRange(out float meters);
            string distText = hasRange ? Mathf.Clamp(Mathf.RoundToInt(meters), 0, 9999).ToString("0000") : "----";
            DrawHudText(box, distText, Color.white, _digitalStyle, s);
            float zoomFactor = 1f;
            if (_baseFov > 1f && _currentFov > 1f) zoomFactor = _baseFov / Mathf.Max(1f, _currentFov);
            string zoomText = zoomFactor.ToString("0.0") + "x";
            DrawHudText(new Rect(rx, ry + boxH + 2f * s, rfW, 18f * s), zoomText, new Color(0.9f, 0.92f, 0.9f, 0.95f), _digitalSmallStyle, s);
        }

        private void DrawExplosionCountdown()
        {
            float remaining = Mathf.Max(0f, DestroyedExplosionDelay - (Time.time - _destroyedAtTime));
            float s = Screen.height / 1080f;
            bool zh = BtrSummonController.IsChineseLocale();
            if (_countdownStyle == null || Mathf.Abs(_countdownStyleScale - s) > 0.001f || _countdownChinese != zh)
            {
                _countdownStyleScale = s;
                _countdownChinese = zh;
                int fontSize = Mathf.Max(14, Mathf.RoundToInt(36f * s));
                _countdownStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = fontSize,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    clipping = TextClipping.Overflow,
                    wordWrap = false
                };
                if (zh)
                {
                    Font f = null;
                    try
                    {
                        f = Font.CreateDynamicFontFromOSFont(
                            new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "NSimSun", "Arial Unicode MS" }, fontSize);
                    }
                    catch { }
                    if (f != null) _countdownStyle.font = f;
                }
            }
            float pulse = 1f;
            if (remaining <= 5f)
                pulse = 0.65f + 0.35f * Mathf.PingPong(Time.unscaledTime * 4f, 1f);
            Color color = new Color(1f, 0.22f, 0.16f, pulse);
            string text = zh
                ? "爆炸倒计时  " + remaining.ToString("0.0") + "s"
                : "EXPLOSION IN  " + remaining.ToString("0.0") + "s";
            float w = Mathf.Min(Screen.width * 0.9f, 560f * s);
            float h = 74f * s;
            Rect bg = new Rect((Screen.width - w) * 0.5f, Screen.height * 0.12f, w, h);
            DrawBox(bg, new Color(0f, 0f, 0f, 0.45f));
            DrawHudText(bg, text, color, _countdownStyle, s);
        }

        private void DrawExtractionCountdown()
        {
            if (!_extractHolding && !_extracting) return;
            float s = Screen.height / 1080f;
            bool zh = BtrSummonController.IsChineseLocale();
            float remaining = _extracting ? 0f : Mathf.Max(0f, BtrUpgrades.ExtractHoldSeconds - _extractHold);
            float frac = 1f - Mathf.Clamp01(remaining / Mathf.Max(0.01f, BtrUpgrades.ExtractHoldSeconds));
            if (_extractCountStyle == null || Mathf.Abs(_extractCountStyleScale - s) > 0.001f || _extractCountChinese != zh)
            {
                _extractCountStyleScale = s;
                _extractCountChinese = zh;
                int fontSize = Mathf.Max(12, Mathf.RoundToInt(28f * s));
                _extractCountStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = fontSize,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    clipping = TextClipping.Overflow,
                    wordWrap = false
                };
                if (zh)
                {
                    Font f = null;
                    try
                    {
                        f = Font.CreateDynamicFontFromOSFont(
                            new[] { "Microsoft YaHei", "Microsoft YaHei UI", "SimHei", "NSimSun", "Arial Unicode MS" }, fontSize);
                    }
                    catch { }
                    if (f != null) _extractCountStyle.font = f;
                }
            }
            // EFT-style extraction banner at the bottom centre of the screen.
            float w = 460f * s, h = 66f * s;
            float x = (Screen.width - w) * 0.5f;
            float y = Screen.height - 150f * s;
            DrawBox(new Rect(x, y, w, h), new Color(0f, 0f, 0f, 0.55f));
            DrawBox(new Rect(x, y, w, 2f * s), new Color(1f, 1f, 1f, 0.18f));
            DrawBox(new Rect(x, y + h - 2f * s, w, 2f * s), new Color(1f, 1f, 1f, 0.10f));
            string label = zh ? "撤离中  " : "EXTRACTING  ";
            string text = label + (_extracting ? "…" : remaining.ToString("0.0"));
            DrawHudText(new Rect(x, y + 6f * s, w, 36f * s), text, new Color(0.92f, 0.93f, 0.90f, 1f), _extractCountStyle, s);
            float barW = w - 48f * s, barH = 5f * s;
            Rect barBg = new Rect(x + 24f * s, y + 47f * s, barW, barH);
            DrawBox(barBg, new Color(1f, 1f, 1f, 0.14f));
            DrawBox(new Rect(barBg.x, barBg.y, barW * frac, barH), new Color(0.92f, 0.93f, 0.90f, 0.95f));
        }

        private static void DrawHudText(Rect r, string text, Color color, GUIStyle style, float s)
        {
            Color prev = style.normal.textColor;
            float off = Mathf.Max(1f, s);
            style.normal.textColor = new Color(0f, 0f, 0f, 0.78f * color.a);
            GUI.Label(new Rect(r.x + off, r.y + off, r.width, r.height), text, style);
            style.normal.textColor = color;
            GUI.Label(r, text, style);
            style.normal.textColor = prev;
        }

        private static void DrawBox(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private static void DrawOutline(Rect r, Color c, float thickness)
        {
            DrawBox(new Rect(r.x, r.y, r.width, thickness), c);
            DrawBox(new Rect(r.x, r.yMax - thickness, r.width, thickness), c);
            DrawBox(new Rect(r.x, r.y, thickness, r.height), c);
            DrawBox(new Rect(r.xMax - thickness, r.y, thickness, r.height), c);
        }

        private void DrawTurretCrosshair()
        {
            Camera cam = null;
            try { cam = CameraManager.Instance != null ? CameraManager.Instance.Camera : null; } catch { }
            if (cam == null) cam = Camera.main;
            if (cam == null || _view == null || _view.turret == null) return;

            if (!TryGetAimPoint(out Vector3 aim)) return;

            Vector3 vp = cam.WorldToViewportPoint(aim);
            if (vp.z <= 0.01f) return;
            float gx = vp.x * Screen.width;
            float gy = (1f - vp.y) * Screen.height;
            if (gx < -80f || gx > Screen.width + 80f || gy < -80f || gy > Screen.height + 80f) return;
            float s = Screen.height / 1080f;

            EnsureReticleColor();
            EnsureReticleTexture(s);
            if (_reticleTex == null) return;

            Color col = _reticleColor;
            Color shadow = new Color(0f, 0f, 0f, 0.55f * Mathf.Clamp01(col.a + 0.15f));
            float so = 1.2f * s;
            float w = _reticleHalfW * 2f, h = _reticleHalfH * 2f;

            var old = GUI.color;

            GUI.color = shadow;
            GUI.DrawTexture(new Rect(gx - _reticleHalfW + so, gy - _reticleHalfH + so, w, h), _reticleTex);

            GUI.color = col;
            GUI.DrawTexture(new Rect(gx - _reticleHalfW, gy - _reticleHalfH, w, h), _reticleTex);
            GUI.color = old;
        }

        private static void EnsureReticleTexture(float s)
        {
            if (_reticleTex != null && Mathf.Abs(_reticleTexScale - s) < 0.001f) return;
            _reticleTexScale = s;

            const float R = 12.0f;
            const float lineThick = 1.3f;
            const float gap = 3.0f;
            const float chevDx = 4.5f, chevDy = 5.0f;
            const float armThick = 1.3f;
            const float chevGap = 12.0f;
            const float chevSpacing = 19.0f;

            float outer = R - 1.8f;

            float halfW = R + chevGap + chevDx * 2f + chevSpacing + 4f;
            float halfH = R + 4f;
            _reticleHalfW = halfW * s;
            _reticleHalfH = halfH * s;

            const int sup = 2;
            int texW = Mathf.Max(8, Mathf.CeilToInt(halfW * 2f * s * sup));
            int texH = Mathf.Max(8, Mathf.CeilToInt(halfH * 2f * s * sup));
            var px = new Color32[texW * texH];
            Color32 on = new Color32(255, 255, 255, 255);
            Color32 off = new Color32(255, 255, 255, 0);

            float Rpx = R * s, lt = lineThick * s, gp = gap * s, outR = outer * s;
            float cdx = chevDx * s, cdy = chevDy * s, at = armThick * s, cgap = chevGap * s, csp = chevSpacing * s;
            float cxp = halfW * s, cyp = halfH * s;
            float invSup = 1f / sup;
            float ringIn = Rpx - lt * 0.5f, ringOut = Rpx + lt * 0.5f;
            float halfT = lt * 0.5f, halfArm = at * 0.5f;

            for (int ty = 0; ty < texH; ty++)
            {
                float y = ((ty + 0.5f) * invSup) - cyp;
                for (int tx = 0; tx < texW; tx++)
                {
                    float x = ((tx + 0.5f) * invSup) - cxp;
                    bool hit = false;

                    float d = Mathf.Sqrt(x * x + y * y);
                    if (d >= ringIn && d <= ringOut) hit = true;

                    if (!hit)
                    {
                        if (y >= -halfT && y <= halfT && ((x >= gp && x <= outR) || (x <= -gp && x >= -outR))) hit = true;
                        else if (x >= -halfT && x <= halfT && ((y >= gp && y <= outR) || (y <= -gp && y >= -outR))) hit = true;
                    }

                    if (!hit)
                    {
                        for (int i = 0; i < 2 && !hit; i++)
                        {
                            float axL = -(Rpx + cgap + cdx + i * csp);
                            if (DistToSeg(x, y, axL, 0f, axL + cdx, -cdy) <= halfArm) hit = true;
                            else if (DistToSeg(x, y, axL, 0f, axL + cdx, cdy) <= halfArm) hit = true;

                            float axR = Rpx + cgap + cdx + i * csp;
                            if (DistToSeg(x, y, axR, 0f, axR - cdx, -cdy) <= halfArm) hit = true;
                            else if (DistToSeg(x, y, axR, 0f, axR - cdx, cdy) <= halfArm) hit = true;
                        }
                    }

                    px[ty * texW + tx] = hit ? on : off;
                }
            }

            var tex = new Texture2D(texW, texH, TextureFormat.RGBA32, false, false);
            tex.SetPixels32(px);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.Apply(false, false);
            _reticleTex = tex;
        }

        private static float DistToSeg(float px, float py, float ax, float ay, float bx, float by)
        {
            float vx = bx - ax, vy = by - ay;
            float wx = px - ax, wy = py - ay;
            float len2 = vx * vx + vy * vy;
            float t = len2 > 1e-8f ? Mathf.Clamp01((wx * vx + wy * vy) / len2) : 0f;
            float dx = px - (ax + vx * t), dy = py - (ay + vy * t);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        private void EnsureReticleColor()
        {
            string hex = _cfg != null ? _cfg.CrosshairColor.Value : "55FF8C";
            float opacity = Mathf.Clamp01(_cfg != null ? _cfg.CrosshairOpacity.Value : 0.9f);
            if (hex == _reticleHexCache && Mathf.Approximately(opacity, _reticleOpacityCache)) return;
            _reticleHexCache = hex;
            _reticleOpacityCache = opacity;
            Color c;
            string s = string.IsNullOrEmpty(hex) ? "#55FF8C" : hex.Trim();
            if (!s.StartsWith("#")) s = "#" + s;
            if (!ColorUtility.TryParseHtmlString(s, out c))
            {
                if (!ColorUtility.TryParseHtmlString("#55FF8C", out c)) c = new Color(0.33f, 1f, 0.55f, 1f);
            }
            c.a = opacity;
            _reticleColor = c;
        }
    }
}
