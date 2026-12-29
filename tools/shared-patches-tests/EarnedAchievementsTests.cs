using DualSouls.Mods;
using DualSouls.Saves;
using Xunit;

namespace SharedPatches.Tests;

// The same code runs in both games; only the names of the files differ.
[Collection("SaveMarks")]
public sealed class EarnedAchievementsTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("earned-achievements").FullName;
    int _slot = 1;

    public EarnedAchievementsTests() => Restart();

    public void Dispose()
    {
        EarnedAchievements.Configure(null, null);
        SaveMarks.Configure(null, null, null);
        Directory.Delete(_root, true);
    }

    string Record => Path.Combine(_root, EarnedAchievements.Folder, "game.txt");
    string Account => Path.Combine(_root, EarnedAchievements.Folder, "game" + EarnedAchievements.AccountSuffix);
    string Save(int slot) => Path.Combine(_root, slot == 0 ? "shared.dat" : "user" + slot + ".dat");

    void Restart()
    {
        SaveMarks.Configure(Path.Combine(_root, "marks.txt"), () => _slot, Save);
        SaveMarks.NothingPending();
        EarnedAchievements.Configure(Record, Account);
    }

    void HandOver(params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Account));
        File.WriteAllLines(Account, lines);
        Restart();
    }

    string Write(int slot, string content)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content);
        SaveMarks.BeforeWrite(slot, bytes);
        File.WriteAllBytes(Save(slot), bytes);
        return SaveMarks.Hash(bytes);
    }

    /// <summary>A save from before the marks.</summary>
    string Old(int slot, string content)
    {
        File.WriteAllText(Save(slot), content);
        return SaveMarks.Hash(File.ReadAllBytes(Save(slot)));
    }

    string[] Lines() => File.Exists(Record) ? File.ReadAllLines(Record).Where(line => line.Length > 0).ToArray() : Array.Empty<string>();

    /// <summary>The awards without their times.</summary>
    string[] Awards() => Lines().Where(line => line.StartsWith("award ", StringComparison.Ordinal))
        .Select(line => string.Join(' ', line.Split(' ').Skip(1).Take(5))).ToArray();

    [Fact]
    public void An_award_is_kept_with_its_save_its_account_and_its_time()
    {
        HandOver("account abc");
        Write(1, "clean");
        long before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Assert.True(EarnedAchievements.Awarding("CHARMED"));
        string[] words = Assert.Single(Lines()).Split(' ');
        Assert.Equal(new[] { "award", "CHARMED", "1", "clean", "-", "abc" }, words.Take(6));
        Assert.InRange(long.Parse(words[6]), before, before + 60);
        Assert.Equal(".", words[7]);
    }

    [Fact]
    public void Without_a_word_from_the_launcher_the_award_names_no_account()
    {
        EarnedAchievements.Awarding("CHARMED");
        Assert.Equal(new[] { "CHARMED 1 clean - -" }, Awards());
    }

    [Fact]
    public void The_same_award_is_written_once_also_after_a_restart()
    {
        Write(1, "clean");
        EarnedAchievements.Awarding("CHARMED");
        EarnedAchievements.Awarding("CHARMED");
        Restart();
        EarnedAchievements.Awarding("CHARMED");
        Assert.Single(Lines());
        _slot = 2;
        EarnedAchievements.Awarding("CHARMED");
        Assert.Equal(new[] { "CHARMED 1 clean - -", "CHARMED 2 clean - -" }, Awards());
    }

    [Fact]
    public void Nothing_is_written_down_outside_a_game()
    {
        _slot = -1;
        Assert.True(EarnedAchievements.Awarding("CHARMED"));
        Assert.Empty(Lines());
    }

    // A switch, a command that is over, and a test command that changes the game.
    [Theory]
    [InlineData("switch")]
    [InlineData("switch turned off again")]
    [InlineData("command")]
    [InlineData("test command")]
    public void After_a_tool_the_award_is_kept_as_marked(string kind)
    {
        Write(1, "clean");
        if (kind.StartsWith("switch", StringComparison.Ordinal)) SaveMarks.ToolSet("one_hit_kill", true);
        if (kind == "switch turned off again") SaveMarks.ToolSet("one_hit_kill", false);
        if (kind == "command") SaveMarks.ToolUsed("unlock_maps");
        if (kind == "test command") SaveMarks.RunCommand("pdset hasDash true", _ => "ok");
        EarnedAchievements.Awarding("CHARMED");
        Assert.Equal(new[] { "CHARMED 1 marked - -" }, Awards());
    }

    [Theory]
    [InlineData("award_all_achievements")]
    [InlineData("achievement_award")]
    [InlineData("reset_achievements")]
    public void The_achievement_tools_write_nothing_and_a_real_award_afterwards_counts(string tool)
    {
        Write(1, "clean");
        var menu = new TweakController(new Adapter(() => Assert.True(EarnedAchievements.Awarding("CHARMED"))), new Store());
        Assert.True(menu.Initialize().Success);
        Assert.True(menu.Set(tool, "run").Success);
        Assert.Empty(Lines());

        _slot = 2;   // a save no tool was used in
        EarnedAchievements.Awarding("CHARMED");
        Assert.Equal(new[] { "CHARMED 2 clean - -" }, Awards());
    }

    [Fact]
    public void A_test_command_that_awards_writes_nothing()
    {
        SaveMarks.RunCommand("pdset hasDash true", _ => { EarnedAchievements.Awarding("CHARMED"); return "ok"; });
        Assert.Empty(Lines());
    }

    [Fact]
    public void What_a_loaded_save_contains_is_awarded_but_not_written_down()
    {
        HandOver("account abc", "unlocked ON_ACCOUNT");
        Write(1, "clean");
        EarnedAchievements.BeforeLoadCheck();
        Assert.True(EarnedAchievements.Awarding("CHARMED"));
        Assert.False(EarnedAchievements.Awarding("ON_ACCOUNT"));   // no pop-up, and not into the player's file
        EarnedAchievements.AfterLoadCheck();
        Assert.Empty(Lines());

        Assert.True(EarnedAchievements.Awarding("CHARMED"));
        Assert.Equal(new[] { "CHARMED 1 clean - abc" }, Awards());
    }

    [Fact]
    public void The_accounts_achievements_show_as_unlocked_and_leave_no_trace()
    {
        HandOver("account abc", "unlocked ON_ACCOUNT", "unlocked", "nonsense line here");
        Write(1, "clean");
        string[] before = Directory.GetFiles(_root, "*", SearchOption.AllDirectories);
        string marks = File.ReadAllText(Path.Combine(_root, "marks.txt"));
        Assert.True(EarnedAchievements.ShowUnlocked("ON_ACCOUNT"));
        Assert.True(EarnedAchievements.ShowUnlocked("on_account"));
        Assert.False(EarnedAchievements.ShowUnlocked("CHARMED"));
        Assert.False(EarnedAchievements.ShowUnlocked(null));
        Assert.Empty(Lines());
        Assert.Equal(before, Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
        Assert.Equal(marks, File.ReadAllText(Path.Combine(_root, "marks.txt")));
    }

    [Fact]
    public void The_question_before_an_award_never_stops_it()
    {
        HandOver("account abc", "unlocked ON_ACCOUNT");
        Assert.False(EarnedAchievements.AskedBeforeAward(null, "ON_ACCOUNT"));
    }

    [Fact]
    public void An_unknown_save_is_followed_until_the_player_answers()
    {
        string old = Old(1, "from before");
        EarnedAchievements.Awarding("CHARMED");
        string next = Write(1, "played on");
        Restart();
        string last = Write(1, "and on");
        EarnedAchievements.Awarding("CHARMED");   // the same save, so nothing new
        string[] lines = Lines();
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("award CHARMED 1 unknown " + old + " - ", lines[0]);
        Assert.Equal("save " + old + " " + next + " .", lines[1]);
        Assert.Equal("save " + next + " " + last + " .", lines[2]);
    }

    [Fact]
    public void Another_unknown_save_has_its_own_award()
    {
        Old(1, "one");
        Old(2, "two");
        EarnedAchievements.Awarding("CHARMED");
        _slot = 2;
        EarnedAchievements.Awarding("CHARMED");
        Assert.Equal(2, Awards().Length);
        Write(2, "two and on");
        Assert.Contains(Lines(), line => line.StartsWith("save " + SaveMarks.Hash(System.Text.Encoding.UTF8.GetBytes("two")), StringComparison.Ordinal));
    }

    [Fact]
    public void A_new_game_in_the_slot_does_not_follow_the_old_one()
    {
        Old(1, "from before");
        EarnedAchievements.Awarding("CHARMED");
        SaveMarks.BeforeClear(1);
        Write(1, "a new game");
        Assert.Single(Lines());
    }

    [Fact]
    public void A_line_cut_off_by_a_crash_is_not_read_and_spoils_no_other()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Record));
        File.WriteAllText(Record, "\naward CHARMED 1 clean - - 17");
        Restart();
        Write(1, "clean");
        EarnedAchievements.Awarding("CHARMED");
        string[] lines = Lines();
        Assert.Equal(2, lines.Length);
        Assert.EndsWith(" .", lines[1]);
    }

    [Fact]
    public void A_record_that_cannot_be_written_never_stops_the_award()
    {
        string problem = null;
        File.WriteAllText(Path.Combine(_root, "a file"), "");
        EarnedAchievements.Problem = message => problem = message;
        try
        {
            EarnedAchievements.Configure(Path.Combine(_root, "a file", "game.txt"), Account);
            Assert.True(EarnedAchievements.Awarding("CHARMED"));
            Assert.NotNull(problem);
        }
        finally { EarnedAchievements.Problem = null; }
    }

    sealed class Adapter : ITweakAdapter
    {
        readonly Action _apply;
        public Adapter(Action apply) => _apply = apply;
        public string GameId => "shared";
        public IReadOnlyList<TweakDescriptor> Descriptors { get; } = new[] { "award_all_achievements", "achievement_award", "reset_achievements" }
            .Select(id => new TweakDescriptor(id, id, TweakControlKind.Command, "TEST", id, "A command.", "run", new[] { "run" })).ToArray();
        public void CaptureBaseline() { }
        public TweakActionResult Apply(string id, string value) { _apply(); return TweakActionResult.Ok(); }
        public void RestoreBaseline() { }
        public void Tick() { }
    }

    sealed class Store : ITweakStore
    {
        readonly Dictionary<string, string> _values = new();
        public string Read(string key) => _values.TryGetValue(key, out var value) ? value : null;
        public void Write(string key, string value) => _values[key] = value;
        public void Flush() { }
    }
}
