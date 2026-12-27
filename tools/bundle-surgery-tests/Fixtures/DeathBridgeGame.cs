// A stand-in for the parts of Silksong's Assembly-CSharp.dll the death bridge
// touches: the same names and the same Die shape, none of the game's code. The
// bridge tests rewrite this test assembly itself, so the shape comes from the
// real C# compiler (the project is optimized for that reason).
#nullable disable
#pragma warning disable CS0649, CS0169, CS0414
using System.Collections;
using GlobalEnums;

namespace GlobalEnums
{
    public enum GameState { INACTIVE, MAIN_MENU, LOADING, ENTERING_LEVEL, PLAYING, PAUSED }
    public enum PermadeathModes { Off, On, Dead }
}

namespace GlobalSettings
{
    public static class Demo { public static int MaxDeathCount => 0; }
}

public static class DemoHelper { public static bool IsDemoMode => false; }

public class PlayerData { public PermadeathModes permadeathMode; }

public class HeroControllerStates { public bool dead, hazardDeath, hazardRespawning; }

public class GameManager
{
    public static GameManager SilentInstance { get; set; }
    public GameState GameState { get; set; } = GameState.PLAYING;
    public PlayerData playerData = new();
    public bool isPaused;
    private int heroDeathCount;
    public bool MemoryScene;
    public bool HasFinishedEnteringScene => true;
    public bool IsInSceneTransition => false;
    public bool IsLoadingSceneTransition => false;
    public bool IsGameplayScene() => true;
    public bool IsMemoryScene() => MemoryScene;
    public IEnumerator PlayerDead(float waitTime) { yield return waitTime; }
}

public class HeroController
{
    public static HeroController SilentInstance { get; set; }
    public GameManager gm;
    public HeroControllerStates cState = new();
    public bool controlReqlinquished;
    public string respawn;
    public bool CanInput() => true;
    void StartCoroutine(IEnumerator routine) { }

    public IEnumerator Die(bool nonLethal, bool frostDeath)
    {
        if (cState.dead) yield break;
        bool memory = gm.IsMemoryScene();
        if (memory)
        {
            nonLethal = true;
        }
        if (nonLethal)
        {
            respawn = "marker";
        }
        else if (gm.playerData.permadeathMode == PermadeathModes.On)
        {
            gm.playerData.permadeathMode = PermadeathModes.Dead;
        }
        cState.dead = true;
        respawn += Prefab(nonLethal, memory, frostDeath);
        float deathWait = frostDeath ? 5.1f : 4.1f;
        yield return null;
        StartCoroutine(gm.PlayerDead(deathWait));
        if (!frostDeath) yield return 2.45f;
    }

    static string Prefab(bool nonLethal, bool memory, bool frost) => nonLethal && memory && frost ? "a" : "b";
}
