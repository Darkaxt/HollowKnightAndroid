using System;
using System.Collections.Generic;
using DualSouls.DualScreen;
using Xunit;

public sealed class DirectDisplayFaultTests
{
    [Theory]
    [InlineData("presentation:true")]
    [InlineData("content:true")]
    [InlineData("touch:true")]
    public void ActivationFailureRollsBackEveryLayerAndSameStateCanRetry(string failedStep)
    {
        var rig = new FaultRig();
        rig.Host.AttachContent(rig.Content);
        rig.Host.SetDisplayPresent(true);
        rig.Events.Clear();
        rig.FailStep = failedStep;

        var failure = Assert.Throws<InvalidOperationException>(
            () => rig.Host.SetPresentationReady(true, 1240f, 1080f));

        Assert.Equal("fault:" + failedStep, failure.Message);
        Assert.False(rig.Host.IsActive);
        Assert.Equal(ExpectedActivationFailure(failedStep), rig.Events);

        rig.FailStep = null;
        rig.Events.Clear();
        rig.Host.SetPresentationReady(true, 1240f, 1080f);

        Assert.True(rig.Host.IsActive);
        Assert.Equal(
            new[] { "presentation:true", "content:true", "touch:true" },
            rig.Events);
    }

    [Theory]
    [InlineData("touch:false", "pause")]
    [InlineData("content:false", "presence")]
    [InlineData("presentation:false", "readiness")]
    public void DeactivationFailureAttemptsEveryLayerAndSameStateCanRetry(
        string failedStep,
        string stateSetter)
    {
        var rig = FaultRig.CreateActiveWithContent();
        rig.Events.Clear();
        rig.FailStep = failedStep;
        Action transition = DeactivationTransition(rig.Host, stateSetter);

        var failure = Assert.Throws<InvalidOperationException>(transition);

        Assert.Equal("fault:" + failedStep, failure.Message);
        Assert.True(rig.Host.IsActive);
        Assert.Equal(
            new[] { "touch:false", "content:false", "presentation:false" },
            rig.Events);

        rig.FailStep = null;
        rig.Events.Clear();
        transition();

        Assert.False(rig.Host.IsActive);
        Assert.Equal(
            new[] { "touch:false", "content:false", "presentation:false" },
            rig.Events);
    }

    [Fact]
    public void ProductDisableFailureCanRetryTheSameDesiredValue()
    {
        var rig = FaultRig.CreateActiveWithContent();
        rig.Events.Clear();
        rig.FailStep = "content:false";

        Assert.Throws<InvalidOperationException>(() => rig.Host.SetEnabled(false));
        Assert.False(rig.Host.IsEnabled);
        Assert.True(rig.Host.IsActive);

        rig.FailStep = null;
        rig.Events.Clear();
        rig.Host.SetEnabled(false);

        Assert.False(rig.Host.IsActive);
        Assert.Equal(
            new[] { "touch:false", "content:false", "presentation:false" },
            rig.Events);
    }

    [Fact]
    public void RecoveredContentDeactivationCommitsHostInactiveState()
    {
        var rig = FaultRig.CreateActiveWithContent();
        rig.FailStep = "content:false";
        Assert.Throws<InvalidOperationException>(() => rig.Host.SetPaused(true));
        Assert.True(rig.Host.IsActive);

        // The content owner completed its independent restoration retry.
        rig.FailStep = null;
        rig.Events.Clear();
        rig.Host.AcknowledgeContentInactiveAndReconcile();

        Assert.False(rig.Host.IsActive);
        Assert.Equal(
            new[] { "touch:false", "content:false", "presentation:false" },
            rig.Events);
    }

    [Fact]
    public void RecoveredContentDeactivationReactivatesIfDesiredStateResumed()
    {
        var rig = FaultRig.CreateActiveWithContent();
        rig.FailStep = "content:false";
        Assert.Throws<InvalidOperationException>(() => rig.Host.SetPaused(true));
        Assert.Throws<InvalidOperationException>(() => rig.Host.SetPaused(false));
        Assert.Equal(2, rig.ActivationRequests);
        rig.Host.SetPresentationReady(true, 1240f, 1080f);
        Assert.True(rig.Host.IsActive);

        rig.FailStep = null;
        rig.Events.Clear();
        rig.Host.AcknowledgeContentInactiveAndReconcile();

        Assert.True(rig.Host.IsActive);
        Assert.Equal(
            new[] { "presentation:true", "content:true", "touch:true" },
            rig.Events);
    }

