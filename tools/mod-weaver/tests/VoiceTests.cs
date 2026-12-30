using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver.RegressionTests;

// The voice hooks beside the dialogue pages: audio actions, opening scenes and texts.
internal static class VoiceTests
{
    static readonly string[] AudioActions = { "AudioPlayerOneShot", "AudioPlayerOneShotSingle", "AudioPlaySimple" };
    static readonly string[] Gates = { "", "Audio", "Scene", "Lang" };

    static AssemblyDefinition Read(string path) =>
        AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true });

    static TypeDefinition? Gate(AssemblyDefinition game, string name) =>
        game.MainModule.GetType("DualSoulsHollowKnightVoice" + name + "Gate");

    static MethodDefinition Method(AssemblyDefinition game, string type, string name) =>
        game.MainModule.GetType(type).Methods.Single(m => m.Name == name);

    static MethodDefinition OnEnter(AssemblyDefinition game, string action) =>
        Method(game, "HutongGames.PlayMaker.Actions." + action, "OnEnter");

    /// <summary>A game whose dialogue box fits or not, and where every other voice hook fits.</summary>
    static string Prepare(Fixture fixture, string changedBox)
    {
        Program.PrepareHollowKnightRequiredFixture(fixture);
        Program.AddVoiceFixture(fixture, changedBox);
        var gamePath = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        var patchPath = Path.Combine(fixture.Staged, "HollowKnightPatches.dll");
        using (var game = Read(gamePath))
        {
            var types = game.MainModule.TypeSystem;
            void Empty(string space, string name, params string[] methods)
            {
                var type = new TypeDefinition(space, name, TypeAttributes.Public, types.Object);
                game.MainModule.Types.Add(type);
                foreach (var method in methods)
                    Fixture.Method(type, method, types.Void, isStatic: false).Body.GetILProcessor().Emit(OpCodes.Ret);
            }
            foreach (var action in AudioActions) Empty("HutongGames.PlayMaker.Actions", action, "OnEnter");
            Empty("", "AnimatorSequence", "Begin", "Skip");
            Empty("", "ChainSequence", "Update");
            var language = new TypeDefinition("Language", "Language", TypeAttributes.Public, types.Object);
            game.MainModule.Types.Add(language);
            var get = Fixture.Method(language, "Get", types.String);
            Fixture.Parameter(get, "key", types.String);
            Fixture.Parameter(get, "sheet", types.String);
            var il = get.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ret);
            game.Write(gamePath);
        }
        using (var patch = Read(patchPath))
        {
            var types = patch.MainModule.TypeSystem;
            var hooks = patch.MainModule.GetType("DualSouls.Voices.HollowKnightVoiceHooks");
            void Hook(string name, TypeReference returns, params TypeReference[] parameters)
            {
                var hook = Fixture.Method(hooks, name, returns);
                for (var i = 0; i < parameters.Length; i++) Fixture.Parameter(hook, "p" + i, parameters[i]);
                var il = hook.Body.GetILProcessor();
                if (returns.MetadataType == MetadataType.Boolean) il.Emit(OpCodes.Ldc_I4_0);
                else if (returns.MetadataType == MetadataType.String) il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ret);
            }
            Hook("BeforeAudioAction", types.Boolean, types.Object);
            Hook("AfterLanguageGet", types.String, types.String, types.String, types.String);
            Hook("AfterAnimatorSequenceBegin", types.Void);
            Hook("BeforeAnimatorSequenceSkip", types.Boolean);
            Hook("BeforeChainSequenceUpdate", types.Boolean);
            patch.Write(patchPath);
        }
        return gamePath;
    }

    static void SecondRunChangesNothing(Fixture fixture, string gamePath)
    {
        var before = File.ReadAllBytes(gamePath);
        Builtin.Apply(fixture.Staged);
        Program.True(before.SequenceEqual(File.ReadAllBytes(gamePath)), "second run changes nothing");
    }

    internal static void EverythingFits()
    {
        using var fixture = new Fixture();
        var gamePath = Prepare(fixture, "");
        var notes = Builtin.Apply(fixture.Staged);
        Program.True(!notes.Any(n => n.Contains("without voices", StringComparison.Ordinal)), "no misfit is reported");
        using (var game = Read(gamePath))
        {
            foreach (var gate in Gates) Program.True(Gate(game, gate) != null, "woven: " + (gate == "" ? "dialogue" : gate));
            foreach (var action in AudioActions)
                Program.True(OnEnter(game, action).Body.Instructions[1].Operand is MethodReference { Name: "BeforeAudioAction" },
                    action + " calls the hook");
            Program.True(Method(game, "Language.Language", "Get").Body.Instructions.Last().Previous.Operand
                is MethodReference { Name: "AfterLanguageGet" }, "Language.Get calls the hook");
            Program.True(Method(game, "AnimatorSequence", "Begin").Body.Instructions[0].Operand
                is MethodReference { Name: "AfterAnimatorSequenceBegin" }, "the opening tells the voices");
            Program.True(Method(game, "ChainSequence", "Update").Body.Instructions[0].Operand
                is MethodReference { Name: "BeforeChainSequenceUpdate" }, "the opening waits for the voices");
        }
        SecondRunChangesNothing(fixture, gamePath);
    }

    /// <summary>The audio hooks alone would hold the game's own voices back for a page that never comes.</summary>
    internal static void NothingWithoutDialogue()
    {
        using var fixture = new Fixture();
        var gamePath = Prepare(fixture, "method");
        var notes = Builtin.Apply(fixture.Staged).Where(n => n.Contains("Hollow Knight voices", StringComparison.Ordinal)).ToList();
        Program.Equal(1, notes.Count, "one note about the voices");
        Program.True(notes[0].Contains("ported without voices", StringComparison.Ordinal), "the misfit is reported");
        using (var game = Read(gamePath))
        {
            Program.True(game.MainModule.GetType("DualSoulsHollowKnightHookGate") != null, "the port goes on");
            foreach (var gate in Gates) Program.True(Gate(game, gate) == null, "not woven: " + (gate == "" ? "dialogue" : gate));
            foreach (var action in AudioActions)
                Program.Equal(1, OnEnter(game, action).Body.Instructions.Count, action + " is unchanged");
            Program.Equal(2, Method(game, "Language.Language", "Get").Body.Instructions.Count, "Language.Get is unchanged");
            Program.Equal(1, Method(game, "ChainSequence", "Update").Body.Instructions.Count, "the opening is unchanged");
        }
        SecondRunChangesNothing(fixture, gamePath);
    }
}
