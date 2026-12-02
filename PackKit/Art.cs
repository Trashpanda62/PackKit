using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace PackKit
{
    /// Loads embedded PNG art (Art\<key>.png) and fits each sprite to the exact pixel rect and PPU of the vanilla template sprite
    /// so UI layouts that size by sprite.rect.size (such as EvoSelectBtn and LevelUpBtn) match vanilla proportions 1:1.
    internal static class Art
    {
        static readonly Dictionary<string, Sprite> _cache = new Dictionary<string, Sprite>();

        internal static Sprite Get(string key, Sprite template, Color fallback, object asmObj = null)
        {
            int tw = 50, th = 50;
            float ppu = 16f;
            FilterMode fm = FilterMode.Point;
            if (template != null)
            {
                try
                {
                    var r = template.rect;
                    if (r.width >= 8f && r.height >= 8f) { tw = Mathf.RoundToInt(r.width); th = Mathf.RoundToInt(r.height); }
                    if (template.pixelsPerUnit > 0.1f) ppu = template.pixelsPerUnit;
                    if (template.texture != null) fm = template.texture.filterMode;
                }
                catch { }
            }

            var asm0 = asmObj as Assembly ?? Assembly.GetExecutingAssembly();
            string cacheKey = asm0.GetName().Name + "/" + key + ":" + tw + "x" + th + "@" + Mathf.RoundToInt(ppu);
            Sprite s;
            if (_cache.TryGetValue(cacheKey, out s) && s != null) return s;

            try
            {
                var asm = asm0;
                using (var st = asm.GetManifestResourceStream("Art." + key + ".png"))
                {
                    if (st != null)
                    {
                        var ms = new MemoryStream();
                        st.CopyTo(ms);
                        var raw = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        raw.hideFlags = HideFlags.HideAndDontSave;
                        if (ImageConversion.LoadImage(raw, ms.ToArray()))
                        {
                            Texture2D finalTex = (raw.width == tw && raw.height == th) ? raw : ResampleFit(raw, tw, th);
                            if (finalTex != raw) UnityEngine.Object.Destroy(raw);
                            finalTex.filterMode = fm;
                            finalTex.wrapMode = TextureWrapMode.Clamp;
                            finalTex.hideFlags = HideFlags.HideAndDontSave;
                            s = Sprite.Create(finalTex, new Rect(0, 0, finalTex.width, finalTex.height), new Vector2(0.5f, 0.5f), ppu);
                            s.hideFlags = HideFlags.HideAndDontSave;
                            _cache[cacheKey] = s;
                            return s;
                        }
                    }
                }
            }
            catch (Exception e) { Core.L.LogWarning("art " + key + ": " + e.Message); }

            s = Disc(fallback, tw, th, ppu, fm);
            _cache[cacheKey] = s;
            return s;
        }

        static Texture2D ResampleFit(Texture2D src, int tw, int th)
        {
            int sw = src.width, sh = src.height;
            var spx = src.GetPixels();
            var dpx = new Color[tw * th];
            float scale = Mathf.Min((float)tw / sw, (float)th / sh);
            int dw = Mathf.Max(1, Mathf.RoundToInt(sw * scale));
            int dh = Mathf.Max(1, Mathf.RoundToInt(sh * scale));
            int ox = (tw - dw) / 2;
            int oy = (th - dh) / 2;
            for (int y = 0; y < dh; y++)
            {
                float v0 = (float)y / dh * sh;
                float v1 = (float)(y + 1) / dh * sh;
                int sy0 = Mathf.Clamp(Mathf.FloorToInt(v0), 0, sh - 1);
                int sy1 = Mathf.Clamp(Mathf.CeilToInt(v1) - 1, sy0, sh - 1);
                for (int x = 0; x < dw; x++)
                {
                    float u0 = (float)x / dw * sw;
                    float u1 = (float)(x + 1) / dw * sw;
                    int sx0 = Mathf.Clamp(Mathf.FloorToInt(u0), 0, sw - 1);
                    int sx1 = Mathf.Clamp(Mathf.CeilToInt(u1) - 1, sx0, sw - 1);
                    float r = 0f, g = 0f, b = 0f, a = 0f, wsum = 0f, count = 0f;
                    for (int sy = sy0; sy <= sy1; sy++)
                    {
                        for (int sx = sx0; sx <= sx1; sx++)
                        {
                            Color c = spx[sy * sw + sx];
                            a += c.a;
                            count += 1f;
                            if (c.a > 0.01f)
                            {
                                r += c.r * c.a;
                                g += c.g * c.a;
                                b += c.b * c.a;
                                wsum += c.a;
                            }
                        }
                    }
                    float outA = count > 0f ? a / count : 0f;
                    dpx[(oy + y) * tw + (ox + x)] = wsum > 0.01f
                        ? new Color(r / wsum, g / wsum, b / wsum, outA)
                        : new Color(0f, 0f, 0f, 0f);
                }
            }
            var dst = new Texture2D(tw, th, TextureFormat.RGBA32, false);
            dst.SetPixels(dpx);
            dst.Apply();
            dst.hideFlags = HideFlags.HideAndDontSave;
            return dst;
        }

        static Sprite Disc(Color c, int tw, int th, float ppu, FilterMode fm)
        {
            var tex = new Texture2D(tw, th, TextureFormat.RGBA32, false);
            var px = new Color[tw * th];
            float rad = Mathf.Min(tw, th) * 0.44f;
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                {
                    float dx = x - tw * 0.5f + 0.5f, dy = y - th * 0.5f + 0.5f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    px[y * tw + x] = d < rad ? c : new Color(0, 0, 0, 0);
                }
            tex.SetPixels(px);
            tex.Apply();
            tex.filterMode = fm;
            tex.hideFlags = HideFlags.HideAndDontSave;
            var s = Sprite.Create(tex, new Rect(0, 0, tw, th), new Vector2(0.5f, 0.5f), ppu);
            s.hideFlags = HideFlags.HideAndDontSave;
            return s;
        }
    }
}
