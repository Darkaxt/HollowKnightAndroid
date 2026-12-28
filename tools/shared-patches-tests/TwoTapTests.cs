using DualSouls.Controllers;
using Xunit;
using static DualSouls.Controllers.TwoTap;

namespace SharedPatches.Tests;

public sealed class TwoTapTests
{
    readonly TwoTap _taps = new();

    Result Tap(string page, string item, string selected)
    {
        _taps.Press(page, item);
        return _taps.Release(page, item, selected);
    }

    [Fact]
    public void An_item_the_game_or_the_pad_selected_waits_for_a_first_tap()
    {
        Assert.Equal(Result.Select, Tap("charms", "compass", "compass"));
        Assert.Equal(Result.Confirm, Tap("charms", "compass", "compass"));
    }

    [Fact]
    public void The_cursor_may_still_be_on_its_way_after_the_first_tap()
    {
        Assert.Equal(Result.Select, Tap("charms", "compass", "swarm"));
        _taps.Observe("charms", "swarm");
        _taps.Observe("charms", "between");
        _taps.Observe("charms", "compass");
        Assert.Equal(Result.Confirm, Tap("charms", "compass", "compass"));
    }

    [Fact]
    public void A_second_tap_before_the_cursor_arrives_only_selects()
    {
        Tap("charms", "compass", "swarm");
        Assert.Equal(Result.Select, Tap("charms", "compass", "between"));
    }

    [Fact]
    public void Leaving_the_item_with_the_pad_and_coming_back_starts_over()
    {
        Tap("charms", "compass", "compass");
        _taps.Observe("charms", "swarm");
        Assert.False(_taps.Waiting);
        Assert.Equal(Result.Select, Tap("charms", "compass", "compass"));
    }

    [Fact]
    public void Another_item_starts_over()
    {
        Tap("charms", "compass", "compass");
        Assert.Equal(Result.Select, Tap("charms", "swarm", "compass"));
        Assert.Equal(Result.Confirm, Tap("charms", "swarm", "swarm"));
    }

    [Fact]
    public void Confirming_again_toggles_again()
    {
        Tap("charms", "compass", "compass");
        Assert.Equal(Result.Confirm, Tap("charms", "compass", "compass"));
        Assert.Equal(Result.Confirm, Tap("charms", "compass", "compass"));
    }

    [Theory]
    [InlineData("charms", "swarm")]     // lifted from another item
    [InlineData("charms", null)]        // lifted beside it
    [InlineData("map", "compass")]      // the page turned under the finger
    [InlineData(null, null)]            // while it was turning
    public void Pressed_on_one_and_released_on_another_is_no_tap(string page, string item)
    {
        Tap("charms", "compass", "compass");
        _taps.Press("charms", "compass");
        Assert.Equal(Result.None, _taps.Release(page, item, "compass"));
        Assert.Equal(Result.Select, Tap("charms", "compass", "compass"));
    }

    [Fact]
    public void Pressed_beside_an_item_and_released_on_it_is_no_tap()
    {
        _taps.Press("charms", null);
        Assert.Equal(Result.None, _taps.Release("charms", "compass", "compass"));
    }

    [Fact]
    public void A_drag_or_another_page_forgets_the_first_tap()
    {
        Tap("charms", "compass", "compass");
        _taps.Clear();
        Assert.Equal(Result.Select, Tap("charms", "compass", "compass"));
        _taps.Observe("map", "compass");
        Assert.False(_taps.Waiting);
        Assert.Equal(Result.Select, Tap("charms", "compass", "compass"));
    }
}
