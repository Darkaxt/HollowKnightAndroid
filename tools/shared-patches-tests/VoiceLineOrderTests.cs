using System.Collections.Generic;
using DualSouls.Voices;
using Xunit;

namespace SharedPatches.Tests
{
    public class VoiceLineOrderTests
    {
        /// <summary>Plays like HollowKnightVoices does, without a sound.</summary>
        sealed class Player
        {
            public readonly VoiceLineOrder Order = new VoiceLineOrder();
            public readonly List<string> Played = new List<string>();
            public readonly HashSet<string> Missing = new HashSet<string>();
            public VoiceEffect Effect;

            public bool Play(string name, VoiceEffect effect)
            {
                if (Missing.Contains(name)) return false;
                Order.Begin();
                Played.Add(name);
                Effect = effect;
                return true;
            }

            public int Parts(params string[] names) { return Order.PlayParts(names, VoiceEffect.Arena, Play); }
            public void EndsByItself() { Order.LineOver(Order.End, Play); }
            public string All { get { return string.Join(" ", Played); } }
        }

        [Fact]
        public void APartThatEndsByItself_StartsTheNextOneThatIsThere()
        {
            var player = new Player();
            player.Missing.Add("P1");
            player.Missing.Add("P3");
            int series = player.Parts("P1", "P2", "P3", "P4");
            Assert.Equal("P2", player.All);
            Assert.True(player.Order.InSeries(series));

            player.EndsByItself();
            Assert.Equal("P2 P4", player.All);
            Assert.Equal(VoiceEffect.Arena, player.Effect);
            Assert.True(player.Order.InSeries(series));

            player.EndsByItself();
            Assert.Equal("P2 P4", player.All);
            Assert.False(player.Order.InSeries(series));
        }

        [Fact]
        public void TheDreamersPlaque_GoesOnWithItsNextPartAndStopsWhenStopped()
        {
            var plaque = VoiceScenes.ResolveDreamerPlaqueParts(name => name.EndsWith("RG1") || name.EndsWith("RG4"));
            var player = new Player();
            player.Parts(plaque.ToArray());
            player.EndsByItself();
            Assert.Equal("DREAMERS_INSPECT_RG1 DREAMERS_INSPECT_RG4", player.All);

            var stopped = new Player();
            stopped.Parts(plaque.ToArray());
            stopped.Order.End();
            Assert.Equal("DREAMERS_INSPECT_RG1", stopped.All);
        }

        [Fact]
        public void AStoppedPart_IsNotFollowed()
        {
            var player = new Player();
            int series = player.Parts("P1", "P2");
            player.Order.End();
            Assert.False(player.Order.InSeries(series));
            player.EndsByItself();
            Assert.Equal("P1", player.All);
        }

        [Fact]
        public void ALineIsKnownFromItsStartToItsEnd_AndNoOtherIsTakenForIt()
        {
            var player = new Player();
            Assert.False(player.Order.IsCurrent(0));

            // Replaced before it was heard: what plays now is not the thought any more.
            player.Play("thought", VoiceEffect.Dream);
            int thought = player.Order.Line;
            Assert.True(player.Order.IsCurrent(thought));
            player.Play("other", VoiceEffect.None);
            Assert.False(player.Order.IsCurrent(thought));

            // The same recording once more is another line as well.
            player.Play("thought", VoiceEffect.Dream);
            int again = player.Order.Line;
            Assert.False(player.Order.IsCurrent(thought));
            player.EndsByItself();
            Assert.False(player.Order.IsCurrent(again));
        }

        [Fact]
        public void AnotherLine_TakesThePlaceOfThePartsToCome()
        {
            var player = new Player();
            int series = player.Parts("P1", "P2");
            player.Play("other", VoiceEffect.None);
            Assert.False(player.Order.InSeries(series));
            player.EndsByItself();
            Assert.Equal("P1 other", player.All);
        }

        [Fact]
        public void NoPartToPlay_ChangesNothing()
        {
            var player = new Player();
            player.Play("before", VoiceEffect.None);
            int line = player.Order.Line;
            player.Missing.Add("P1");
            Assert.Equal(0, player.Parts("P1"));
            Assert.True(player.Order.IsCurrent(line));
            Assert.False(player.Order.InSeries(0));
        }
    }
}
