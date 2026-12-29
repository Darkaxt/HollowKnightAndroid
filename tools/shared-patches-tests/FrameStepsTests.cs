using System;
using System.Collections.Generic;
using DualSouls.Mods;
using Xunit;

namespace SharedPatches.Tests;

public sealed class FrameStepsTests
{
    [Fact]
    public void EveryStepRunsOnceInOrderAlsoAfterOneThatFails()
    {
        var ran = new List<string>();
        var log = new List<string>();
        var steps = new FrameSteps(log.Add)
            .Add("first", () => { ran.Add("first"); throw new InvalidOperationException("broken"); })
            .Add("second", () => ran.Add("second"));
        steps.Run();
        steps.Run();
        Assert.Equal(new[] { "first", "second", "first", "second" }, ran);
        string line = Assert.Single(log);
        Assert.Contains("first", line);
        Assert.Contains("broken", line);
    }

    [Fact]
    public void AnotherErrorIsLoggedAtOnceAndTheSameOnlyNowAndThen()
    {
        string text = "a";
        var log = new List<string>();
        var steps = new FrameSteps(log.Add).Add("step", () => throw new InvalidOperationException(text));
        for (int i = 0; i < 600; i++) steps.Run();
        Assert.Single(log);
        steps.Run();
        Assert.Equal(2, log.Count);
        text = "b";
        steps.Run();
        Assert.Equal(3, log.Count);
    }
}
