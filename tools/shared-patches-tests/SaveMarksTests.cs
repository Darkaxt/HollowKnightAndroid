using DualSouls.Mods;
using DualSouls.Saves;
using Xunit;

namespace SharedPatches.Tests;

// SaveMarks is static, and every TweakController in the other tests reports to it.
[CollectionDefinition("SaveMarks", DisableParallelization = true)]
public sealed class SaveMarksCollection { }

[Collection("SaveMarks")]
public sealed class SaveMarksTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("save-marks").FullName;
    int _slot = -1;

    public SaveMarksTests() => Restart();

    public void Dispose()
    {
        SaveMarks.Configure(null, null, null);
        SaveMarks.Problem = null;
        Directory.Delete(_root, true);
    }

    string Marks => Path.Combine(_root, "marks", "game.txt");
    string Save(int slot) => Path.Combine(_root, "user" + slot + ".dat");

    // What a new start of the game does.
    void Restart() => SaveMarks.Configure(Marks, () => _slot, Save);

    byte[] Write(int slot, string content)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content);
        SaveMarks.BeforeWrite(slot, bytes);
        File.WriteAllBytes(Save(slot), bytes);
        return bytes;
    }

    string State(byte[] bytes) => !File.Exists(Marks) ? null : File.ReadAllLines(Marks)
        .Where(line => line.StartsWith(SaveMarks.Hash(bytes) + " ", StringComparison.Ordinal)).Select(line => line[65..]).LastOrDefault();

    [Fact]
    public void A_game_played_without_tools_stays_clean()
    {
        _slot = 1;
        Assert.Equal("clean", State(Write(1, "first")));
        Restart();
        Assert.Equal("clean", State(Write(1, "second")));
    }

    [Fact]
    public void A_tool_marks_the_save_for_good()
    {
        _slot = 1;
        Write(1, "before");
        SaveMarks.ToolSet("one_hit_kill", true);
        Assert.Equal("marked", State(Write(1, "with")));
        SaveMarks.ToolSet("one_hit_kill", false);
        Assert.Equal("marked", State(Write(1, "after")));
        Restart();
        Assert.Equal("marked", State(Write(1, "next day")));
    }

    [Fact]
    public void A_tool_used_and_switched_off_between_two_saves_still_marks()
    {
        _slot = 1;
        Write(1, "before");
        SaveMarks.ToolSet("one_hit_kill", true);
        SaveMarks.ToolsOff();
        Assert.Equal("marked", State(Write(1, "after")));
    }

    [Fact]
    public void A_tool_left_on_from_last_time_marks_the_save_it_is_used_with()
    {
        SaveMarks.ToolSet("one_hit_kill", true);   // set in the main menu, before a save is chosen
        _slot = 2;
        Assert.Equal("marked", State(Write(2, "played with it")));
    }

    [Fact]
    public void Tools_of_one_slot_leave_another_alone()
    {
        _slot = 1; SaveMarks.ToolUsed("add_geo");
        Assert.Equal("marked", State(Write(1, "one")));
        _slot = 2;
        Assert.Equal("clean", State(Write(2, "two")));
    }

    [Fact]
    public void Tools_that_only_show_something_do_not_mark()
    {
        _slot = 1;
        SaveMarks.ToolSet("health_bars", true);
        SaveMarks.ToolUsed("item_next");
        Assert.Equal("clean", State(Write(1, "one")));
    }

    [Fact]
    public void A_save_from_elsewhere_stays_unknown()
    {
        File.WriteAllText(Save(1), "from the PC");
        _slot = 1;
        Assert.Null(State(Write(1, "played on")));
    }

    [Fact]
    public void The_players_answer_counts_from_then_on()
    {
        File.WriteAllText(Save(1), "from the PC");
        Directory.CreateDirectory(Path.GetDirectoryName(Marks));
        File.WriteAllText(Marks, SaveMarks.Hash(File.ReadAllBytes(Save(1))) + " clean\n");
        _slot = 1;
        Assert.Equal("clean", State(Write(1, "played on")));
    }

    [Fact]
    public void A_marked_save_copied_to_another_slot_stays_marked()
    {
        _slot = 1; SaveMarks.ToolUsed("add_geo");
        Write(1, "rich");
        File.Copy(Save(1), Save(3));
        Restart();
        _slot = 3;
        Assert.Equal("marked", State(Write(3, "rich and further")));
    }

    [Fact]
    public void A_new_game_in_a_cleared_slot_starts_clean()
    {
        _slot = 1; SaveMarks.ToolUsed("add_geo");
        Write(1, "rich");
        _slot = -1;
        SaveMarks.BeforeClear(1);
        File.Delete(Save(1));
        _slot = 1;
        Assert.Equal("clean", State(Write(1, "new")));
    }

    byte[] Point(int slot, int number, string content)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "Restore_Points" + slot)).FullName;
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content);
        string path = Path.Combine(folder, "restoreData" + number + ".dat");
        SaveMarks.WriteRestorePoint(path, bytes);
        Assert.Equal(bytes, File.ReadAllBytes(path));
        return bytes;
    }

    [Fact]
    public void A_restore_point_has_the_mark_of_the_game_it_was_taken_from()
    {
        _slot = 1;
        Write(1, "start");
        Assert.Equal("clean", State(Point(1, 1, "early")));
        SaveMarks.ToolUsed("give_all");
        Assert.Equal("marked", State(Point(1, 2, "late")));
        Assert.Equal("clean", State(Point(2, 1, "of an empty slot")));

        File.WriteAllText(Save(3), "from the PC");
        Assert.Null(State(Point(3, 1, "taken from it")));
    }

    [Fact]
    public void A_restore_point_is_written_whatever_happens_to_its_mark()
    {
        string problem = null;
        SaveMarks.Problem = text => problem = text;
        SaveMarks.WriteRestorePoint(Path.Combine(_root, "elsewhere.dat"), new byte[] { 1 });
        Assert.True(File.Exists(Path.Combine(_root, "elsewhere.dat")));
        Assert.NotNull(problem);
    }

    [Fact]
    public void Going_back_to_a_restore_point_takes_the_worst_mark_there_is()
    {
        byte[] Back(int slot, string content) { SaveMarks.BeforeRestore(slot); return Write(slot, content); }

        Write(1, "clean"); Point(1, 1, "clean too");
        Assert.Equal("clean", State(Back(1, "restored")));

        // Another run's marked point beside a clean save, as after a save came down from the cloud.
        SaveMarks.ToolSet("one_hit_kill", true);
        Point(1, 2, "with a tool");
        Restart();
        Assert.Equal("clean", State(Write(1, "played on")));
        Assert.Equal("marked", State(Back(1, "restored again")));
        Assert.Equal("marked", State(Write(1, "played on from there")));

        Write(2, "clean as well"); Point(2, 1, "known");
        File.WriteAllText(Path.Combine(_root, "Restore_Points2", "restoreData9.dat"), "from the PC");
        Assert.Null(State(Back(2, "nobody knows")));

        // The save itself is broken or gone.
        SaveMarks.ToolSet("one_hit_kill", true);
        Point(3, 1, "all that is left");
        Restart();
        Assert.Equal("marked", State(Back(3, "rescued")));

        // An older version's copy lies beside the save.
        File.WriteAllText(Path.Combine(_root, "user4_1.0.1.dat"), "unknown copy");
        Assert.Null(State(Back(4, "from the copy")));
    }

    [Fact]
    public void A_line_cut_short_does_not_swallow_the_next()
    {
        _slot = 1;
        Write(1, "one");
        File.AppendAllText(Marks, "0123abc");
        byte[] two = Write(1, "two");
        Assert.Equal("clean", State(two));
        Restart();
        Assert.Equal("clean", State(Write(1, "three")));
    }

    [Fact]
    public void The_file_does_not_grow_for_ever()
    {
        _slot = 1;
        for (int i = 0; i < 1500; i++) Write(1, "save " + i);
        Assert.InRange(File.ReadAllLines(Marks).Count(line => line.Length > 0), 1, 601);
        Assert.Equal("clean", State(Write(1, "last")));
    }

    [Fact]
    public void Trouble_with_the_marks_never_reaches_the_game()
    {
        string problem = null;
        SaveMarks.Problem = text => problem = text;
        File.WriteAllText(Path.Combine(_root, "marks"), "a file where the folder should be");
        _slot = 1;
        Write(1, "one");
        Assert.NotNull(problem);
    }

    // What a test sees in the folder: the marks of a slot nobody plays must outlive those of the one played.
    void PlayOn(int slot, int saves)
    {
        _slot = slot;
        for (int i = 0; i < saves; i++) Write(slot, "slot " + slot + " save " + i);
    }

    [Fact]
    public void A_marked_save_stays_marked_however_long_another_slot_is_played()
    {
        _slot = 2; SaveMarks.ToolUsed("add_geo");
        byte[] rich = Write(2, "rich");
        byte[] cloudCopy = Write(2, "rich, only in the cloud by now");
        Write(2, "rich and further");
        PlayOn(1, 1300);
        Restart();
        Assert.Equal("marked", State(rich));
        Assert.Equal("marked", State(cloudCopy));
        _slot = 2;
        Assert.Equal("marked", State(Write(2, "played again")));
    }

    [Fact]
    public void A_clean_save_and_its_backup_stay_clean_however_long_another_slot_is_played()
    {
        _slot = 3;
        byte[] backup = Write(3, "early");
        File.WriteAllBytes(Save(3) + ".bak1", backup);
        byte[] parked = Write(3, "parked");
        PlayOn(1, 1300);
        Restart();
        Assert.Equal("clean", State(backup));
        Assert.Equal("clean", State(parked));
        _slot = 3;
        Assert.Equal("clean", State(Write(3, "played again")));
    }

    [Fact]
    public void A_replacement_cut_short_loses_no_mark()
    {
        _slot = 1; SaveMarks.ToolUsed("add_geo");
        byte[] rich = Write(1, "rich");
        File.Move(Marks, Marks + ".new");
        Restart();
        Assert.Equal("marked", State(Write(1, "played on")));
        Assert.Equal("marked", State(rich));
        Assert.False(File.Exists(Marks + ".new"));
    }

    [Theory]
    [InlineData("pdset hasDash true", "ok", "marked")]
    [InlineData("PDSET hasDash true", "ok", "marked")]
    [InlineData("pdset hasDash true", "error halfway", "marked")]
    [InlineData("fsm send X|Y|GO", "ok", "marked")]
    [InlineData("crest unlock Hunter", "ok", "marked")]
    [InlineData("crest equip 0 Pin", "ok equipped", "marked")]
    [InlineData("crest equip 0 Pin", "error not at a bench", "clean")]
    [InlineData("crest equip 0 Pin", null, "clean")]
    [InlineData("crest tools Red", "ok", "clean")]
    [InlineData("charm give 1", "ok", "marked")]
    [InlineData("charm equip 1", "ok", "marked")]
    [InlineData("charm equip 1", "error Rest at a bench", "clean")]
    [InlineData("charm list", "ok", "clean")]
    [InlineData("pdlist scenesMapped Town", "ok", "marked")]
    [InlineData("delivery give Flower", "ok", "marked")]
    [InlineData("delivery hit", "ok", "marked")]
    [InlineData("delivery break", "ok", "marked")]
    [InlineData("delivery list", "ok", "clean")]
    [InlineData("delivery state", "ok", "clean")]
    [InlineData("companion 0", "ok", "clean")]
    [InlineData("dash", "ok", "marked")]
    [InlineData("dash hit", "ok", "marked")]
    [InlineData("dash state", "ok", "clean")]
    [InlineData("save", "ok", "clean")]
    [InlineData("report", "ok", "clean")]
    public void A_test_command_that_changes_the_game_marks(string line, string reply, string expected)
    {
        _slot = 1;
        Assert.Equal(reply, SaveMarks.RunCommand(line, given => { Assert.Equal(line, given); return reply; }));
        Assert.Equal(expected, State(Write(1, line)));
    }

    [Fact]
    public void A_save_the_command_writes_itself_is_marked_too()
    {
        _slot = 1;
        byte[] written = null;
        SaveMarks.RunCommand("travel Town left1", _ => { written = Write(1, "saved on the way"); return "ok"; });
        Assert.Equal("marked", State(written));
    }

    [Fact]
    public void A_test_starts_a_new_game_only_in_an_empty_slot()
    {
        Assert.Null(SaveMarks.WhyNotFree(1));
        File.WriteAllText(Save(1), "someone's game");
        Assert.Contains("holds a save", SaveMarks.WhyNotFree(1));
        Assert.Null(SaveMarks.WhyNotFree(2));
        Directory.CreateDirectory(Save(2));   // nothing a game could write to
        Assert.NotNull(SaveMarks.WhyNotFree(2));

        SaveMarks.Configure(Marks, () => _slot, slot => Path.Combine(_root, "not there yet", "user" + slot + ".dat"));
        Assert.Null(SaveMarks.WhyNotFree(1));
        // A file in the way of the folder: Directory.Exists only says no, as it does without permission.
        File.WriteAllText(Path.Combine(_root, "blocked"), "");
        SaveMarks.Configure(Marks, () => _slot, slot => Path.Combine(_root, "blocked", "user" + slot + ".dat"));
        Assert.Contains("cannot be checked", SaveMarks.WhyNotFree(1));
        SaveMarks.Configure(Marks, () => _slot, _ => throw new IOException("unreadable"));
        Assert.Contains("cannot be checked", SaveMarks.WhyNotFree(1));
        SaveMarks.Configure(Marks, () => _slot, null);
        Assert.NotNull(SaveMarks.WhyNotFree(1));
    }

    [Fact]
    public void A_test_loads_only_a_slot_that_holds_a_save()
    {
        Assert.Equal("slot 1 is empty", SaveMarks.WhyNotLoadable(1));
        File.WriteAllText(Save(1), "a game");
        Assert.Null(SaveMarks.WhyNotLoadable(1));
        Directory.CreateDirectory(Save(2));   // a folder is no save, and no free slot either
        Assert.Contains("cannot be checked", SaveMarks.WhyNotLoadable(2));
        Assert.Contains("cannot be checked", SaveMarks.WhyNotFree(2));
        SaveMarks.Configure(Marks, () => _slot, _ => throw new IOException("unreadable"));
        Assert.Contains("cannot be checked", SaveMarks.WhyNotLoadable(1));
        SaveMarks.Configure(Marks, () => _slot, null);
        Assert.NotNull(SaveMarks.WhyNotLoadable(1));
    }

    [Fact]
    public void The_tools_menu_reports_what_it_does()
    {
        var controller = new TweakController(new Tools(), new Store());
        Assert.True(controller.Initialize().Success);
        _slot = 1;
        Assert.Equal("clean", State(Write(1, "untouched")));
        Assert.True(controller.Set("open", "run").Pending);
        Assert.Equal("clean", State(Write(1, "a list opened and left")));
        Assert.True(controller.Set("give", "run").Success);
        Assert.Equal("marked", State(Write(1, "given")));

        _slot = 2;
        Assert.True(controller.Set("easy", "on").Success);
        Assert.Equal("marked", State(Write(2, "easy")));
        Assert.True(controller.Set("easy", "off").Success);

        _slot = 3;
        Assert.Equal("clean", State(Write(3, "all off")));
    }

    sealed class Tools : ITweakAdapter
    {
        public string GameId => "tools";
        public IReadOnlyList<TweakDescriptor> Descriptors { get; } = new[]
        {
            new TweakDescriptor("easy", "TEST", "EASY", "A switch.", "off", new[] { "off", "on" }),
            new TweakDescriptor("give", "give", TweakControlKind.Command, "TEST", "GIVE", "A command.", "run", new[] { "run" }),
            new TweakDescriptor("open", "open", TweakControlKind.Command, "TEST", "OPEN", "A list.", "run", new[] { "run" }),
        };
        public void CaptureBaseline() { }
        public TweakActionResult Apply(string id, string value) =>
            id == "open" ? TweakActionResult.PendingResult(1) : TweakActionResult.Ok();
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
