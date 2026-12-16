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

        private void OnGUI()
        {
            if (_view == null || _cfg == null) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            if (_mode == BtrMode.Occupied && _cfg.ShowCrosshair.Value)
            {
                DrawTurretCrosshair();
            }
        }

        private static void DrawBox(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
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