    [Fact]
    public void SynchronousActivationRequestFailureRearmsThePresenceGeneration()
    {
        var rig = new FaultRig { FailStep = "activation:request" };

        var failure = Assert.Throws<InvalidOperationException>(
            () => rig.Host.SetDisplayPresent(true));

        Assert.Equal("fault:activation:request", failure.Message);
        Assert.True(rig.Host.DisplayPresent);
        Assert.Equal(1, rig.ActivationRequests);

        rig.FailStep = null;
        rig.Events.Clear();
        rig.Now = DirectDisplayHost.RetryGap;
        rig.Host.SetDisplayPresent(true);

        Assert.Equal(2, rig.ActivationRequests);
        Assert.Equal(new[] { "activation:request" }, rig.Events);
    }

    [Fact]
    public void GeometryFailureDoesNotCommitAndSamePublicationCanRetry()
    {
        var rig = new FaultRig();
        rig.Host.AttachContent(rig.Content);
        rig.Host.SetDisplayPresent(true);
        rig.Events.Clear();
        rig.FailStep = "content:geometry";

        Assert.Throws<InvalidOperationException>(
            () => rig.Host.SetPresentationReady(true, 1240f, 1080f));

        Assert.False(rig.Host.PresentationReady);
        Assert.False(rig.Host.IsActive);
        Assert.Equal(1, rig.Content.GeometryCalls);

        rig.FailStep = null;
        rig.Events.Clear();
        rig.Host.SetPresentationReady(true, 1240f, 1080f);

        Assert.True(rig.Host.PresentationReady);
        Assert.True(rig.Host.IsActive);
        Assert.Equal(2, rig.Content.GeometryCalls);
        Assert.Equal(
            new[]
            {
                "content:geometry",
                "presentation:true",
                "content:true",
                "touch:true",
            },
            rig.Events);
    }

    [Fact]
    public void FailedLateAttachmentDoesNotTakeOwnership()
    {
        var rig = FaultRig.CreateActiveWithoutContent();
        var failedContent = rig.CreateContent();
        rig.Events.Clear();
        rig.FailStep = "content:geometry";

        Assert.Throws<InvalidOperationException>(
            () => rig.Host.AttachContent(failedContent));

        Assert.True(rig.Host.IsActive);
        Assert.Equal(0, failedContent.DisposeCount);

        rig.FailStep = null;
        rig.Events.Clear();
        var healthyContent = rig.CreateContent();
        rig.Host.AttachContent(healthyContent);
        rig.Host.Dispose();

        Assert.Equal(0, failedContent.DisposeCount);
        Assert.Equal(1, healthyContent.DisposeCount);
    }

    [Theory]
    [InlineData("touch:false")]
    [InlineData("content:false")]
    [InlineData("presentation:false")]
    [InlineData("content:dispose")]
    public void DisposeRunsEveryLaterCleanupAfterAnEarlierFailure(string failedStep)
    {
        var rig = FaultRig.CreateActiveWithContent();
        rig.Events.Clear();
        rig.FailStep = failedStep;

        Assert.Throws<InvalidOperationException>(() => rig.Host.Dispose());

        Assert.True(rig.Host.IsDisposed);
        Assert.Equal(
            new[]
            {
                "touch:false",
                "content:false",
                "presentation:false",
                "content:dispose",
                "presentation:release",
            },
            rig.Events);

        int eventCount = rig.Events.Count;
        rig.Host.Dispose();
        Assert.Equal(eventCount, rig.Events.Count);
    }

    [Fact]
    public void ACaptureThatFailsAtTheStartIsTriedAgainWithoutAToggle()
    {
        var rig = new FaultRig();
        rig.Host.AttachContent(rig.Content);
        rig.Host.SetDisplayPresent(true);
        rig.FailStep = "touch:true";
        Assert.Throws<InvalidOperationException>(() => rig.Host.SetPresentationReady(true, 1240f, 1080f));

        Assert.Throws<InvalidOperationException>(() => rig.Host.Tick(10f));
        rig.FailStep = null;
        rig.Events.Clear();
        rig.Host.Tick(10.9f);
        Assert.Empty(rig.Events);
        rig.Host.Tick(11f);

        Assert.True(rig.Host.IsActive);
        Assert.Equal(new[] { "presentation:true", "content:true", "touch:true" }, rig.Events);
    }

