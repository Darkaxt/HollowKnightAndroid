/// <summary>
/// The pages of the lower screen, switched while the game runs: L3 and R3 together, or the test command.
/// Off leaves the health display alone in its band and the rest of the panel black; the display itself
/// keeps running. The choice lasts until the game is closed, over what the configuration says.
/// With a plugin that has a settings window, the two sticks open that window instead (the BepInEx
/// layer's ModMenu, which says so in this variable).
/// </summary>
public sealed class DsCompanion
{
    public const string Usage = "error companion <0|1|config>";

    public const string SticksTaken = "DUALSOULS_STICKS_TAKEN";

    readonly System.Func<string, string> _variable;
    bool? _chosen;
    bool _held;

    public DsCompanion() : this(System.Environment.GetEnvironmentVariable) { }
    public DsCompanion(System.Func<string, string> variable) { _variable = variable; }

    public bool On(bool configured) { return _chosen ?? configured; }

    /// <summary>For the reports: 0 or 1, or -1 while the configuration decides.</summary>
    public int Chosen { get { return _chosen.HasValue ? (_chosen.Value ? 1 : 0) : -1; } }

    /// <summary>Call every frame. True on the frame both sticks are pressed in, which switched it.</summary>
    public bool Poll(bool bothSticks, bool configured)
    {
        bool pressed = bothSticks && !_held && _variable(SticksTaken) != "1";
        _held = bothSticks;
        if (pressed) _chosen = !On(configured);
        return pressed;
    }

    public string Command(string[] words)
    {
        string value = words.Length > 1 ? words[1] : "";
        if (value == "config") _chosen = null;
        else if (value == "1") _chosen = true;
        else if (value == "0") _chosen = false;
        else return Usage;
        return "ok companion=" + Chosen;
    }
}
