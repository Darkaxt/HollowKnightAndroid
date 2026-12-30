using DualSouls.Controllers;
using Xunit;
using static DualSouls.Controllers.LostPress;

namespace SharedPatches.Tests;

public sealed class LostPressTests
{
    readonly LostPress _press = new();

    [Fact]
    public void A_press_the_game_missed_is_handed_over_once()
    {
        Assert.Equal(Step.Down, _press.Next(Finger.Began, true, false));
        Assert.Equal(Step.Hold, _press.Next(Finger.Held, true, false));
        Assert.Equal(Step.Click, _press.Next(Finger.Ended, true, false));
        Assert.False(_press.Held);
        Assert.Equal(Step.None, _press.Next(Finger.None, true, false));
    }

    [Fact]
    public void A_press_the_game_took_is_left_to_it_until_the_finger_lifts()
    {
        Assert.Equal(Step.None, _press.Next(Finger.Began, true, true));
        // The game may have let go of its press by now; the finger is still not ours.
        Assert.Equal(Step.None, _press.Next(Finger.Held, true, false));
        Assert.Equal(Step.None, _press.Next(Finger.Ended, true, false));
    }

    [Fact]
    public void A_press_the_game_takes_late_is_dropped_without_a_click()
    {
        _press.Next(Finger.Began, true, false);
        Assert.Equal(Step.Drop, _press.Next(Finger.Held, true, true));
        Assert.Equal(Step.None, _press.Next(Finger.Ended, true, true));

        _press.Next(Finger.Began, true, false);
        Assert.Equal(Step.Drop, _press.Next(Finger.Ended, true, true));
    }

    [Fact]
    public void Outside_a_menu_nothing_is_handed_over()
    {
        Assert.Equal(Step.None, _press.Next(Finger.Began, false, false));
        // A menu that opens under the finger does not get its press.
        Assert.Equal(Step.None, _press.Next(Finger.Held, true, false));
        Assert.Equal(Step.None, _press.Next(Finger.Ended, true, false));
    }

    [Theory]
    [InlineData(Finger.Canceled, true)]
    [InlineData(Finger.None, true)]
    [InlineData(Finger.Held, false)]
    [InlineData(Finger.Ended, false)]
    public void A_lost_finger_or_a_closing_menu_never_clicks(Finger finger, bool menuOpen)
    {
        _press.Next(Finger.Began, true, false);
        Assert.Equal(Step.Drop, _press.Next(finger, menuOpen, false));
        Assert.False(_press.Held);
        Assert.Equal(Step.Down, _press.Next(Finger.Began, true, false));
    }
}
