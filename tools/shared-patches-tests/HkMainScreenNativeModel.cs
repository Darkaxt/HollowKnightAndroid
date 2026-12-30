using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DualSouls.Mods;
using DualSouls.Mods.HollowKnight;

// What HollowKnightModsRuntime, HollowKnightMainScreen, HkStageHooks and HkHeroLight ask of Unity and the game. Those
// are the complete production files (generate_hk_main_screen_fixture.py); the functions they call are counted.
namespace HkMainScreenModel
{
    public static class World
    {
        public static readonly Dictionary<string, int> Calls = new();
        public static readonly HashSet<string> Failing = new();
        public static readonly List<string> Warnings = new();
        public static void Called(string name)
        {
            Calls[name] = Calls.GetValueOrDefault(name) + 1;
            if (Failing.Contains(name)) throw new InvalidOperationException("modeled failure of " + name);
        }
    }

    public class Object
    {
        public static T FindFirstObjectByType<T>() where T : class => GameCameras.Existing as T;
    }
    public class MonoBehaviour : Object
    {
        public GameObject gameObject;
        public static void DontDestroyOnLoad(GameObject value) { }
        public static void Destroy(GameObject value) => value.Destroy();
    }
    public sealed class GameObject : Object
    {
        // What the scene holds by name, and the object tagged as the hero's light.
        public static readonly Dictionary<string, GameObject> Scene = new();
        public static GameObject HeroLight;
        public static GameObject Find(string name) => Scene.TryGetValue(name, out var found) && found.activeSelf ? found : null;
        // Asked in every frame the light is applied, for as long as there is none.
        public static GameObject FindGameObjectWithTag(string tag) { World.Called("light"); return HeroLight; }
        public bool activeSelf { get; private set; } = true;
        public readonly Transform transform;
        public readonly Camera camera = new();
        public readonly SpriteRenderer renderer = new();
        public int Switched;
        public void SetActive(bool value) { activeSelf = value; Switched++; }
        public T GetComponent<T>() where T : class => camera as T ?? renderer as T;
        readonly List<object> components = new();
        public GameObject(string name) { transform = new Transform(this); }
        public T AddComponent<T>() where T : MonoBehaviour, new()
        {
            var item = new T { gameObject = this };
            components.Add(item);
            Invoke(item, "Awake");
            return item;
        }
        public static void Invoke(object item, string method) => item.GetType()
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(item, null);
        public void Destroy()
        {
            foreach (object item in components.ToArray()) Invoke(item, "OnDestroy");
            components.Clear();
        }
    }
    public sealed class Transform : Object
    {
        readonly GameObject _of;
        public Transform(GameObject of) { _of = of; }
        public Vector3 localScale = Vector3.one;
        public T GetComponent<T>() where T : class => _of.GetComponent<T>();
    }
    public sealed class Camera : Object { public bool enabled = true; }
    public sealed class SpriteRenderer : Object { public Sprite sprite = new(); public Color color = new() { a = 1f }; }
    public sealed class Sprite : Object
    {
        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float pixelsPerUnit) => new();
    }
    public struct Color { public float r, g, b, a; }
    public readonly record struct Color32(byte r, byte g, byte b, byte a);
    public readonly record struct Rect(float x, float y, float width, float height);
    public readonly record struct Vector2(float x, float y);
    public readonly record struct Vector3(float x, float y, float z)
    {
        public static Vector3 one => new(1f, 1f, 1f);
        public static Vector3 operator *(Vector3 v, float by) => new(v.x * by, v.y * by, v.z * by);
    }
    public enum TextureFormat { RGBA32 }
    public enum TextureWrapMode { Clamp }
    public sealed class Texture2D : Object
    {
        public TextureWrapMode wrapMode;
        public Texture2D(int width, int height, TextureFormat format, bool mipChain) { }
        public void SetPixels32(Color32[] pixels) { }
        public void Apply() { }
    }
    public static class Mathf
    {
        public static float Clamp01(float value) => Math.Clamp(value, 0f, 1f);
        public static float Max(float a, float b) => Math.Max(a, b);
        public static float Sqrt(float value) => MathF.Sqrt(value);
    }
    public static class Application { public static string persistentDataPath; }
    public static class Time { public static float unscaledTime; }
    public static class Debug
    {
        public static void Log(object value) { }
        public static void LogWarning(object value) => World.Warnings.Add(value.ToString());
        public static void LogError(object value) => World.Warnings.Add(value.ToString());
    }
    public enum KeyCode { Joystick1Button0 = 330 }
    public static class Input
    {
        public static string[] Pads = Array.Empty<string>();
        public static KeyCode? Pressed;
        public static string[] GetJoystickNames() => Pads;
        public static bool GetKeyDown(KeyCode key) => Pressed == key;
    }
    public static class JsonUtility
    {
        static readonly System.Text.Json.JsonSerializerOptions Options = new() { IncludeFields = true };
        public static T FromJson<T>(string text) => System.Text.Json.JsonSerializer.Deserialize<T>(text, Options);
        public static string ToJson(object value) => System.Text.Json.JsonSerializer.Serialize(value, value.GetType(), Options);
        public static void FromJsonOverwrite(string text, HKLayout target)
        {
            using var json = System.Text.Json.JsonDocument.Parse(text);
            foreach (var entry in json.RootElement.EnumerateObject())
                if (typeof(HKLayout).GetField(entry.Name) is FieldInfo field)
                    field.SetValue(target, field.FieldType == typeof(int) ? entry.Value.GetInt32() : (object)entry.Value.GetSingle());
        }
    }
    public sealed class AndroidJavaClass : IDisposable
    {
        public AndroidJavaClass(string name) { }
        public T GetStatic<T>(string name) => default;
        public void Dispose() { }
    }
    public sealed class AndroidJavaObject : IDisposable
    {
        public AndroidJavaObject(string name, params object[] args) { }
        public T Call<T>(string method, params object[] args) => default;
        public void Call(string method, params object[] args) { }
        public void Dispose() { }
    }
    public class HKLayout
    {
        public int debug, killBlueFlash, killIdleGlow, killDarkness, haloSolid, invBtn = 6, killDonut = 1;
        public float flashAlpha = 0.35f, haloAlpha = -1f, haloScale = 1f;
    }
    // Of the lower screen only whether it is shown.
    public static class HKDualScreen { public static bool IsShown; }

    public static class GlobalEnums
    {
        public enum GameState { INACTIVE, MAIN_MENU, LOADING, ENTERING_LEVEL, PLAYING, PAUSED, EXITING_LEVEL, CUTSCENE, PRIMER }
        public enum UIState { INACTIVE, PLAYING, PAUSED }
    }
    public sealed class UIManager { public GlobalEnums.UIState uiState = GlobalEnums.UIState.PLAYING; }
    public sealed class HeroController { public static HeroController SilentInstance; }
    public sealed class GameCameras : Object { public static GameCameras Existing; public object hudCamera = new(); }
    public sealed class PlayerData
    {
        public bool atBench, respawnFacingRight;
        public string respawnScene, respawnMarkerName;
        public int respawnType;
        public void SetBenchRespawn(string marker, string scene, int type, bool facingRight) { }
    }
    public sealed class GameManager
    {
        public static GameManager UnsafeInstance;
        public PlayerData playerData = new();
        public PlayMakerFSM inventoryFSM = new();
        public UIManager ui = new();
        public int profileID = 1;
        public GlobalEnums.GameState gameState = GlobalEnums.GameState.PLAYING;
        public bool IsGamePaused() => gameState == GlobalEnums.GameState.PAUSED;
        public bool IsNonGameplayScene() => false;
        public void ReadyForRespawn(bool fromDeath) { }
    }
    // The game's inventory machine: its state, and the switch over its pages (1 is Charms here).
    public sealed class PlayMakerFSM
    {
        public sealed class Machine { public bool Initialized = true; }
        public readonly Machine Fsm = new();
        public string ActiveStateName = "Closed";
        public readonly HutongGames.PlayMaker.Actions.IntSwitch Pages = new();
        public readonly List<string> Events = new();
        public HutongGames.PlayMaker.FsmState[] FsmStates =>
            new[] { new HutongGames.PlayMaker.FsmState { Name = "Check Current Pane", Actions = new HutongGames.PlayMaker.FsmStateAction[] { Pages } } };
        public void SendEvent(string name) => Events.Add(name);
    }

    public static class HkMainScreenFixes
    {
        public static void FixWipedTilemap() => World.Called("tilemap");
        public static void ApplyMainFocusLift() => World.Called("spells");
        public static void FixEmptyCounterDetail() => World.Called("counters");
    }
    public static class HkNativeCharmPresets { public static void Tick(GameCameras cameras) => World.Called("presets"); }
    public static class HkCollectibles { public static void TickLivePins() => World.Called("pins"); }

    // The rows: only EQUIP ANYWHERE does something, with its complete production body.
    static partial class HollowKnightGameplayFeatures
    {
        static PlayerData owner;
        static bool benchOwned, benchBaseline;
        internal static bool EquipAnywhereActive;
        internal const int BenchType = 1;
        // Whether the marker of that name belongs to a bench of the room the player is in.
        internal static bool BenchHere = true;
        internal static bool RespawnIsBenchHere(GameManager game, PlayerData player) => BenchHere;
        internal static void EndPause(GameManager game) { }
        internal static void EndRest(PlayerData player) => ClearRest(player);
        internal static void Tick(bool equipAnywhere)
        {
            PlayerData player = GameManager.UnsafeInstance?.playerData;
            if (player == null) return;
            if (!ReferenceEquals(owner, player)) { Leave(); owner = player; }
            MaintainEquipAnywhere(player, equipAnywhere);
        }
        internal static void Leave() { if (owner != null) MaintainEquipAnywhere(owner, false); owner = null; }
    }
    public sealed class HollowKnightGameTweakApi { }
    public sealed class LineFileTweakStore
    {
        public LineFileTweakStore(string path) { }
        public static string ProfilePath(string root, string profile) => profile;
    }
    public sealed class HollowKnightModsSession : ITweakTeardownSession
    {
        public sealed class Rows
        {
            public bool MutationsAvailable => true;
            public string Value(string id) => "vanilla";
        }
        public static bool EquipAnywhere, Ready;
        public readonly Rows Controller = new();
        public HollowKnightModsSession(HollowKnightGameTweakApi api, LineFileTweakStore store, int rows) { }
        public bool IsReady => Ready;
        public bool TeardownComplete { get; private set; }
        public string LastError => "";
        public void Tick() { World.Called("rows"); HollowKnightGameplayFeatures.Tick(EquipAnywhere); }
        public void Dispose() { HollowKnightGameplayFeatures.Leave(); TeardownComplete = true; }
    }
    public sealed class HollowKnightLifebloodFlashPolicy : IDisposable
    {
        internal static HollowKnightFlashDecision Last;
        internal void Tick(HollowKnightFlashDecision decision) { World.Called("flash"); Last = decision; }
        public void Dispose() { }
    }
    public sealed class HollowKnightSkinRuntime : IDisposable
    {
        public static HollowKnightSkinRuntime Current => null;
        public static int SkinStamp => 0;
        public void Tick() { }
        public void Dispose() { }
    }
    public sealed class HollowKnightSkinLibrary : IDisposable
    {
        public HollowKnightSkinLibrary(HollowKnightSkinRuntime skins) { }
        public void AdmitSaveBoundary() { }
        public void Tick() { }
        public void Invalidate() { }
        public void Dispose() { }
    }
    public sealed class HollowKnightNativeModsMenu : MonoBehaviour
    {
        public static int BenchBindingGeneration => 1;
        public static void OpenBenchTeleportRoute(long token, int generation) { }
        public static void RetireBenchTeleportRoute(long token, int generation) { }
        public static bool BenchRouteIsCurrent(long token, int generation) => true;
    }
}

namespace HkMainScreenModel.HutongGames.PlayMaker
{
    public class FsmStateAction { }
    public sealed class FsmState { public string Name; public FsmStateAction[] Actions; }
    public sealed class FsmEvent { public string Name; }
    public sealed class FsmInt { public int Value; }
}

namespace HkMainScreenModel.HutongGames.PlayMaker.Actions
{
    public sealed class IntSwitch : FsmStateAction
    {
        public FsmInt intVariable = new();
        public FsmInt[] compareTo = { new() { Value = 0 }, new() { Value = 1 } };
        public FsmEvent[] sendEvent = { new() { Name = "INV" }, new() { Name = "CHARMS" } };
    }
}
