using Native = ModsRuntimeNativeModel;
using Features = ModsRuntimeNativeModel.SilksongGameplayFeatures;
using Xunit;

namespace SharedPatches.Tests;

// The real FAST TRANSITIONS and GAME SPEED bodies of Silksong. Its fade counts game time, so the speed shortens it.
[Collection("Mods runtime native model")]
public sealed class SilksongFastTransitionsTests : FastTransitionsContract
{
    readonly Native.SilksongSpeedCheat cheat = new();

    protected override void SelectSpeed(float speed) => cheat.Select(speed);
    protected override void SpeedTick() => cheat.Tick();
    protected override void TransitionTick(Native.GameManager manager, bool row) => Features.TransitionTick(manager, row);
}
