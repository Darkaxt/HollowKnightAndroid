using DualSouls.Mods;
using Xunit;

public sealed class TransitionTimerTests
{
    [Fact]
    public void ReportsHowLongTheLastRoomChangeTookAndItsFastestSpeed()
    {
        var timer = new TransitionTimer();
        timer.Note(false, 1f, 1f);
        Assert.Equal("none", timer.ToString());
        timer.Note(true, 1f, 2f);
        timer.Note(true, 2.5f, 2.5f);
        timer.Note(true, 1f, 3f);
        Assert.Equal("none", timer.ToString());
        timer.Note(false, 1f, 3.5f);
        Assert.Equal("1.50s@x2.5", timer.ToString());
        timer.Note(false, 5f, 9f);
        Assert.Equal("1.50s@x2.5", timer.ToString());
    }
}
