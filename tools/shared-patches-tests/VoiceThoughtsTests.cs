using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DualSouls.Voices;
using Xunit;

namespace SharedPatches.Tests
{
    public sealed class VoiceThoughtsTests
    {
        // Every recording of a thought, as the player's file has them.
        static readonly HashSet<string> Recordings = ReadRecordings();

        readonly Dictionary<string, string> _saved = new Dictionary<string, string>();

        static HashSet<string> ReadRecordings()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "fixtures", "voice-thoughts.txt")))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                string[] parts = line.Split('|');
                for (int voice = 1; voice <= int.Parse(parts[2]); voice++)
                    names.Add("$" + parts[0] + "$_" + parts[1] + "_0_" + voice);
            }
            return names;
        }

        string Say(string enemy, string key, int draw, string id = "Room:enemy")
        {
            return VoiceDreamNailLines.Resolve(enemy, id, key, Recordings.Contains,
                k => _saved.TryGetValue(k, out string value) ? value : null, (k, v) => _saved[k] = v,
                count => { Assert.InRange(draw, 0, count - 1); return draw; });
        }

        static bool CanSay(string enemy, string key)
        {
            return VoiceDreamNailLines.Resolve(enemy, "", key, Recordings.Contains, k => null, (k, v) => { }, count => 0) != null;
        }

        [Theory]
        [InlineData("Zombie Runner (3)", "Zombie Runner")]
        [InlineData("Hornet Boss 1", "Hornet Boss")]
        [InlineData("Buzzer R(Clone)", "Buzzer R")]
        [InlineData("1", "")]
        [InlineData(null, "")]
        public void An_enemy_is_named_without_its_number(string objectName, string expected) =>
            Assert.Equal(expected, VoiceDreamNailLines.EnemyName(objectName));

        [Fact]
        public void Common_enemies_share_voice_groups_that_have_recordings()
        {
            Assert.Equal(54, VoiceDreamNailLines.GroupedEnemies.Count());
            Assert.Equal("GB1", VoiceDreamNailLines.VoiceGroup("Crawler"));
            Assert.Equal("GB2", VoiceDreamNailLines.VoiceGroup("Worm"));
            Assert.Equal("GH", VoiceDreamNailLines.VoiceGroup("Zombie Guard"));
            Assert.Equal("Hive Knight", VoiceDreamNailLines.VoiceGroup("Hive Knight"));
            foreach (string enemy in VoiceDreamNailLines.GroupedEnemies)
                Assert.True(CanSay(enemy, VoiceDreamNailLines.VoiceGroup(enemy) == "GH" ? "ZOMBIE_1" : "GENERIC_1"), enemy);
        }

        [Fact]
        public void An_enemy_keeps_its_voice_for_every_thought()
        {
            Assert.Equal("$GB2$_GENERIC_1_0_5", Say("Worm (2)", "GENERIC_1", 4));
            Assert.Equal("5", _saved["dream.Room:enemy"]);
            Assert.Equal("$GB2$_GENERIC_7_0_5", Say("Worm (2)", "GENERIC_7", 0));
            Assert.Equal("$GB2$_GENERIC_7_0_1", Say("Worm (2)", "GENERIC_7", 0, "Room:another"));
        }

        [Fact]
        public void A_thought_with_fewer_voices_still_speaks()
        {
            _saved["dream.Room:enemy"] = "6";
            Assert.Equal("$Mage Knight$_MAGE_KNIGHT_1_0_2", Say("Mage Knight", "MAGE_KNIGHT_1", 0));
            Assert.Equal("6", _saved["dream.Room:enemy"]);
        }

        [Fact]
        public void The_tenth_thought_does_not_count_as_voices_of_the_first()
        {
            int offered = 0;
            VoiceDreamNailLines.Resolve("Lancer", "id", "ZOMBIE_1", Recordings.Contains, k => null, (k, v) => { },
                count => { offered = count; return 0; });
            Assert.Equal(1, offered);
        }

        [Fact]
        public void An_enemy_without_recordings_is_silent_and_keeps_nothing()
        {
            Assert.Null(Say("Mushroom Turret (1)", "MINDLESS_1", 0));
            Assert.Null(Say("", "GENERIC_1", 0));
            Assert.Empty(_saved);
        }

        [Fact]
        public void An_enemy_is_told_apart_by_room_and_place() =>
            Assert.Equal("Fungus1_04:Hornet Boss 1/Battle Scene",
                VoiceDreamNailLines.EnemyId("Fungus1_04", new[] { "Hornet Boss 1", "Battle Scene" }));

        [Fact]
        public void The_mace_has_four_lines_for_one_text()
        {
            for (int i = 0; i < 4; i++)
                Assert.Contains(VoiceDreamNailLines.MaceRecording("FK_MACE_1", count => i), Recordings);
            Assert.Null(VoiceDreamNailLines.MaceRecording("GENERIC_1", count => 0));
        }

        [Fact]
        public void Oros_other_line_shows_the_usual_text()
        {
            Assert.Equal("ORO_2", VoiceDreamNailLines.TextKey("ORO_ALT_2"));
            Assert.Equal("MATO_1", VoiceDreamNailLines.TextKey("MATO_1"));
        }

        [Theory]
        [InlineData(true, true, false, true, false, false)]
        [InlineData(false, false, false, true, false, true)]
        [InlineData(true, false, false, true, false, true)]
        [InlineData(true, true, true, true, false, true)]
        [InlineData(true, false, true, false, true, false)] // was so when it began to speak
        public void A_thought_ends_with_its_enemy(bool exists, bool active, bool dead, bool wasActive, bool wasDead, bool gone) =>
            Assert.Equal(gone, VoiceDreamNailLines.HasGone(exists, active, dead, wasActive, wasDead));

        [Fact]
        public void Every_shout_has_a_recording()
        {
            foreach (VoiceShoutMoment moment in VoiceBossLines.Moments)
                foreach (string key in moment.Keys) Assert.True(CanSay(moment.Boss, key), moment.Boss + " " + key);
            foreach (VoiceShoutSequence sequence in VoiceBossLines.Sequences)
                for (int i = 0; i < sequence.Lines.Length; i += 2)
                    Assert.True(CanSay(sequence.Lines[i], sequence.Lines[i + 1]), sequence.Lines[i + 1]);
            foreach (string boss in VoiceBossLines.BossesWithFixedMarks.Concat(VoiceBossLines.BossesWithRandomLines))
                foreach (string key in VoiceBossLines.KeysAtMarks(boss)) Assert.True(CanSay(boss, key), boss + " " + key);
        }

        [Fact]
        public void Sixteen_bosses_and_three_copies_draw_three_different_lines_at_even_marks()
        {
            Assert.Equal(19, VoiceBossLines.BossesWithRandomLines.Count());
            int withDreamNail = 0;
            foreach (string boss in VoiceBossLines.BossesWithRandomLines)
            {
                VoiceHealthMark[] marks = VoiceBossLines.MarksFor(boss, "any", count => count - 1, out bool needsDreamNail);
                if (needsDreamNail) withDreamNail++;
                Assert.Equal(new[] { 0.25f, 0.5f, 0.75f }, marks.Select(mark => mark.Share));
                Assert.Equal(3, marks.Select(mark => mark.Key).Distinct().Count());
            }
            Assert.Equal(11, withDreamNail);
        }

        [Theory]
        [InlineData("Hornet Boss 1", "Fungus1_04_boss", true)]
        [InlineData("Hornet Boss 1", "GG_Hornet_1", false)]
        [InlineData("Hornet Boss 2", "GG_Hornet_2", true)]
        [InlineData("Hornet Boss 2", "Deepnest_East_Hornet_boss", false)]
        [InlineData("Crawler", "Town", false)]
        public void Marks_belong_to_a_boss_and_sometimes_to_one_room(string boss, string scene, bool any) =>
            Assert.Equal(any, VoiceBossLines.MarksFor(boss, scene, count => 0, out _) != null);

        [Theory]
        [InlineData("Mega Zombie Beam Miner (1)", "Mega Zombie Beam Miner")]
        [InlineData("Zote Boss(Clone)", "Zote Boss")]
        [InlineData("Mawlek Col(Clone)", "Mawlek Col")]
        [InlineData("Giant Fly Col(Clone)", "Giant Fly Col")]
        [InlineData("Mega Jellyfish GG", "Mega Jellyfish GG")]
        [InlineData("Hornet Boss 2", "Hornet Boss 2")]
        public void A_boss_keeps_a_number_of_its_own(string objectName, string expected) =>
            Assert.Equal(expected, VoiceBossLines.BossName(objectName));

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        public void Shouts_come_with_either_setting(bool bossShouts, bool dreamNail, bool allowed) =>
            Assert.Equal(allowed, VoiceBossLines.Allowed(bossShouts, dreamNail));

        static VoiceBossHealth Hornet(int health) =>
            new VoiceBossHealth(VoiceBossLines.MarksFor("Hornet Boss 2", "GG_Hornet_2", count => 0, out _), health);

        [Fact]
        public void Each_mark_speaks_once()
        {
            VoiceBossHealth boss = Hornet(800);
            Assert.Null(boss.Update(601));
            Assert.Equal("HORNET_GG_1", boss.Update(600));
            Assert.Null(boss.Update(600));
            Assert.Null(boss.Update(500));
            Assert.Equal("HORNET_GG_2", boss.Update(390));
            Assert.Equal("HORNET_GG_3", boss.Update(100));
            Assert.Null(boss.Update(-10));
        }

        [Fact]
        public void A_hit_past_several_marks_gives_one_line()
        {
            VoiceBossHealth boss = Hornet(800);
            Assert.Equal("HORNET_GG_3", boss.Update(-50));
            Assert.Null(boss.Update(-50));
        }

        [Fact]
        public void Health_scaled_after_the_start_moves_the_marks()
        {
            VoiceBossHealth boss = Hornet(400);
            Assert.Null(boss.Update(800));
            Assert.Null(boss.Update(650));
            Assert.Equal("HORNET_GG_1", boss.Update(600));
        }
    }
}
