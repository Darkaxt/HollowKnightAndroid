using Native = ModsRuntimeNativeModel;
using State = ModsRuntimeNativeModel.GlobalEnums.GameState;
using Xunit;

namespace SharedPatches.Tests;

// FAST TRANSITIONS together with GAME SPEED (#179), the same for both games: each game runs these with its own
// bodies, in the order of its frame (the speed first, then the room change).
public abstract class FastTransitionsContract : IDisposable
{
    protected const float Frame = 1f / 64f;
    protected readonly Native.GameManager game = new();

    protected abstract void SelectSpeed(float speed);
    protected abstract void SpeedTick();
    protected abstract void TransitionTick(Native.GameManager manager, bool row);

    protected FastTransitionsContract() => Reset(Frame);
    public virtual void Dispose() => Reset(0f);

    void Reset(float frame)
    {
        TransitionTick(null, false);
        SelectSpeed(1f);
        TimeManager.TimeScale = 1f;
        Native.Time.unscaledDeltaTime = frame;
    }

    static float Scale => Native.Time.timeScale;

    void Tick(bool row)
    {
        SpeedTick();
        TransitionTick(game, row);
    }

    void EnterRoomChange(bool row) { game.IsInSceneTransition = true; Tick(row); }

    void WalkIn(bool row)
    {
        game.IsInSceneTransition = false;
        game.gameState = State.ENTERING_LEVEL;
        Tick(row);
    }

    void HaveControl(bool row) { game.gameState = State.PLAYING; Tick(row); }

    [Theory]
    [InlineData(0.5f, true)] [InlineData(0.75f, true)] [InlineData(1f, true)] [InlineData(1.5f, true)] [InlineData(2f, true)]
    [InlineData(0.5f, false)] [InlineData(0.75f, false)] [InlineData(1f, false)] [InlineData(1.5f, false)] [InlineData(2f, false)]
    public void ARoomChangeIsFastWithTheRowOnAndReturnsToTheSelectedSpeed(float speed, bool row)
    {
        float during = row ? 2.5f : speed;
        SelectSpeed(speed);
        Tick(row);
        Assert.Equal(speed, Scale);
        for (int change = 0; change < 2; change++)
        {
            EnterRoomChange(row);
            Assert.Equal(during, Scale);
            Tick(row);
            Assert.Equal(during, Scale);
            WalkIn(row);
            Assert.Equal(during, Scale);
            HaveControl(row);
            Assert.Equal(speed, Scale);
            Tick(row);
            Assert.Equal(speed, Scale);
        }
        SelectSpeed(1f);
        Assert.Equal(1f, Scale);
    }

    [Theory]
    [InlineData(0.5f, 0f)] [InlineData(0.5f, 0.25f)] [InlineData(0.5f, 0.5f)]
    [InlineData(1f, 0f)] [InlineData(1f, 0.25f)]
    [InlineData(2f, 0f)] [InlineData(2f, 0.25f)]
    public void APauseOrAHitInTheMiddleKeepsTheScaleOfTheGame(float speed, float stop)
    {
        SelectSpeed(speed);
        Tick(true);
        EnterRoomChange(true);
        TimeManager.TimeScale = stop;
        Tick(true);
        Tick(true);
        Assert.Equal(stop, Scale);
        TimeManager.TimeScale = 1f;
        Tick(true);
        Assert.Equal(2.5f, Scale);
        WalkIn(true);
        HaveControl(true);
        Assert.Equal(speed, Scale);
    }

    [Theory]
    [InlineData(0f)] [InlineData(0.25f)]
    public void AChangeThatEndsDuringAPauseOrAHitLeavesTheScaleOfTheGame(float stop)
    {
        SelectSpeed(1.5f);
        Tick(true);
        EnterRoomChange(true);
        WalkIn(true);
        TimeManager.TimeScale = stop;
        HaveControl(true);
        Assert.Equal(stop, Scale);
        TimeManager.TimeScale = 1f;
        Tick(true);
        Assert.Equal(1.5f, Scale);
    }

    [Theory]
    [InlineData(1f, 1.5f)] [InlineData(0.5f, 2f)] [InlineData(2f, 0.75f)] [InlineData(2f, 1f)]
    public void ASpeedSelectedInTheMiddleHoldsAfterTheChange(float before, float after)
    {
        SelectSpeed(before);
        Tick(true);
        EnterRoomChange(true);
        SelectSpeed(after);
        Tick(true);
        Assert.Equal(2.5f, Scale);
        WalkIn(true);
        HaveControl(true);
        Assert.Equal(after, Scale);
        SelectSpeed(1f);
        Assert.Equal(1f, Scale);
    }

    [Theory]
    [InlineData(0.5f)] [InlineData(1f)] [InlineData(2f)]
    public void TheGameWritingNormalSpeedInTheMiddleDoesNotEndIt(float speed)
    {
        SelectSpeed(speed);
        Tick(true);
        EnterRoomChange(true);
        TimeManager.TimeScale = 1f;
        Assert.Equal(1f, Scale);
        Tick(true);
        Assert.Equal(2.5f, Scale);
        WalkIn(true);
        HaveControl(true);
        Assert.Equal(speed, Scale);
    }

    [Theory]
    [InlineData(0.5f)] [InlineData(1f)] [InlineData(2f)]
    public void TheRowSwitchedOffInTheMiddleReturnsToTheSelectedSpeed(float speed)
    {
        SelectSpeed(speed);
        Tick(true);
        EnterRoomChange(true);
        Tick(false);
        Assert.Equal(speed, Scale);
    }

    [Fact]
    public void WalkingInWithoutARoomChangeKeepsTheNormalSpeed()
    {
        WalkIn(true);
        Assert.Equal(1f, Scale);
    }
}
