namespace HollowKnightPatches.Lower
{
    // Unity-free decisions for the HK lower shell (HKDualScreen.Shell.cs applies
    // them). Host tests compile this file directly.
    public static class HkShellPolicy
    {
        /// <summary>The shell shows unless the companion is off, a popup owns the panel,
        /// or gameplay faded the HUD (cutscene, lore tablet). Pause keeps it shown: the
        /// shell itself swaps to the title card.</summary>
        public static bool Visible(bool companionOn, bool popupAny, bool hudFaded, bool paused)
        {
            return companionOn && !popupAny && !(hudFaded && !paused);
        }

        /// <summary>The Map page's surface: only for a map, and never without its texture.</summary>
        public static bool MapPicture(bool mapWanted, bool hasTexture) { return mapWanted && hasTexture; }

        /// <summary>Idle (pages hidden, logo shown) once out of gameplay for the grace period.
        /// Before the first gameplay frame there is nothing to wait for.</summary>
        public static bool Idle(bool inGame, bool everInGame, float idleSince, float now, float grace)
        {
            if (inGame) return false;
            return !everInGame || now - idleSince >= grace;
        }

        /// <summary>Where the HUD camera looks, for a fitted HUD extent and the camera's
        /// half height/half width: the HUD's top-left corner sits on the band's top-left
        /// corner, as Silksong anchors its HUD on the first mask. Centring it instead
        /// splits the spare band width on both sides and leaves the HUD floating mid-header.</summary>
        public static void HudAnchor(float minX, float maxY, float halfH, float halfW,
                                     out float centerX, out float centerY)
        {
            centerX = minX + halfW;
            centerY = maxY - halfH;
        }

        /// <summary>The live HUD's header band, converted from layout units to bottom-panel
        /// pixels (top-left origin). False when the layout or header has no size.</summary>
        public static bool HudBand(float layoutW, float layoutH, float headerW, float headerH,
                                   float panelW, float panelH, float pad, float bandWidth, float bandHeight,
                                   out float x, out float y, out float w, out float h)
        {
            x = y = w = h = 0f;
            if (layoutW <= 0f || layoutH <= 0f || headerW <= 0f || headerH <= 0f) return false;
            float sx = panelW / layoutW, sy = panelH / layoutH;
            float bandW = System.Math.Min(headerW * bandWidth, headerW - 2f * pad);
            float bandH = headerH * bandHeight - pad;
            x = pad * sx; y = pad * sy;
            w = System.Math.Max(1f, bandW * sx); h = System.Math.Max(1f, bandH * sy);
            return true;
        }
    }
}
