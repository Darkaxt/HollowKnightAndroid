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
        SaveMarks.SlotCleared = null;
        Directory.Delete(_root, true);
    }

    string Marks => Path.Combine(_root, "marks", "game.txt");
    string Save(int slot) => Path.Combine(_root, slot == 0 ? "shared.dat" : "user" + slot + ".dat");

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

    // The game changes a value in memory and writes the file at once, later or on another thread.
    byte[] WriteShared(string content)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(content);
        SaveMarks.BeforeSharedWrite(Save(0), bytes);
        File.WriteAllBytes(Save(0), bytes);
        return bytes;
    }

    byte[] Earn(string content)
    {
        SaveMarks.SharedChanged();
        return WriteShared(content);
    }

    byte[] Tooled(string content) => SaveMarks.While("unlock_extra_modes", () => Earn(content));

    [Fact]
    public void Shared_progress_earned_without_tools_stays_clean()
    {
        Assert.Equal("clean", State(Earn("a menu style")));
        _slot = 1; Write(1, "one");
        Assert.Equal("clean", State(Earn("an achievement")));
        Restart();
        Assert.Equal("clean", State(Earn("another")));
    }

    [Fact]
    public void Unlocking_modes_from_the_main_menu_marks_shared_progress_for_good_and_no_slot()
    {
        Earn("before");
        Assert.Equal("marked", State(Tooled("unlocked")));
        Restart();
        Assert.Equal("marked", State(Earn("a menu style")));
        _slot = 1;
        Assert.Equal("clean", State(Write(1, "one")));
    }

    [Fact]
    public void Shared_progress_earned_with_a_tool_on_is_marked()
    {
        SaveMarks.ToolSet("one_hit_kill", true);
        _slot = 1;
        Assert.Equal("marked", State(Earn("an achievement")));
    }

    [Fact]
    public void Shared_progress_earned_in_a_marked_save_is_marked_the_next_day_too()
    {
        _slot = 1; SaveMarks.ToolUsed("add_geo"); Write(1, "rich");
        Restart();
        Assert.Equal("marked", State(Earn("an achievement")));
    }

    [Fact]
    public void What_was_earned_in_a_marked_save_counts_when_it_is_written_from_the_main_menu()
    {
        _slot = 1; SaveMarks.ToolUsed("add_geo"); Write(1, "rich");
        SaveMarks.SharedChanged();
        _slot = -1;
        SaveMarks.BeforeClear(1);
        Assert.Equal("marked", State(Earn("with a menu style")));
    }

    [Fact]
    public void What_is_not_written_yet_leaves_the_mark_of_the_file_alone()
    {
        byte[] modes = Earn("modes");
        SaveMarks.While("achievement_award", () => { SaveMarks.SharedChanged(); return true; });
        Assert.Equal("clean", State(modes));
        Assert.Equal("marked", State(WriteShared("awarded")));
    }

    [Fact]
    public void Playing_a_marked_save_without_earning_anything_leaves_shared_progress_alone()
    {
        Earn("modes");
        _slot = 1; SaveMarks.ToolUsed("add_geo"); Write(1, "rich");
        _slot = -1;
        Assert.Equal("clean", State(Earn("a menu style")));
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("marked")]
    [InlineData(null)]
    public void A_menu_style_chosen_with_switches_on_keeps_what_the_shared_file_was(string before)
    {
        File.WriteAllText(Save(0), "modes");
        if (before != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Marks));
            File.WriteAllText(Marks, SaveMarks.Hash(File.ReadAllBytes(Save(0))) + " " + before + "\n");
        }
        SaveMarks.ToolSet("one_hit_kill", true);
        Assert.Equal(before, State(Earn("a menu style")));
    }

    [Fact]
    public void Shared_progress_earned_in_an_unknown_save_is_unknown_but_never_less_than_marked()
    {
        File.WriteAllText(Save(1), "from the PC");
        Earn("modes");
        _slot = 1;
        Assert.Null(State(Earn("an achievement")));
        Assert.Equal("marked", State(Tooled("unlocked")));
    }

    [Fact]
    public void The_games_backup_counts_when_the_shared_file_is_gone()
    {
        Tooled("unlocked");
        File.Move(Save(0), Save(0) + ".bak");
        Restart();
        Assert.Equal("marked", State(WriteShared("read from the backup")));
        File.Delete(Save(0));
        File.WriteAllText(Save(0) + ".bak", "from the PC");
        Assert.Null(State(WriteShared("nobody knows")));
    }

    [Fact]
    public void The_shared_file_stays_clean_however_long_a_slot_is_played()
    {
        byte[] modes = Earn("modes");
        PlayOn(1, 1300);
        Restart();
        PlayOn(1, 700);
        Assert.Equal("clean", State(modes));
        _slot = -1;
        Assert.Equal("clean", State(Earn("a menu style")));
    }

    [Fact]
    public void Only_the_shared_file_counts_and_no_trouble_reaches_the_game()
    {
        SaveMarks.BeforeSharedWrite(Path.Combine(_root, "other.dat"), new byte[] { 1 });
        Assert.False(File.Exists(Marks));
        string problem = null;
        SaveMarks.Problem = text => problem = text;
        SaveMarks.Configure(Marks, () => throw new InvalidOperationException("another thread"), Save);
        SaveMarks.SharedChanged();
        Assert.NotNull(problem);
        Assert.Null(State(WriteShared("nobody knows from where")));
        File.Delete(Save(0));
        SaveMarks.Configure(Marks, () => 1, _ => throw new IOException("unreadable"));
        SaveMarks.SharedChanged();
        SaveMarks.BeforeSharedWrite(Save(0), new byte[] { 1 });
        SaveMarks.BeforeSharedWrite(null, null);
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

    // #264: a preset marks from its first change on, whatever comes of it.
    [Theory]
    [InlineData("preset load 1", true, "ok Preset 1 loaded", "marked")]
    [InlineData("PRESET load 1", true, "error Preset 1 could not be loaded", "marked")]
    [InlineData("preset load 1", false, "error Preset 1 is empty", "clean")]
    [InlineData("preset load 1", false, "error Rest at a bench", "clean")]
    [InlineData("preset step 1", true, "preset built=True active=2", "marked")]
    [InlineData("preset step -1", true, "error Preset 3 could not be loaded", "marked")]
    [InlineData("preset step 1", false, "error Rest at a bench", "clean")]
    [InlineData("preset step 1", false, "preset built=True active=2", "clean")]   // never used before: a copy of what is worn
    [InlineData("preset pos 1 2", false, "preset built=True active=1", "clean")]
    [InlineData("preset tree", false, "tree of Tools", "clean")]
    [InlineData("preset save 1", false, "ok Preset 1 saved (3 tools)", "clean")]
    [InlineData("preset", false, "preset built=True active=1", "clean")]
    public void A_preset_loaded_by_command_marks_once_it_changes_the_equipment(string line, bool begins, string reply, string expected)
    {
        _slot = 1;
        byte[] during = null;
        Assert.Equal(reply, SaveMarks.RunCommand(line, _ =>
        {
            Assert.Equal("clean", State(Write(1, "checked")));
            if (begins) SaveMarks.EquipmentChanges();
            during = Write(1, "during");
            return reply;
        }));
        Assert.Equal(expected, State(during));
        Assert.Equal(expected, State(Write(1, "after")));
    }

    [Fact]
    public void A_preset_chosen_in_the_pages_marks_nothing_also_after_a_command()
    {
        _slot = 1;
        SaveMarks.EquipmentChanges();
        SaveMarks.RunCommand("preset load 1", _ => "error Preset 1 is empty");
        SaveMarks.EquipmentChanges();
        SaveMarks.RunCommand("preset step 1", _ => "error Rest at a bench");
        SaveMarks.EquipmentChanges();
        Assert.Throws<IOException>(() => SaveMarks.RunCommand("preset load 1", _ => throw new IOException("unreadable")));
        SaveMarks.EquipmentChanges();
        Assert.Equal("clean", State(Write(1, "played")));
    }

    // #257: during it, and after it for what the game only saves later, such as at the end of the credits.
    [Theory]
    [InlineData("voice scene 48 next", "marked")]
    [InlineData("voice scene 48 reset", "marked")]
    [InlineData("voice scene grub next", "marked")]
    [InlineData("voice scene grub reset", "marked")]
    [InlineData("voice scene 49 beat", "marked")]
    [InlineData("voice scene 49 talk", "marked")]
    [InlineData("voice scene 49 flower", "marked")]
    [InlineData("voice scene 49 broken", "marked")]
    [InlineData("voice scene 49 reset", "marked")]
    [InlineData("voice scene lurker beat", "marked")]
    [InlineData("voice scene lurker talk", "marked")]
    [InlineData("voice scene lurker flower", "marked")]
    [InlineData("voice scene lurker broken", "marked")]
    [InlineData("voice scene lurker reset", "marked")]
    [InlineData("voice extras credits ending", "marked")]
    [InlineData("  VOICE  Scene 49   FLOWER ", "marked")]
    [InlineData("Voice extras  CREDITS   Ending", "marked")]
    [InlineData("voice scene 49 flower please", "marked")]
    [InlineData("voice", "clean")]
    [InlineData("voice off", "clean")]
    [InlineData("voice play x", "clean")]
    [InlineData("voice play voice scene 49 flower", "clean")]
    [InlineData("voice list flower", "clean")]
    [InlineData("voice page open", "clean")]
    [InlineData("voice scene", "clean")]
    [InlineData("voice scene status", "clean")]
    [InlineData("voice scene 48", "clean")]
    [InlineData("voice scene 49", "clean")]
    [InlineData("voice scene lurker", "clean")]
    [InlineData("voice scene 49 dream", "clean")]
    [InlineData("voice scene 51 3", "clean")]
    [InlineData("voice extras", "clean")]
    [InlineData("voice extras credits", "clean")]
    [InlineData("voice extras credits extras", "clean")]
    [InlineData("voice extras title alt", "clean")]
    [InlineData("voice extras achievements award Kindness", "clean")]
    public void A_voice_command_that_changes_the_save_marks_it_at_once(string line, string expected)
    {
        _slot = 1;
        Assert.Equal("clean", State(Write(1, "before")));
        byte[] during = null;
        string shared = null;
        SaveMarks.RunCommand(line, given =>
        {
            Assert.Equal(line, given);
            during = Write(1, "during");
            shared = State(Earn("during"));
            return "ok";
        });
        Assert.Equal(expected, State(during));
        Assert.Equal(expected, shared);
        Assert.Equal(expected, State(Write(1, "after")));
        Assert.Equal(expected, State(Earn("after")));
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
    public void A_cleared_slot_is_passed_on_and_no_trouble_reaches_the_game()
    {
        int cleared = 0;
        string problem = null;
        SaveMarks.Problem = text => problem = text;
        SaveMarks.SlotCleared = slot => { cleared = slot; throw new IOException("in use"); };
        SaveMarks.BeforeClear(2);
        Assert.Equal(2, cleared);
        Assert.Contains("in use", problem);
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

    // Hollow Knight writes the shared file inside the call, Silksong on another thread after it.
    [Theory]
    [InlineData("achievement_award", true, "marked")]
    [InlineData("achievement_award", false, "marked")]
    [InlineData("award_all_achievements", true, "marked")]
    [InlineData("award_all_achievements", false, "marked")]
    [InlineData("reset_achievements", true, "marked")]
    [InlineData("reset_achievements", false, "marked")]
    [InlineData("unlock_extra_modes", true, "marked")]
    [InlineData("achievement_next", true, "clean")]
    public void A_command_marks_shared_progress_before_the_game_writes_it(string id, bool inside, string expected)
    {
        string atTheWrite = null;
        var controller = Menu(_ =>
        {
            SaveMarks.SharedChanged();
            if (inside) atTheWrite = State(WriteShared("by the tool"));
            return TweakActionResult.Ok();
        });
        Earn("modes");
        Assert.True(controller.Set(id, "run").Success);
        if (!inside) atTheWrite = State(WriteShared("by the tool"));
        Assert.Equal(expected, atTheWrite);
        Restart();
        Assert.Equal(expected, State(Earn("a menu style")));
    }

    [Fact]
    public void A_command_that_never_comes_back_leaves_marked_shared_progress()
    {
        byte[] written = null;
        var controller = Menu(_ => { written = Earn("awarded"); throw new InvalidOperationException("the game is gone"); });
        Earn("modes");
        Assert.False(controller.Set("award_all_achievements", "run").Success);
        Restart();
        Assert.Equal("marked", State(written));
        Assert.Equal("marked", State(Earn("a menu style")));
    }

    [Fact]
    public void A_command_that_changed_nothing_marks_nothing_shared()
    {
        var controller = Menu(_ => TweakActionResult.Fail("Pick an achievement first."));
        byte[] modes = Earn("modes");
        Assert.False(controller.Set("achievement_award", "run").Success);
        Assert.Equal("clean", State(modes));
        Assert.Equal("clean", State(Earn("a menu style")));   // the command is over
    }

    [Fact]
    public void A_tool_used_after_an_honest_unlock_leaves_it_clean_until_the_next_change()
    {
        var controller = Menu(_ => TweakActionResult.Ok());
        _slot = 1; Write(1, "one");
        byte[] honest = Earn("an honest unlock");
        Assert.True(controller.Set("game_speed", "on").Success);
        Assert.True(controller.Set("game_speed", "off").Success);
        Assert.True(controller.Set("unlock_maps", "run").Success);
        SaveMarks.RunCommand("pdset hasDash true", _ => "ok");
        Assert.Equal("clean", State(honest));
        Assert.Equal("marked", State(Earn("an achievement")));
        Assert.Equal("clean", State(honest));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void A_command_still_under_way_marks_what_changes_until_it_ends(int slot)
    {
        var controller = Menu(_ => TweakActionResult.PendingResult(7));
        _slot = slot;
        Assert.True(controller.Set("load_from_slot", "run").Pending);
        Assert.Equal("marked", State(Earn("while it loads")));
    }

    [Fact]
    public void A_command_that_was_left_or_belongs_to_an_earlier_menu_no_longer_counts()
    {
        var controller = Menu(_ => TweakActionResult.PendingResult(7));
        Assert.True(controller.Set("load_from_slot", "run").Pending);
        controller.CompletePending("load_from_slot", 7, TweakActionResult.Fail("left"));
        Assert.Equal("clean", State(Earn("after leaving")));

        Assert.True(controller.Set("load_from_slot", "run").Pending);
        Assert.True(controller.Reset().Success);
        Assert.Equal("clean", State(Earn("after a reset")));

        Assert.True(controller.Set("load_from_slot", "run").Pending);
        Menu(_ => TweakActionResult.Ok());
        Assert.Equal("clean", State(Earn("in a new menu")));
    }

    [Fact]
    public void A_new_start_forgets_a_command_still_under_way()
    {
        var controller = Menu(_ => TweakActionResult.PendingResult(7));
        Assert.True(controller.Set("load_from_slot", "run").Pending);
        Restart();
        Assert.Equal("clean", State(Earn("after the start")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("the scene did not open")]
    [InlineData("the time limit ran out")]
    public void A_load_marks_the_save_from_its_start_however_it_ends(string failure)
    {
        var controller = Menu(_ => TweakActionResult.PendingResult(7));
        _slot = 1;
        Assert.Equal("clean", State(Write(1, "before")));
        Assert.True(controller.Set("load_from_slot", "run").Pending);
        if (failure != null) controller.CompletePending("load_from_slot", 7, TweakActionResult.Fail(failure));
        Assert.Equal("marked", State(Write(1, "what was loaded")));
    }

    [Fact]
    public void A_refused_load_marks_nothing()
    {
        var controller = Menu(_ => TweakActionResult.Fail("The selected save-state slot is empty."));
        _slot = 1;
        Assert.False(controller.Set("load_from_slot", "run").Success);
        Assert.Equal("clean", State(Write(1, "as before")));
    }

    [Fact]
    public void Tools_taken_back_at_the_end_of_a_session_count_while_that_works()
    {
        bool ending = false;
        byte[] written = null;
        var adapter = new SharedAdapter(_ => TweakActionResult.Ok(), () => { if (ending) written = Earn("at the end"); });
        var session = new TweakSession(() => true, () => adapter, new Store(), 5);
        session.Tick();
        Assert.True(session.IsReady);
        Assert.Equal("clean", State(Earn("before")));
        ending = true;
        session.Dispose();
        Assert.NotNull(written);
        Assert.Equal("marked", State(written));
    }

    [Fact]
    public void Switches_set_at_the_start_and_taken_back_count_while_they_work()
    {
        var store = new Store();
        store.Write("dualsouls.mods.shared.value.game_speed", "on");
        byte[] written = null;
        var adapter = new SharedAdapter(_ => { written = Earn("at the start"); return TweakActionResult.Ok(); });
        Assert.True(new TweakController(adapter, store).Initialize().Success);
        Assert.Equal("marked", State(written));

        File.Delete(Save(0)); File.Delete(Marks); Restart();
        var controller = Menu(_ => TweakActionResult.Ok(), () => written = Earn("at the reset"));
        Assert.True(controller.Reset().Success);
        Assert.Equal("marked", State(written));
    }

    [Theory]
    [InlineData("pdset hasDash true", "ok", "marked")]
    [InlineData("charm equip 1", "ok", "marked")]
    [InlineData("charm equip 1", "error halfway", "marked")]
    [InlineData("dash state", "ok", "clean")]
    public void A_test_command_marks_shared_progress_in_time(string line, string reply, string expected)
    {
        string atTheWrite = null;
        SaveMarks.RunCommand(line, _ => { atTheWrite = State(Earn("by the command")); return reply; });
        Assert.Equal(expected, atTheWrite);
    }

    [Fact]
    public void Tools_within_tools_count_until_the_last_one_ends()
    {
        SaveMarks.While("award_all_achievements", () =>
        {
            SaveMarks.While("unlock_maps", () => true);
            Assert.Equal("marked", State(Earn("inside")));
            return true;
        });
    }

    static TweakController Menu(Func<string, TweakActionResult> apply, Action restore = null)
    {
        var controller = new TweakController(new SharedAdapter(apply, restore), new Store());
        Assert.True(controller.Initialize().Success);
        return controller;
    }

    sealed class SharedAdapter : ITweakAdapter
    {
        readonly Func<string, TweakActionResult> _apply;
        readonly Action _restore;
        public SharedAdapter(Func<string, TweakActionResult> apply, Action restore = null) { _apply = apply; _restore = restore; }
        public string GameId => "shared";
        public IReadOnlyList<TweakDescriptor> Descriptors { get; } = new[]
            { "achievement_award", "award_all_achievements", "reset_achievements", "achievement_next", "unlock_extra_modes", "unlock_maps", "load_from_slot" }
            .Select(id => new TweakDescriptor(id, id, TweakControlKind.Command, "TEST", id, "A command.", "run", new[] { "run" }))
            .Append(new TweakDescriptor("game_speed", "TEST", "GAME SPEED", "A switch.", "off", new[] { "off", "on" })).ToArray();
        public void CaptureBaseline() { }
        public TweakActionResult Apply(string id, string value) => _apply(id);
        public void RestoreBaseline() => _restore?.Invoke();
        public void Tick() { }
    }

    [Fact]
    public void The_tools_menu_reports_what_it_does()
    {
        var controller = new TweakController(new Tools(), new Store());
        Assert.True(controller.Initialize().Success);
        _slot = 1;
        Assert.Equal("clean", State(Write(1, "untouched")));
        Assert.True(controller.Set("open", "run").Pending);
        Assert.Equal("clean", State(Write(1, "a list opened")));
        controller.CompletePending("open", 1, TweakActionResult.Fail("left"));
        Assert.Equal("clean", State(Write(1, "and left")));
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
            new TweakDescriptor("open", "open", TweakControlKind.Route, "TEST", "OPEN", "A list.", "run", new[] { "run" }),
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