    [Fact]
    public void ACaptureLostDuringPlayDropsReadinessAndPollsEveryFrame()
    {
        bool ready = true;
        int polls = 0, invalidations = 0, activations = 0;
        var events = new List<string>();
        var host = new DirectDisplayHost(
            requestActivation: () => activations++,
            setPresentationVisible: v => events.Add("presentation:" + v),
            setTouchFenceActive: v => events.Add("touch:" + v),
            releasePresentation: () => events.Add("release"),
            isSurfaceSettled: () => { polls++; return ready; },
            invalidatePresentation: () => invalidations++);
        host.SetDisplayPresent(true);
        host.SetPresentationReady(true, 1240f, 1080f);
        events.Clear();

        Assert.True(host.Tick(1f));
        Assert.True(polls >= 1);
        Assert.Equal(0, invalidations);
        Assert.Equal(1, activations);

        // Surface/capture lost during play: cameras go off immediately and re-settling starts (#170, #190).
        ready = false;
        Assert.False(host.Tick(2f));
        Assert.False(host.IsActive);
        Assert.False(host.PresentationReady);
        Assert.Equal(1, invalidations);
        Assert.Equal(2, activations);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("pause")]
    [InlineData("presence")]
    public void ALowerScreenThatIsNotWantedNeverCapturesAgain(string reason)
    {
        // The content fails to restore, so the host still counts as active.
        var rig = FaultRig.CreateActiveWithContent();
        rig.FailStep = "content:false";
        Action off = reason == "disabled" ? () => rig.Host.SetEnabled(false) : DeactivationTransition(rig.Host, reason);
        Assert.Throws<InvalidOperationException>(off);
        Assert.True(rig.Host.IsActive);
        Assert.False(rig.Host.ShouldBeActive);
        rig.Events.Clear();

        rig.Host.Tick(10f);
        rig.Host.Tick(20f);

        Assert.Empty(rig.Events);
    }

    [Fact]
    public void AnAttemptThatFailsIsMadeAgainAfterTheGapWithoutAnyOtherEvent()
    {
        var rig = new FaultRig();
        rig.Host.AttachContent(rig.Content);
        rig.Host.SetDisplayPresent(true);
        Assert.Equal(1, rig.ActivationRequests);

        rig.Now = 5f;
        rig.Host.Tick(rig.Now);
        Assert.Equal(1, rig.ActivationRequests);   // the first attempt still runs

        rig.Host.SetPresentationReady(false);
        rig.Host.Tick(rig.Now);
        rig.Now = 5.9f;
        rig.Host.Tick(rig.Now);
        Assert.Equal(1, rig.ActivationRequests);
        rig.Now = 6f;
        rig.Host.Tick(rig.Now);
        Assert.Equal(2, rig.ActivationRequests);
        rig.Now = 20f;
        rig.Host.Tick(rig.Now);
        Assert.Equal(2, rig.ActivationRequests);

        rig.Host.SetPresentationReady(true, 1240f, 1080f);
        rig.Host.Tick(rig.Now);
        Assert.True(rig.Host.IsActive);
        Assert.Equal(2, rig.ActivationRequests);
    }

    [Fact]
    public void AskingEveryFrameKeepsTheGapToo()
    {
        // Silksong publishes the switch on every frame instead of using the recovery.
        var rig = new FaultRig();
        rig.Host.SetDisplayPresent(true);
        rig.Host.SetPresentationReady(false);
        for (int frame = 0; frame < 60; frame++) { rig.Now = frame / 64f; rig.Host.SetEnabled(true); }
        rig.Host.SetDisplayPresent(true);
        Assert.Equal(1, rig.ActivationRequests);
        rig.Now = 1f;
        rig.Host.SetEnabled(true);
        Assert.Equal(2, rig.ActivationRequests);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("paused")]
    [InlineData("absent")]
    [InlineData("disposed")]
    public void ALowerScreenThatFailedAndIsNotWantedIsNotStarted(string reason)
    {
        var rig = new FaultRig();
        rig.Host.SetDisplayPresent(true);
        rig.Host.SetPresentationReady(false);
        if (reason == "disabled") rig.Host.SetEnabled(false);
        else if (reason == "paused") rig.Host.SetPaused(true);
        else if (reason == "absent") rig.Host.SetDisplayPresent(false);
        else rig.Host.Dispose();

        for (rig.Now = 0f; rig.Now < 10f; rig.Now += 0.5f) rig.Host.Tick(rig.Now);
        Assert.Equal(1, rig.ActivationRequests);

        if (reason == "disposed") return;
        if (reason == "disabled") rig.Host.SetEnabled(true);
        else if (reason == "paused") rig.Host.SetPaused(false);
        else rig.Host.SetDisplayPresent(true);
        Assert.Equal(2, rig.ActivationRequests);
    }

    [Fact]
    public void ASurfaceLostAfterItWasReadyStartsAgainAtOnce()
    {
        var rig = FaultRig.CreateActiveWithContent();
        rig.Host.SetPresentationReady(false);
        rig.Host.SetDisplayPresent(true);
        Assert.Equal(2, rig.ActivationRequests);
    }

