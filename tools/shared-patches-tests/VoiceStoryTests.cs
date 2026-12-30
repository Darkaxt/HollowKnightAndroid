using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DualSouls.Voices;
using Xunit;

namespace SharedPatches.Tests
{
    public sealed class VoiceStoryTests : IDisposable
    {
        readonly string _folder = Path.Combine(Path.GetTempPath(), "dualsouls-voice-story-tests-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        static Func<string, string> Get(Dictionary<string, string> kept)
        {
            return key => kept.TryGetValue(key, out string value) ? value : null;
        }

        static Action<string, string> Set(Dictionary<string, string> kept)
        {
            return (key, value) => { if (value == null) kept.Remove(key); else kept[key] = value; };
        }

        static string Recording(string key)
        {
            string conversation = new VoiceScenes().ResolveConversationKey(key, VoiceGrub.SceneName);
            return VoiceDialogue.BuildRecordingName(conversation, 0, VoiceGrub.SceneName, true, false);
        }

        [Fact]
        public void Grub_TellsNineThoughtsInOrderAndThenDots()
        {
            var kept = new Dictionary<string, string>();
            for (int i = 0; i < 9; i++)
            {
                string key = VoiceGrub.Next(Get(kept), Set(kept));
                Assert.Equal("GRUB_BOTTLE_DREAM_S_" + i, key);
                Assert.False(string.IsNullOrEmpty(VoiceStory.Text(key)));
                Assert.Equal(i == 0 ? "GRUB_BOTTLE_DREAM_S_0" : key + "_0", Recording(key));
            }
            for (int again = 0; again < 2; again++)
            {
                string last = VoiceGrub.Next(Get(kept), Set(kept));
                Assert.Equal(VoiceGrub.LastKey, last);
                Assert.Equal("...", VoiceStory.Text(last));
            }
            Assert.Equal(9, VoiceGrub.Told(Get(kept)));
        }

        [Fact]
        public void Grub_OtherGrubsAndTheGamesTextsAreLeftAlone()
        {
            Assert.Null(VoiceStory.Text("GRUB_BOTTLE_DREAM"));
            Assert.Null(VoiceStory.Text("GRUB_BOTTLE_DREAM_S_9"));
            Assert.Null(VoiceStory.Text("LURKER_1"));
            Assert.Null(VoiceStory.Text(null));
            Assert.Equal("GRUB_BOTTLE_DREAM", VoiceGrub.ConversationFor("GRUB_BOTTLE_DREAM"));

            var tracker = new VoiceSceneTargetTracker();
            tracker.EnterScene(VoiceGrub.SceneName, 0f);
            Assert.True(tracker.HasPending);
        }

        [Fact]
        public void Ordeal_ShoutsFortyPercentOfTheTimeWithRecordingsThatExist()
        {
            Assert.NotNull(VoiceOrdeal.Shout(0f, count => 0));
            Assert.NotNull(VoiceOrdeal.Shout(0.4f, count => 0));
            Assert.Null(VoiceOrdeal.Shout(0.41f, count => 0));
            Assert.Null(VoiceOrdeal.Shout(1f, count => 0));

            var heard = new HashSet<string>();
            for (int kind = 0; kind < 3; kind++)
                for (int take = 0; take < 3; take++)
                {
                    var picks = new Queue<int>(new[] { kind, take });
                    heard.Add(VoiceOrdeal.Shout(0.1f, count => picks.Dequeue()));
                }
            Assert.Equal(new[]
            {
                "EO_ZOTE_INSULT1_0", "EO_ZOTE_INSULT2_0", "EO_ZOTE_INSULT3_0",
                "EO_ZOTE_RENOWN1_0", "EO_ZOTE_RENOWN2_0", "EO_ZOTE_RENOWN3_0",
                "EO_ZOTE_THREAT1_0", "EO_ZOTE_THREAT2_0", "EO_ZOTE_THREAT3_0",
            }, heard.OrderBy(name => name, StringComparer.Ordinal));
        }

        [Fact]
        public void Ordeal_KnowsItsZotesByNameWithoutTheNumberOfACopy()
        {
            Assert.Equal("Tumble Out", VoiceOrdeal.StateFor(VoiceBossLines.BossName("Zote Crew Fat (3)")));
            Assert.Equal("Appear", VoiceOrdeal.StateFor(VoiceBossLines.BossName("Zote Balloon (1)")));
            Assert.Equal("Antic Shake", VoiceOrdeal.StateFor("Zote Thwomp"));
            Assert.Null(VoiceOrdeal.StateFor("Grey Prince"));
            Assert.Null(VoiceOrdeal.StateFor(null));
        }

        [Fact]
        public void Precepts_AreAll57InOrder()
        {
            List<string> names = VoicePreceptList.From(1);
            Assert.Equal(new[] { "PRECEPT_1_R_0", "PRECEPT_2_0", "PRECEPT_2_1", "PRECEPT_3_0" }, names.Take(4));
            Assert.Equal(new[] { "PRECEPT_55_0", "PRECEPT_55_1", "PRECEPT_56_0", "PRECEPT_57_0", "PRECEPT_57_1" },
                names.Skip(names.Count - 5));
            Assert.Equal(60, names.Count);
            Assert.Equal(names, names.Distinct());
            Assert.Equal(new[] { "PRECEPT_57_0", "PRECEPT_57_1" }, VoicePreceptList.From(57));
        }

        [Fact]
        public void Precepts_GoOnFromRoomToRoomButNotOnTheTitle()
        {
            Assert.True(VoicePreceptList.GoesOnIn("Town"));
            Assert.False(VoicePreceptList.GoesOnIn("Menu_Title"));
            Assert.False(VoicePreceptList.GoesOnIn("Quit_To_Menu"));
        }

        [Theory]
        // flower given, beaten, key taken: at home, body hidden
        [InlineData(false, false, false, false, false)]
        [InlineData(false, true, false, false, false)]
        [InlineData(false, true, true, false, false)]
        [InlineData(true, false, false, false, false)]
        [InlineData(true, false, true, false, false)]
        [InlineData(true, true, false, true, false)]
        [InlineData(true, true, true, true, true)]
        public void Lurker_TheBodyGoesOnlyWhenItsKeyIsTaken(bool flower, bool beaten, bool key, bool home, bool hidden)
        {
            Assert.Equal(home, VoiceLurker.IsHome(flower, beaten));
            Assert.Equal(hidden, VoiceLurker.HidesBody(flower, beaten, key));
        }

        [Fact]
        public void Lurker_TakesOnlyAWholeFlower()
        {
            Assert.Equal(VoiceLurker.NothingToGive, VoiceLurker.AnswerTo(false, false));
            Assert.Equal(VoiceLurker.NothingToGive, VoiceLurker.AnswerTo(false, true));
            Assert.Equal(VoiceLurker.BrokenFlower, VoiceLurker.AnswerTo(true, true));
            Assert.Equal(VoiceLurker.Flower, VoiceLurker.AnswerTo(true, false));
        }

        [Fact]
        public void Lurker_TellsSixLinesOnceAndThenThreeByTurns()
        {
            var kept = new Dictionary<string, string>();
            int repeated = 0;
            var first = new List<string>();
            for (int i = 0; i < 4; i++) first.Add(VoiceLurker.NextIdle(Get(kept), Set(kept), ref repeated));
            repeated = 0; // another visit
            for (int i = 0; i < 6; i++) first.Add(VoiceLurker.NextIdle(Get(kept), Set(kept), ref repeated));
            Assert.Equal(new[]
            {
                "LURKER_IDLE_0", "LURKER_IDLE_1", "LURKER_IDLE_2", "LURKER_IDLE_3", "LURKER_IDLE_4", "LURKER_IDLE_5",
                "LURKER_IDLE_REPEAT_0", "LURKER_IDLE_REPEAT_1", "LURKER_IDLE_REPEAT_2", "LURKER_IDLE_REPEAT_0",
            }, first);
            Assert.All(first, key => Assert.False(string.IsNullOrEmpty(VoiceStory.Text(key))));
        }

        [Theory]
        [InlineData(VoiceLurker.Beaten, 2)]
        [InlineData(VoiceLurker.Request, 1)]
        [InlineData(VoiceLurker.NothingToGive, 2)]
        [InlineData(VoiceLurker.BrokenFlower, 3)]
        [InlineData(VoiceLurker.Flower, 3)]
        [InlineData(VoiceLurker.FlowerAgain, 1)]
        [InlineData(VoiceLurker.DreamBefore, 1)]
        [InlineData(VoiceLurker.DreamWithFlower, 1)]
        [InlineData(VoiceLurker.DreamAtHome, 2)]
        public void Lurker_EveryTextHasAsManyPagesAsRecordings(string key, int pages)
        {
            Assert.Equal(pages, VoiceDialogue.CountLogicalPages(VoiceStory.Text(key)));
        }

        [Fact]
        public void WhatIsKept_IsCopiedAndClearedWithTheSlotAndItsStates()
        {
            Directory.CreateDirectory(_folder);
            string hash = VoiceSaveData.HashBytes(new byte[] { 1 }), copy = VoiceSaveData.HashBytes(new byte[] { 2 });
            var store = new VoiceSaveData(_folder);
            store.LoadForSlot(1, hash);
            store.SaveState(1, 3, true);
            VoiceLurker.GiveFlower(store.Set);
            int repeated = 0;
            VoiceLurker.NextIdle(key => store.Get(key), store.Set, ref repeated);
            VoiceGrub.Next(key => store.Get(key), store.Set);
            Assert.True(store.Flush(hash, true));

            store.CopySlot(1, 2, copy);
            var other = new VoiceSaveData(_folder);
            Assert.True(other.LoadForSlot(2, copy));
            Assert.True(VoiceLurker.HasFlower(key => other.Get(key)));
            Assert.Equal("1", other.Get(VoiceLurker.TalkKey));
            Assert.Equal(1, VoiceGrub.Told(key => other.Get(key)));

            // The state is from before the flower.
            store.LoadState(1, 3, hash);
            Assert.False(VoiceLurker.HasFlower(key => store.Get(key)));
            Assert.Equal(0, VoiceGrub.Told(key => store.Get(key)));

            other.ClearSlot(2);
            Assert.False(VoiceLurker.HasFlower(key => other.Get(key)));
            Assert.False(new VoiceSaveData(_folder).LoadForSlot(2, copy));

            // Another save in the same slot knows nothing of it.
            var foreign = new VoiceSaveData(_folder);
            foreign.LoadForSlot(1, copy);
            Assert.False(VoiceLurker.HasFlower(key => foreign.Get(key)));
        }
    }
}
