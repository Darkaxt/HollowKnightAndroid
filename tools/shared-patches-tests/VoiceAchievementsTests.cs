using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DualSouls.Saves;
using DualSouls.Voices;
using Xunit;

// The record for Steam is shared with the tests of the game's own achievements.
[Collection("SaveMarks")]
public sealed class VoiceAchievementsTests : IDisposable
{
    static readonly string[] Listening =
    {
        VoiceAchievementBook.Consideration, VoiceAchievementBook.Ambition,
        VoiceAchievementBook.Chronology, VoiceAchievementBook.Acquisition,
    };

    readonly string _root = Directory.CreateTempSubdirectory("voice-achievements").FullName;

    string BookPath => Path.Combine(_root, "voices", VoiceAchievementBook.FileName);

    VoiceAchievementBook Open() => new VoiceAchievementBook(BookPath);

    public void Dispose()
    {
        EarnedAchievements.Configure(null, null);
        Directory.Delete(_root, true);
    }

    [Fact]
    public void Each_is_awarded_once_and_stays_awarded_after_a_restart()
    {
        VoiceAchievementBook book = Open();
        foreach (VoiceAchievement one in VoiceAchievementBook.All)
        {
            Assert.False(book.Has(one.Key));
            Assert.True(book.Award(one.Key));
            Assert.False(book.Award(one.Key));
            Assert.False(book.Award(one.Title));
        }
        Assert.Null(book.Problem);
        VoiceAchievementBook again = Open();
        Assert.All(VoiceAchievementBook.All, one => Assert.True(again.Has(one.Key)));
        Assert.All(VoiceAchievementBook.All, one => Assert.False(again.Award(one.Key)));
    }

    [Fact]
    public void All_eight_are_there_with_a_text_and_three_are_hidden()
    {
        Assert.Equal(
            new[] { "Acquisition", "Alubafar", "Ambition", "Chronology", "Compendium Vocalization", "Consideration", "Disdain", "Kindness" },
            VoiceAchievementBook.All.Select(one => one.Title).OrderBy(title => title, StringComparer.Ordinal));
        Assert.Equal(new[] { "Alubafar", "Disdain", "Kindness" },
            VoiceAchievementBook.All.Where(one => one.Hidden).Select(one => one.Title).OrderBy(title => title, StringComparer.Ordinal));
        foreach (VoiceAchievement one in VoiceAchievementBook.All)
        {
            Assert.Equal(one.Title, VoiceAchievementBook.TextOf(one.Title));
            Assert.Equal(one.Text, VoiceAchievementBook.TextOf(one.Text));
            Assert.Same(one, VoiceAchievementBook.Find(one.Title.ToLowerInvariant()));
        }
        // The game's own texts and names are left to the game.
        Assert.Null(VoiceAchievementBook.TextOf("HIDDEN_ACHIEVEMENT_TITLE"));
        Assert.Null(VoiceAchievementBook.ByKey("CHARMED"));
        Assert.False(Open().Award("CHARMED"));
    }

    [Theory]
    [InlineData(VoiceAchievementBook.Consideration, 1586)]
    [InlineData(VoiceAchievementBook.Ambition, 1656)]
    [InlineData(VoiceAchievementBook.Chronology, 162)]
    [InlineData(VoiceAchievementBook.Acquisition, 272)]
    public void The_last_line_of_a_kind_awards_it(string key, int lines)
    {
        string[] names = VoiceAchievementLines.Of(key).ToArray();
        Assert.Equal(lines, names.Length);
        VoiceAchievementBook book = Open();
        for (int i = 0; i < names.Length - 1; i++) Assert.Empty(book.LineHeard(names[i]));
        Assert.False(book.Has(key));

        // Any case, also over a restart, and only once.
        book = Open();
        Assert.Equal(key, Assert.Single(book.LineHeard(names[names.Length - 1].ToLowerInvariant())).Key);
        Assert.Empty(book.LineHeard(names[names.Length - 1]));
        Assert.Empty(Open().LineHeard(names[names.Length - 1]));
    }

    [Fact]
    public void Every_line_of_every_kind_awards_the_compendium_last()
    {
        VoiceAchievementBook book = Open();
        var awarded = new List<string>();
        foreach (string key in Listening)
            foreach (string line in VoiceAchievementLines.Of(key))
                awarded.AddRange(book.LineHeard(line).Select(one => one.Key));
        Assert.Equal(Listening.Append(VoiceAchievementBook.Compendium), awarded);
    }

    [Fact]
    public void A_line_heard_twice_or_unknown_writes_nothing_more()
    {
        VoiceAchievementBook book = Open();
        string line = VoiceAchievementLines.Of(VoiceAchievementBook.Chronology).First();
        book.LineHeard(line);
        long length = new FileInfo(BookPath).Length;
        book.LineHeard(line);
        book.LineHeard("CREDITAUDIO");
        book.LineHeard(null);
        Assert.Equal(length, new FileInfo(BookPath).Length);
    }

    [Fact]
    public void A_line_cut_short_by_a_crash_does_not_count_and_spoils_none()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(BookPath));
        File.WriteAllText(BookPath, "award DisdainGrub .\naward AlubafarDrea");
        VoiceAchievementBook book = Open();
        Assert.True(book.Has("DisdainGrub"));
        Assert.True(book.Award(VoiceAchievementBook.Aluba));
        Assert.True(Open().Has(VoiceAchievementBook.Aluba));
    }

    [Fact]
    public void A_reset_forgets_lines_and_awards()
    {
        VoiceAchievementBook book = Open();
        book.Award("Disdain");
        book.LineHeard(VoiceAchievementLines.Of(VoiceAchievementBook.Ambition).First());
        book.Reset();
        Assert.False(File.Exists(BookPath));
        Assert.True(book.Award("Disdain"));
        Assert.Contains("heard=0/1656", book.Describe());
    }

    [Fact]
    public void The_record_for_steam_never_hears_of_them()
    {
        string record = Path.Combine(_root, EarnedAchievements.Folder, "game.txt");
        EarnedAchievements.Configure(record, Path.Combine(_root, EarnedAchievements.Folder, "game" + EarnedAchievements.AccountSuffix));
        VoiceAchievementBook book = Open();
        foreach (VoiceAchievement one in VoiceAchievementBook.All) book.Award(one.Key);
        foreach (string line in VoiceAchievementLines.Of(VoiceAchievementBook.Chronology)) book.LineHeard(line);
        Assert.False(File.Exists(record));
    }

    // The port writes that record where the game awards. Our code must not go there, nor add to the game's list.
    [Theory]
    [InlineData("VoiceAchievements.cs")]
    [InlineData("VoiceAchievementBook.cs")]
    [InlineData("VoiceExtrasHooks.cs")]
    public void Our_code_never_awards_through_the_game(string file)
    {
        string code = string.Join("\n", File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "source-contracts", file))
            .Select(line => line.Split("//")[0]));
        foreach (string word in new[] { "AwardAchievement", "PushAchievementUnlock", "EarnedAchievements", "AchievementsList", "achievementHandler", "SharedData" })
            Assert.DoesNotContain(word, code);
    }
}
