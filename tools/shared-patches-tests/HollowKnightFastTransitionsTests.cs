using Native = ModsRuntimeNativeModel;
using Features = ModsRuntimeNativeModel.HollowKnightGameplayFeatures;
using Xunit;

namespace SharedPatches.Tests;

// The real FAST TRANSITIONS and GAME SPEED bodies of Hollow Knight, and the fade wait that only it has (#174).
[Collection("Mods runtime native model")]
public sealed class HollowKnightFastTransitionsTests : FastTransitionsContract
{
    readonly Native.HollowKnightSpeedCheat cheat = new();

    protected override void SelectSpeed(float speed) => cheat.Select(speed);
    protected override void SpeedTick() => cheat.Tick();
    protected override void TransitionTick(Native.GameManager manager, bool row) => Features.TransitionTick(manager, row);

    public override void Dispose()
    {
        Features.RestoreAll();
        base.Dispose();
    }

    // As the game's room change: half a second, counted frame by frame.
    static int FramesOfTheFade()
    {
        int frames = 0;
        for (float left = 0.5f; left > 0f; frames++) left -= Features.FadeDelta();
        return frames;
    }

    [Fact]
    public void WithTheRowOffAFrameCountsForItsRealTime()
    {
        Features.TransitionTick(game, false);
        Assert.Equal(Frame, Features.FadeDelta());
        Assert.Equal(32, FramesOfTheFade());
    }

    [Fact]
    public void WithTheRowOnTheWaitIsShorter()
    {
        Features.TransitionTick(game, true);
        Assert.Equal(Frame * 2.5f, Features.FadeDelta());
        Assert.Equal(13, FramesOfTheFade());
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void TheWaitIsPlainAgainAfterTheRowGoesOffAndAfterRestoreAll(bool restoreAll)
    {
        Features.TransitionTick(game, true);
        Assert.NotEqual(Frame, Features.FadeDelta());
        if (restoreAll) Features.RestoreAll(); else Features.TransitionTick(game, false);
        Assert.Equal(Frame, Features.FadeDelta());
    }
}
