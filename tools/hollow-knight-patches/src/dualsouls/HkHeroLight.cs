using System.Collections.Generic;
using DualSouls.Mods.HollowKnight;
using UnityEngine;

// The Knight's light in the look of the dual-screen layout: without its ring, and as hkds_layout.json says.
// It belongs to that layout, so HollowKnightMainScreen applies it only while the lower screen is shown and
// gives the game's own light back when it goes.
static class HkHeroLight
{
    static readonly List<GameObject> hidden = new List<GameObject>();   // what we switched off
    static Transform heroLight;
    static Vector3 baseScale;
    static Sprite baseSprite, glowSprite;
    static Color baseColor;
    static bool changed, darknessHidden;
    static int scan, darkTries;
    static Camera darknessCam;
    static bool darkSearched;
    // The values of the layout file the light has now.
    static int idleGlow, donut, darkness, solid;
    static float alpha, scale;

    internal static void Apply()
    {
        HKLayout layout = HollowKnightMainScreen.Layout;
        // Other values start from the game's own light, or what the old ones changed would stay (#189).
        if (Differs(layout)) { GiveBack(); Remember(layout); }
        bool tick = (scan++ % 20) == 0;
        if (layout.killIdleGlow == 1 && tick) Hide("Idle Glow");
        // The ring: the Knight's own ring-shaped light sprites.
        if (layout.killDonut == 1 && tick) { Hide("white_light_donut"); Hide("white_light_donut2"); }
        ApplyDarkness(layout, tick);

        if (heroLight == null)
        {
            changed = false;
            GameObject go = GameObject.FindGameObjectWithTag("HeroLightMain");
            if (go == null) return;
            heroLight = go.transform;
        }
        // haloAlpha below 0 leaves the game's own light alone.
        if (layout.haloSolid != 1 && layout.haloAlpha < 0f) return;
        var renderer = heroLight.GetComponent<SpriteRenderer>();
        if (renderer == null) return;
        if (!changed)
        {
            baseScale = heroLight.localScale; baseSprite = renderer.sprite; baseColor = renderer.color;
            changed = true;
        }
        Color color = renderer.color;
        if (layout.haloSolid == 1)
        {
            if (glowSprite == null) glowSprite = MakeGlowSprite(256);
            if (renderer.sprite != glowSprite) renderer.sprite = glowSprite;
            color.a = Mathf.Clamp01(layout.haloAlpha >= 0f ? layout.haloAlpha : 0.5f);
            heroLight.localScale = Vector3.one * Mathf.Max(0.01f, layout.haloScale);
        }
        else
        {
            color.a = Mathf.Clamp01(layout.haloAlpha);
            heroLight.localScale = baseScale * Mathf.Max(0.01f, layout.haloScale);
        }
        renderer.color = color;
    }

    static bool Differs(HKLayout layout) =>
        layout.killIdleGlow != idleGlow || layout.killDonut != donut || layout.killDarkness != darkness ||
        layout.haloSolid != solid || !layout.haloAlpha.Equals(alpha) || !layout.haloScale.Equals(scale);

    static void Remember(HKLayout layout)
    {
        idleGlow = layout.killIdleGlow; donut = layout.killDonut; darkness = layout.killDarkness;
        solid = layout.haloSolid; alpha = layout.haloAlpha; scale = layout.haloScale;
    }

    /// <summary>The game's own light again; does nothing when nothing was changed.</summary>
    internal static void GiveBack()
    {
        scan = 0;   // the next Apply looks at once
        for (int i = hidden.Count - 1; i >= 0; i--)
        {
            GameObject go = hidden[i];
            hidden.RemoveAt(i);
            if (go != null) go.SetActive(true);
        }
        if (darknessHidden)
        {
            darknessHidden = false;
            if (darknessCam != null) darknessCam.enabled = true;
        }
        if (!changed) return;
        changed = false;
        var renderer = heroLight != null ? heroLight.GetComponent<SpriteRenderer>() : null;
        if (renderer == null) return;
        renderer.sprite = baseSprite;
        renderer.color = baseColor;
        heroLight.localScale = baseScale;
    }

    // Find sees active objects only, so what is found here is on.
    static void Hide(string name)
    {
        GameObject go = GameObject.Find(name);
        if (go == null) return;
        go.SetActive(false);
        hidden.RemoveAll(old => old == null);   // gone with an earlier Knight
        if (!hidden.Contains(go)) hidden.Add(go);
    }

    // The "lit bubble" of dark rooms: a black overlay masked by the hero light, drawn by its own camera.
    static void ApplyDarkness(HKLayout layout, bool tick)
    {
        if (darknessCam == null && !darkSearched && tick)
        {
            GameObject go = GameObject.Find("Darkness Camera");
            if (go != null) darknessCam = go.GetComponent<Camera>();
            else if (++darkTries >= 30) darkSearched = true;   // it does not exist: stop looking
        }
        if (darknessCam == null) return;
        // Only what we switched off is switched on again.
        if (layout.killDarkness == 1)
        {
            if (!darknessCam.enabled) return;
            darknessCam.enabled = false;
            darknessHidden = true;
        }
        else if (darknessHidden)
        {
            darknessCam.enabled = true;
            darknessHidden = false;
        }
    }

    static Sprite MakeGlowSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float c = (size - 1) / 2f;
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x - c) / c, dy = (y - c) / c;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d); a = a * a * a;   // gentle cubic falloff -> soft glow, no hard ring
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }
}
