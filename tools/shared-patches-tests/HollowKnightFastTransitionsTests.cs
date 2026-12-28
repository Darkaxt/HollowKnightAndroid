using System;
using Native = ModsRuntimeNativeModel;
using Features = ModsRuntimeNativeModel.HollowKnightGameplayFeatures;
using State = ModsRuntimeNativeModel.GlobalEnums.GameState;
using Xunit;

namespace SharedPatches.Tests;

// The real FAST TRANSITIONS bodies: the fade wait (#174) and the speed until the hero has walked in.
[Collection("Mods runtime native model")]
public sealed class HollowKnightFastTransitionsTests : IDisposable
{
    const float Frame = 1f / 64f;
    readonly Native.GameManager game = new();

    public HollowKnightFastTransitionsTests() => Reset(Frame);
    public void Dispose() => Reset(0f);

    static void Reset(float frame)
    {
        Features.TransitionTick(null, false);
        Features.RestoreAll();
        Native.Time.timeScale = 1f;
        Native.Time.unscaledDeltaTime = frame;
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

    [Fact]
    public void TheSpeedLastsUntilTheHeroHasWalkedIn()
    {
        game.IsInSceneTransition = true;
        Features.TransitionTick(game, true);
        Assert.Equal(2.5f, Native.Time.timeScale);
        game.IsInSceneTransition = false; game.gameState = State.ENTERING_LEVEL;
        Features.TransitionTick(game, true);
        Assert.Equal(2.5f, Native.Time.timeScale);
        game.gameState = State.PLAYING;
        Features.TransitionTick(game, true);
        Assert.Equal(1f, Native.Time.timeScale);
    }

    [Fact]
    public void WalkingInWithoutARoomChangeKeepsTheNormalSpeed()
    {
        game.gameState = State.ENTERING_LEVEL;
        Features.TransitionTick(game, true);
        Assert.Equal(1f, Native.Time.timeScale);
    }
}
