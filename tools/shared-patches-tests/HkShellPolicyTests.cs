using HollowKnightPatches.Lower;
using Xunit;

public sealed class HkShellPolicyTests
{
    [Theory]
    // companionOn, popupAny, hudFaded, paused, expected
    [InlineData(true, false, false, false, true)]
    [InlineData(false, false, false, false, false)]   // companion display off: pages hidden
    [InlineData(true, true, false, false, false)]     // popup owns the panel
    [InlineData(true, false, true, false, false)]     // cutscene / lore tablet faded the HUD
    [InlineData(true, false, true, true, true)]       // pause keeps the shell (title card) up
    public void Visibility_follows_companion_popups_and_gameplay_fades(
        bool companionOn, bool popupAny, bool hudFaded, bool paused, bool expected)
    {
        Assert.Equal(expected, HkShellPolicy.Visible(companionOn, popupAny, hudFaded, paused));
    }

    [Fact]
    public void Idle_waits_for_the_grace_period_only_after_gameplay_was_seen()
    {
        Assert.False(HkShellPolicy.Idle(true, true, -1f, 10f, 0.75f));
        Assert.True(HkShellPolicy.Idle(false, false, 9.9f, 10f, 0.75f));   // title before any gameplay
        Assert.False(HkShellPolicy.Idle(false, true, 9.5f, 10f, 0.75f));   // scene load: still in grace
        Assert.True(HkShellPolicy.Idle(false, true, 9.0f, 10f, 0.75f));
    }

    [Fact]
    public void Hud_anchor_puts_the_hud_top_left_corner_on_the_band_corner()
    {
        // Height-limited HUD (4 wide, 2 tall) in a 4:1 band: half height 1, half width 4.
        HkShellPolicy.HudAnchor(-2f, 1f, 1f, 4f, out float cx, out float cy);
        Assert.Equal(2f, cx, 3);   // view spans -2..6: the HUD's left edge is the view's left edge
        Assert.Equal(0f, cy, 3);
        // Width-limited HUD (4 wide, 1 tall) in a 1:1 band: half height 2, half width 2.
        HkShellPolicy.HudAnchor(-2f, 0.5f, 2f, 2f, out cx, out cy);
        Assert.Equal(0f, cx, 3);
        Assert.Equal(-1.5f, cy, 3); // view spans -3.5..0.5: the HUD's top edge is the view's top edge
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]   // #266: a white box
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void The_map_surface_never_shows_without_its_texture(bool wanted, bool texture, bool shown)
    {
        Assert.Equal(shown, HkShellPolicy.MapPicture(wanted, texture));
    }

    [Fact]
    public void Hud_band_converts_header_space_to_bottom_panel_pixels()
    {
        Assert.True(HkShellPolicy.HudBand(1240f, 1080f, 1000f, 200f, 2480f, 2160f, 10f, 0.62f, 0.62f,
            out float x, out float y, out float w, out float h));
        Assert.Equal(20f, x); Assert.Equal(20f, y);
        Assert.Equal(1240f, w, 3); Assert.Equal(228f, h, 3);

        Assert.False(HkShellPolicy.HudBand(0f, 1080f, 1000f, 200f, 2480f, 2160f, 10f, 0.62f, 0.62f,
            out _, out _, out _, out _));
        Assert.False(HkShellPolicy.HudBand(1240f, 1080f, 1000f, 0f, 2480f, 2160f, 10f, 0.62f, 0.62f,
            out _, out _, out _, out _));
        // A narrow header keeps its side padding rather than the 62% share.
        Assert.True(HkShellPolicy.HudBand(1240f, 1080f, 30f, 200f, 1240f, 1080f, 10f, 0.62f, 0.62f,
            out _, out _, out float narrow, out _));
        Assert.Equal(10f, narrow, 3);
    }

    [Fact]
    public void Hud_band_with_silksong_geometry_matches_its_capture_rect()
    {
        // Silksong's DsHudView: pad 6, width min(header - 2 pad, 74%), height header - pad.
        Assert.True(HkShellPolicy.HudBand(1240f, 1080f, 1240f, 240f, 1240f, 1080f, 6f, 0.74f, 1f,
            out float x, out float y, out float w, out float h));
        Assert.Equal(6f, x); Assert.Equal(6f, y);
        Assert.Equal(1240f * 0.74f, w, 3); Assert.Equal(234f, h, 3);
    }
}
