using DualSouls.Voices;
using Xunit;

public class VoiceRoomsTests
{
    [Theory]
    [InlineData("Town", VoiceEffect.Cliffs)]
    [InlineData("Tutorial_01", VoiceEffect.Cave)]
    [InlineData("hidden_reward_room", VoiceEffect.Cave)]
    [InlineData("Fungus3_47", VoiceEffect.FogCanyon)]
    [InlineData("Menu_Title", VoiceEffect.None)]
    [InlineData(null, VoiceEffect.None)]
    public void A_room_has_its_own_sound(string scene, VoiceEffect expected) =>
        Assert.Equal(expected, VoiceRooms.ForScene(scene));

    [Fact]
    public void A_tablet_can_sound_unlike_its_room()
    {
        Assert.Equal(VoiceEffect.Room, VoiceRooms.ForConversation("CLIFF_TAB_02", VoiceEffect.Cliffs));
        Assert.Equal(VoiceEffect.Cliffs, VoiceRooms.ForConversation("ELDERBUG_INTRO_MAIN", VoiceEffect.Cliffs));
    }

    // Outside these ranges Unity clamps silently and the room would sound wrong.
    [Fact]
    public void Every_effect_fits_the_engine()
    {
        foreach (VoiceEffect effect in System.Enum.GetValues(typeof(VoiceEffect)))
        {
            VoiceReverb r = VoiceRooms.Reverb(effect);
            Assert.InRange(r.Reflections, -10000f, 1000f);
            Assert.InRange(r.ReflectionsDelay, 0f, 0.3f);
            Assert.InRange(r.Reverb, -10000f, 2000f);
            Assert.InRange(r.ReverbDelay, 0f, 0.1f);
            Assert.InRange(r.DecayTime, 0.1f, 20f);
            Assert.InRange(r.DecayHfRatio, 0.1f, 2f);
            Assert.InRange(r.RoomHf, -10000f, 0f);
            Assert.InRange(r.Diffusion, 0f, 100f);
            Assert.InRange(r.Density, 0f, 100f);
            Assert.InRange(r.Cutoff, 10f, 22000f);
        }
    }
}
