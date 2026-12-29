using Xunit;

namespace SsShellContracts
{
    public partial class SilksongShellProductionTests
    {
        [Fact]
        public void Lifecycle_display_loss_rebind_uses_actual_presentation_without_duplicate_shell_or_rig()
        {
            using var live=new Live();
            var screen=FixtureAccess.Field<DsPresentation>(live.Owner,"_screen");
            var root=screen.Root;var camera=screen.Camera;var shell=live.Shell;
            Assert.Equal(6,screen.ContentLayer);Assert.Equal(3,screen.OverlayLayer);
            Assert.Equal(1,Engine.Display.displays[1].Activations);
            Engine.GameObject.LastAdded=null;
            FixtureAccess.Call(live.Owner,"Bootstrap");Assert.Null(Engine.GameObject.LastAdded);
            Assert.Same(live.Owner,DualScreenV2.Instance);
            Engine.Display.displays=new[]{new Engine.Display()};Engine.Display.Publish();
            Assert.False(screen.Ready);Assert.False(screen.Camera.enabled);Assert.False(screen.Canvas.enabled);
            Assert.False(FixtureAccess.Field<DualSouls.DualScreen.DirectDisplayHost>(live.Owner,"_host").IsActive);
            var panel=new Engine.Display();Engine.Display.displays=new[]{new Engine.Display(),panel};Engine.Display.Publish();
            EngineBoundary.DrainBringup();live.Update();
            Assert.True(screen.Ready);Assert.Equal(1,panel.Activations);
            Assert.Same(root,screen.Root);Assert.Same(camera,screen.Camera);Assert.Same(shell,live.Shell);
            Assert.True(FixtureAccess.Field<DualSouls.DualScreen.DirectDisplayHost>(live.Owner,"_host").IsActive);
        }

        [Fact]
        public void Switched_off_it_only_answers_commands()
        {
            var panel=new Engine.Display();Engine.Display.displays=new[]{new Engine.Display(),panel};
            PortSettings.Enabled=false;Engine.GameObject.LastAdded=null;DsQaReport.Ticks=0;
            DualScreenV2 owner=null;
            try
            {
                long touch=DsTouch.Generation;
                typeof(DualScreenV2).GetMethod("Bootstrap",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,null);
                owner=Assert.IsType<DualScreenV2>(Engine.GameObject.LastAdded);
                FixtureAccess.Call(owner,"Start");
                for(int i=0;i<3;i++){FixtureAccess.Call(owner,"Update");Engine.Time.frameCount++;}
                Assert.Equal(3,owner.CommandPolls);Assert.Equal(3,DsQaReport.Ticks);
                FixtureAccess.Call(owner,"OnApplicationPause",true);FixtureAccess.Call(owner,"OnApplicationPause",false);

                Assert.Same(owner,Engine.GameObject.LastAdded);Assert.Null(DualScreenV2.Instance);
                Assert.Null(FixtureAccess.Field<DualSouls.DualScreen.DirectDisplayHost>(owner,"_host"));
                Assert.Null(FixtureAccess.Field<DsPresentation>(owner,"_screen"));
                Assert.Null(FixtureAccess.Field<DsShell>(owner,"_shell"));
                Assert.False(DsHudReleasePump.BlocksReplacement);
                Assert.Equal(0,panel.Activations);Assert.Equal(touch,DsTouch.Generation);
            }
            finally
            {
                if(owner!=null)FixtureAccess.Call(owner,"Shutdown");
                PortSettings.Enabled=true;
            }
        }

        [Fact]
        public void Without_the_setting_it_is_on()
        {
            using var live=new Live();
            try
            {
                PortSettings.Enabled=null;
                Assert.True(DualScreenV2.ShouldRun());
                live.Update();
                Assert.True(FixtureAccess.Field<DualSouls.DualScreen.DirectDisplayHost>(live.Owner,"_host").IsActive);
                PortSettings.Enabled=false;
                Assert.False(DualScreenV2.ShouldRun());
            }
            finally{PortSettings.Enabled=true;}
        }

        [Fact]
        public void Switched_on_it_polls_commands_once_a_frame()
        {
            using var live=new Live();
            int polls=live.Owner.CommandPolls,ticks=DsQaReport.Ticks;
            live.Update();live.Update();
            Assert.Equal(polls+2,live.Owner.CommandPolls);Assert.Equal(ticks+2,DsQaReport.Ticks);
        }

        [Fact]
        public void Lifecycle_pause_resume_restores_on_first_eligible_entry_without_rebuilding_or_extra_activation()
        {
            using var live=new Live();var screen=FixtureAccess.Field<DsPresentation>(live.Owner,"_screen");
            var host=FixtureAccess.Field<DualSouls.DualScreen.DirectDisplayHost>(live.Owner,"_host");
            var root=screen.Root;var shell=live.Shell;
            FixtureAccess.Call(live.Owner,"OnApplicationPause",true);
            Assert.False(host.IsActive);Assert.False(screen.Camera.enabled);Assert.False(screen.Canvas.enabled);
            FixtureAccess.Call(live.Owner,"OnApplicationPause",false);
            EngineBoundary.DrainBringup();live.Update();
            Assert.True(host.IsActive);Assert.True(screen.Camera.enabled);Assert.True(screen.Canvas.enabled);
            Assert.Same(root,screen.Root);Assert.Same(shell,live.Shell);
            Assert.Equal(1,Engine.Display.displays[1].Activations);
            live.Manager.Pause(true);live.Update();LogoOnly(live);
            live.Manager.Pause(false);live.Update();
            Assert.True(((Engine.RectTransform)root.Find("body")).gameObject.activeInHierarchy);
        }

    }
}