    [Fact]
    public void ARequestOrAPublicationThatThrowsEndsTheAttemptAndKeepsTheGap()
    {
        var rig = new FaultRig { FailStep = "activation:request" };
        rig.Host.AttachContent(rig.Content);
        Assert.Throws<InvalidOperationException>(() => rig.Host.SetDisplayPresent(true));
        rig.Host.Tick(rig.Now);
        Assert.Equal(1, rig.ActivationRequests);

        rig.FailStep = "content:geometry";
        rig.Now = 1f;
        rig.Host.Tick(rig.Now);
        Assert.Equal(2, rig.ActivationRequests);
        Assert.Throws<InvalidOperationException>(() => rig.Host.SetPresentationReady(true, 1240f, 1080f));
        rig.Host.Tick(rig.Now);
        Assert.Equal(2, rig.ActivationRequests);

        rig.FailStep = null;
        rig.Now = 2f;
        rig.Host.Tick(rig.Now);
        Assert.Equal(3, rig.ActivationRequests);
        rig.Host.SetPresentationReady(true, 1240f, 1080f);
        Assert.True(rig.Host.IsActive);
    }

    [Fact]
    public void EveryAttemptHasItsOwnNumber()
    {
        // The display goes and comes back while the first attempt still runs.
        var rig = new FaultRig();
        rig.Host.SetDisplayPresent(true);
        int first = rig.Host.ActivationAttempt;
        rig.Host.SetDisplayPresent(false);
        rig.Host.SetDisplayPresent(true);
        Assert.NotEqual(first, rig.Host.ActivationAttempt);
        Assert.Equal(2, rig.ActivationRequests);
    }

    static IReadOnlyList<string> ExpectedActivationFailure(string failedStep)
    {
        var expected = new List<string> { "content:geometry" };
        foreach (var step in new[] { "presentation:true", "content:true", "touch:true" })
        {
            expected.Add(step);
            if (step == failedStep) break;
        }
        expected.Add("touch:false");
        expected.Add("content:false");
        expected.Add("presentation:false");
        return expected;
    }

    static Action DeactivationTransition(DirectDisplayHost host, string stateSetter)
    {
        switch (stateSetter)
        {
            case "pause": return () => host.SetPaused(true);
            case "presence": return () => host.SetDisplayPresent(false);
            case "readiness": return () => host.SetPresentationReady(false);
            default: throw new ArgumentOutOfRangeException(nameof(stateSetter));
        }
    }

    sealed class FaultRig
    {
        public readonly List<string> Events = new List<string>();
        public readonly DirectDisplayHost Host;
        public readonly FaultContent Content;

        public string FailStep { get; set; }
        public float Now { get; set; }
        public int ActivationRequests { get; private set; }

        public FaultRig()
        {
            Content = CreateContent();
            Host = new DirectDisplayHost(
                requestActivation: () =>
                {
                    ActivationRequests++;
                    Step("activation:request");
                },
                setPresentationVisible: active => Step("presentation:" + Lower(active)),
                setTouchFenceActive: active => Step("touch:" + Lower(active)),
                releasePresentation: () => Step("presentation:release"),
                clock: () => Now);
        }

        public static FaultRig CreateActiveWithContent()
        {
            var rig = new FaultRig();
            rig.Host.AttachContent(rig.Content);
            rig.Host.SetDisplayPresent(true);
            rig.Host.SetPresentationReady(true, 1240f, 1080f);
            Assert.True(rig.Host.IsActive);
            return rig;
        }

        public static FaultRig CreateActiveWithoutContent()
        {
            var rig = new FaultRig();
            rig.Host.SetDisplayPresent(true);
            rig.Host.SetPresentationReady(true, 1240f, 1080f);
            Assert.True(rig.Host.IsActive);
            return rig;
        }

        public FaultContent CreateContent()
        {
            return new FaultContent(this);
        }

        public void Step(string step)
        {
            Events.Add(step);
            if (FailStep == step)
                throw new InvalidOperationException("fault:" + step);
        }

        static string Lower(bool value) => value ? "true" : "false";
    }

    sealed class FaultContent : IDirectDisplayContent
    {
        readonly FaultRig _rig;

        public int GeometryCalls { get; private set; }
        public int DisposeCount { get; private set; }

        public FaultContent(FaultRig rig)
        {
            _rig = rig;
        }

        public void SetTransportActive(bool active)
        {
            _rig.Step("content:" + (active ? "true" : "false"));
        }

        public void OnPanelGeometry(float width, float height)
        {
            GeometryCalls++;
            _rig.Step("content:geometry");
        }

        public void Dispose()
        {
            DisposeCount++;
            _rig.Step("content:dispose");
        }
    }
}
