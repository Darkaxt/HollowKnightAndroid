using DualSouls.DualScreen;
using Xunit;

public sealed class SurfaceSettlingTests
{
    const float Frame = 1f / 64f;

    static int FramesUntilSettled(SurfaceSettling settling, long generation)
    {
        for (int frame = 1; frame <= 1000; frame++)
            if (settling.Observe(true, generation, Frame)) return frame;
        return -1;
    }

    [Fact]
    public void AStableSurfaceIsSettledAfterExactlyTenFrames()
    {
        Assert.Equal(10, FramesUntilSettled(new SurfaceSettling(), 7));
    }

    [Fact]
    public void WaitingForTheSurfaceDoesNotCount()
    {
        var settling = new SurfaceSettling();
        for (int i = 0; i < 50; i++) Assert.False(settling.Observe(false, 0, Frame));
        Assert.Equal(10, FramesUntilSettled(settling, 1));
    }

    [Fact]
    public void AReplacementOnFrameNineStartsTheCountAgain()
    {
        var settling = new SurfaceSettling();
        for (int i = 0; i < 8; i++) Assert.False(settling.Observe(true, 1, Frame));
        Assert.Equal(10, FramesUntilSettled(settling, 2));
    }

    [Fact]
    public void ALostSurfaceStartsTheCountAgain()
    {
        var settling = new SurfaceSettling();
        for (int i = 0; i < 5; i++) Assert.False(settling.Observe(true, 1, Frame));
        Assert.False(settling.Observe(false, 1, Frame));
        Assert.Equal(10, FramesUntilSettled(settling, 1));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ASurfaceThatIsNeverStableExpiresWithinTheLimit(bool ready)
    {
        var settling = new SurfaceSettling();
        int frames = 0;
        while (!settling.Expired)
        {
            Assert.False(settling.Observe(ready, frames, Frame));
            Assert.True(++frames < 1000);
        }
        Assert.InRange(frames * Frame, SurfaceSettling.Limit, SurfaceSettling.Limit + 2 * Frame);
        Assert.False(settling.Observe(true, 1, Frame));
    }

    [Fact]
    public void ALongFrameCountsForATenthOfASecond()
    {
        var settling = new SurfaceSettling();
        for (int i = 0; i < 40; i++) settling.Observe(false, 0, 3f);
        Assert.False(settling.Expired);
        Assert.Equal(10, FramesUntilSettled(settling, 1));
    }
}
