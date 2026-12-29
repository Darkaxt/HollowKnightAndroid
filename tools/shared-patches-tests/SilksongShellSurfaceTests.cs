using System.Collections;
using DualSouls.DualScreen;
using SsShellContracts.Engine;
using Xunit;
using static SsShellContracts.FixtureAccess;
namespace SsShellContracts;

// The real bring-up of the lower screen, frame by frame: DirectDisplayPresentation is the same code in both
// games, and the last test runs Silksong's own start around it (#170, #177).
public partial class SilksongShellProductionTests
{
    sealed class Rising : IDisposable
    {
        internal readonly DsPresentation Screen;
        internal readonly IEnumerator Frames;
        internal Rising()
        {
            ResetSurface();
            Display.displays=new[]{new Display(),new Display()};
            Screen=new DsPresentation(new GameObject("surface-test").transform);
            Frames=Screen.Bringup();
            // Up to the single wake-up frame that triggers Presentation creation, then the first settling frame.
            while(Screen.Camera==null)Assert.True(Next());
            Assert.True(Screen.Camera.enabled);Assert.False(Screen.OverlayCamera.enabled);
            Assert.True(Next());
            Assert.False(Screen.Camera.enabled);Assert.False(Screen.OverlayCamera.enabled);
        }
        internal bool Next()
        {
            Time.realtimeSinceStartup+=Time.unscaledDeltaTime;Time.frameCount++;
            return Frames.MoveNext();
        }
        public void Dispose(){Screen.Dispose();ResetSurface();}
    }
    static void ResetSurface()
    {
        DsTouch.CaptureFails=DsTouch.SurfaceMissing=false;DsTouch.Ready=true;
        DsTouch.SurfaceSize=new(1240,1080);Debug.Errors.Clear();
    }

    [Fact]
    public void A_stable_surface_is_ready_on_its_tenth_frame()
    {
        using var rising=new Rising();
        for(int frame=2;frame<10;frame++){Assert.True(rising.Next());Assert.False(rising.Screen.Ready);Assert.False(rising.Screen.Camera.enabled);}
        Assert.False(rising.Next());
        Assert.True(rising.Screen.Ready);Assert.False(rising.Screen.Camera.enabled);Assert.Empty(Debug.Errors);
    }

    [Fact]
    public void A_replacement_of_equal_size_on_frame_nine_is_waited_for()
    {
        using var rising=new Rising();
        for(int frame=2;frame<9;frame++)Assert.True(rising.Next());
        DsTouch.Generation++;
        for(int frame=1;frame<10;frame++){Assert.True(rising.Next());Assert.False(rising.Screen.Camera.enabled);}
        Assert.False(rising.Next());Assert.True(rising.Screen.Ready);Assert.False(rising.Screen.Camera.enabled);
    }

    [Fact]
    public void A_surface_that_is_not_ready_for_a_moment_is_waited_for()
    {
        using var rising=new Rising();
        for(int frame=2;frame<6;frame++)Assert.True(rising.Next());
        DsTouch.Ready=false;Assert.True(rising.Next());
        DsTouch.Ready=true;
        for(int frame=1;frame<10;frame++)Assert.True(rising.Next());
        Assert.False(rising.Next());Assert.True(rising.Screen.Ready);
    }

    [Fact]
    public void A_surface_that_never_settles_fails_within_the_limit()
    {
        using var rising=new Rising();
        float from=Time.realtimeSinceStartup;int frames=0;
        do{DsTouch.Generation++;Assert.True(++frames<1000);}while(rising.Next());
        Assert.False(rising.Screen.Ready);Assert.False(rising.Screen.Camera.enabled);
        Assert.InRange(Time.realtimeSinceStartup-from,4.9f,5.2f);
        Assert.False(DsTouch.Ready);Assert.Single(Debug.Errors);
    }

    [Theory]
    [InlineData("dispose")] [InlineData("display gone")]
    public void Leaving_early_keeps_the_camera_off(string reason)
    {
        using var rising=new Rising();
        Assert.True(rising.Next());
        if(reason=="dispose")rising.Screen.Dispose();else rising.Screen.MarkUnavailable();
        Assert.False(rising.Next());
        Assert.False(rising.Screen.Ready);
        if(rising.Screen.Camera!=null)Assert.False(rising.Screen.Camera.enabled);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void A_start_that_failed_is_made_again_after_the_gap(bool captureFails)
    {
        using var live=new Live();
        try
        {
            var host=Field<DirectDisplayHost>(live.Owner,"_host");
            // The display goes and comes back, which is a new start.
            Display.displays=new[]{new Display()};Call(live.Owner,"OnDisplaysUpdated");
            Assert.False(host.IsActive);
            DsTouch.CaptureFails=captureFails;DsTouch.SurfaceMissing=!captureFails;
            Display.displays=new[]{new Display(),new Display()};Call(live.Owner,"OnDisplaysUpdated");
            int attempt=host.ActivationAttempt;
            EngineBoundary.DrainBringup();
            Assert.False(host.PresentationReady);

            DsTouch.CaptureFails=DsTouch.SurfaceMissing=false;
            live.Update();Time.unscaledTime+=.9f;live.Update();
            Assert.Equal(attempt,host.ActivationAttempt);
            Time.unscaledTime+=.2f;live.Update();
            Assert.Equal(attempt+1,host.ActivationAttempt);
            EngineBoundary.DrainBringup();live.Update();
            Assert.True(host.IsActive);
        }
        finally{ResetSurface();}
    }
}
