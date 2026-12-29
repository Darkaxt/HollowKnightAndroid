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
        DsTouch.SurfaceGeneration++;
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
        do{DsTouch.SurfaceGeneration++;Assert.True(++frames<1000);}while(rising.Next());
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

    [Fact]
    public void Pause_and_not_ready_resume_resettles_before_enabling_cameras()
    {
        using var live=new Live();
        try
        {
            var host=Field<DirectDisplayHost>(live.Owner,"_host");
            var screen=Field<DsPresentation>(live.Owner,"_screen");
            Assert.True(host.IsActive);

            // HOME (pause) drops readiness in both host and presentation immediately.
            Call(live.Owner,"OnApplicationPause",true);
            Assert.False(host.IsActive);Assert.False(host.PresentationReady);Assert.False(screen.Ready);
            Assert.False(screen.Camera.enabled);

            // Return with a not-ready surface: cameras stay off until the new surface settles.
            DsTouch.SurfaceMissing=true;
            Call(live.Owner,"OnApplicationPause",false);
            Assert.False(host.IsActive);Assert.False(screen.Camera.enabled);

            // Android recreates the surface on its own; Bringup skips the 1.5 s display settle.
            DsTouch.SurfaceMissing=false;DsTouch.Ready=true;DsTouch.SurfaceGeneration++;
            float before=Time.realtimeSinceStartup;
            EngineBoundary.DrainBringup();live.Update();
            Assert.True(host.IsActive);Assert.True(screen.Ready);
            Assert.InRange(Time.realtimeSinceStartup-before,0f,1.0f);
        }
        finally{ResetSurface();}
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Surface_replacement_after_ready_drops_readiness_and_resettles(bool withNotReadySample)
    {
        using var live=new Live();
        try
        {
            var host=Field<DirectDisplayHost>(live.Owner,"_host");
            var screen=Field<DsPresentation>(live.Owner,"_screen");
            Assert.True(host.IsActive);

            if(withNotReadySample){DsTouch.Ready=false;live.Update();}
            else{DsTouch.SurfaceGeneration++;live.Update();}
            Assert.False(host.IsActive);Assert.False(host.PresentationReady);Assert.False(screen.Ready);
            Assert.False(screen.Camera.enabled);

            DsTouch.Ready=true;DsTouch.SurfaceGeneration++;
            EngineBoundary.DrainBringup();live.Update();
            Assert.True(host.IsActive);Assert.True(screen.Ready);
        }
        finally{ResetSurface();}
    }

    [Fact]
    public void Gesture_only_reset_keeps_the_lower_screen_active()
    {
        using var live=new Live();
        try
        {
            var host=Field<DirectDisplayHost>(live.Owner,"_host");
            var screen=Field<DsPresentation>(live.Owner,"_screen");
            Assert.True(host.IsActive);

            DsTouch.Generation++;
            live.Update();
            Assert.True(host.IsActive);Assert.True(screen.Ready);Assert.True(screen.Camera.enabled);
        }
        finally{ResetSurface();}
    }

    [Fact]
    public void Second_acquisition_after_role_configuration_clears_black_and_restores_settings()
    {
        using var rising=new Rising();
        while(rising.Next()){}
        Assert.True(rising.Screen.Ready);

        // Configure the base camera like Hollow Knight's AttributeCamera (#192).
        var cam=rising.Screen.Camera;
        cam.clearFlags=CameraClearFlags.Nothing;
        cam.backgroundColor=new Color(0.2f,0.3f,0.4f,1f);
        cam.rect=new Rect(0.1f,0.2f,0.5f,0.5f);
        cam.cullingMask=1<<3;

        // Display lost and back forces a fresh wake frame on the reused camera.
        rising.Screen.MarkUnavailable();
        DsTouch.Ready=true;DsTouch.SurfaceGeneration++;
        var second=rising.Screen.Bringup();
        bool sawWake=false;
        while(second.MoveNext())
        {
            Time.realtimeSinceStartup+=Time.unscaledDeltaTime;Time.frameCount++;
            if(cam.enabled)
            {
                sawWake=true;
                Assert.Equal(CameraClearFlags.SolidColor,cam.clearFlags);
                Assert.Equal(Color.black,cam.backgroundColor);
                Assert.Equal(new Rect(0f,0f,1f,1f),cam.rect);
                Assert.Equal(0,cam.cullingMask);
            }
        }
        Assert.True(sawWake);
        Assert.True(rising.Screen.Ready);
        Assert.False(cam.enabled);
        Assert.Equal(CameraClearFlags.Nothing,cam.clearFlags);
        Assert.Equal(new Color(0.2f,0.3f,0.4f,1f),cam.backgroundColor);
        Assert.Equal(new Rect(0.1f,0.2f,0.5f,0.5f),cam.rect);
        Assert.Equal(1<<3,cam.cullingMask);
    }

    [Fact]
    public void A_failed_first_wake_retries_with_full_display_activation()
    {
        using var rising=new Rising();
        float from=Time.realtimeSinceStartup;int frames=0;
        do{DsTouch.SurfaceGeneration++;Assert.True(++frames<1000);}while(rising.Next());
        Assert.False(rising.Screen.Ready);

        // Next attempt must run the full 1.5 s Display.Activate settle again.
        DsTouch.Ready=true;DsTouch.SurfaceGeneration++;
        float retryStart=Time.realtimeSinceStartup;
        var retry=rising.Screen.Bringup();
        while(retry.MoveNext()){Time.realtimeSinceStartup+=Time.unscaledDeltaTime;Time.frameCount++;}
        Assert.True(rising.Screen.Ready);
        Assert.InRange(Time.realtimeSinceStartup-retryStart,1.4f,2.5f);
    }

    [Fact]
    public void Hk_adapter_only_renders_black_safety_frame_on_deliberate_disable()
    {
        string hkAdapter=System.IO.File.ReadAllText(System.IO.Path.Combine(
            AppContext.BaseDirectory,"source-contracts","HkDirectDisplayAdapter.cs"));
        Assert.Contains("_blankOnDisable = !enabled && !_shutdown && _reference != null &&",hkAdapter);
        Assert.Contains("_presentation.IsCurrentSurfaceSettled();",hkAdapter);
        Assert.Contains("bool blank = !active && _blankOnDisable;",hkAdapter);
        Assert.Contains("if (blank && _reference != null)",hkAdapter);
    }

    [Theory]
    [InlineData("before-settle")]
    [InlineData("during-settle")]
    [InlineData("at-wake")]
    [InlineData("during-ten-frames")]
    [InlineData("before-publish")]
    public void Disabling_during_pending_bringup_cancels_at_once_and_reenabling_starts_without_gap(string phase)
    {
        ResetSurface();
        Display.displays=new[]{new Display(),new Display()};
        using var screen=new DsPresentation(new GameObject("cancel-test").transform);
        int activations=0;
        IEnumerator current=null;
        var host=new DirectDisplayHost(
            requestActivation:()=>{activations++;current=screen.Bringup();},
            setPresentationVisible:v=>screen.SetVisible(v),
            setTouchFenceActive:v=>{if(v)DsTouch.Begin();else DsTouch.Stop();},
            releasePresentation:()=>screen.Dispose(),
            clock:()=>Time.unscaledTime,
            isSurfaceSettled:()=>screen.IsCurrentSurfaceSettled(),
            invalidatePresentation:()=>screen.InvalidateSurface());
        host.SetDisplayPresent(true);
        Assert.Equal(1,activations);

        void Step(){Time.realtimeSinceStartup+=Time.unscaledDeltaTime;Time.frameCount++;current.MoveNext();}
        if(phase=="during-settle"){for(int i=0;i<5;i++)Step();}
        else if(phase=="at-wake"){while(screen.Camera==null)Step();Assert.True(screen.Camera.enabled);}
        else if(phase=="during-ten-frames"){while(screen.Camera==null)Step();Step();Step();}
        else if(phase=="before-publish"){while(screen.Camera==null)Step();for(int i=0;i<9;i++)Step();}

        host.SetEnabled(false);
        Assert.False(host.IsActive);Assert.False(host.PresentationReady);Assert.False(screen.Ready);
        Assert.False(DsTouch.Ready);
        if(screen.Camera!=null)Assert.False(screen.Camera.enabled);
        // Old coroutine must exit without publishing or drawing a wake frame.
        while(current.MoveNext()){Time.realtimeSinceStartup+=Time.unscaledDeltaTime;Time.frameCount++;}
        Assert.False(screen.Ready);
        if(screen.Camera!=null)Assert.False(screen.Camera.enabled);

        // Switching back on starts a fresh attempt immediately without the 1 s gap.
        host.SetEnabled(true);
        Assert.Equal(2,activations);
        // Rapid off/on/off with a waiting second attempt must leave the screen off.
        var waiting=current;
        host.SetEnabled(false);
        Assert.False(waiting.MoveNext());
        Assert.False(screen.Ready);
        host.SetEnabled(true);
        Assert.Equal(3,activations);
        DsTouch.Ready=true;DsTouch.SurfaceGeneration++;
        while(current.MoveNext()){Time.realtimeSinceStartup+=Time.unscaledDeltaTime;Time.frameCount++;}
        Assert.True(screen.Ready);
        host.SetPresentationReady(true,screen.Width,screen.Height);
        Assert.True(host.IsActive);
        ResetSurface();
    }
}
