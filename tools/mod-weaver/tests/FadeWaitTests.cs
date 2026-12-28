using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver.RegressionTests;

internal static class FadeWaitTests
{
    const string Hooks = "DualSouls.Mods.HollowKnight";

    // GameManager with the coroutine of a room change that reads the real time a number of times.
    static AssemblyDefinition Game(int reads)
    {
        var game = Fixture.NewAssembly("Assembly-CSharp");
        var module = game.MainModule;
        var time = new TypeDefinition("UnityEngine", "Time", TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(time);
        var delta = Fixture.Method(time, "get_unscaledDeltaTime", module.TypeSystem.Single);
        delta.Body.GetILProcessor().Emit(OpCodes.Ldc_R4, 0.1f); delta.Body.GetILProcessor().Emit(OpCodes.Ret);
        var manager = new TypeDefinition("", "GameManager", TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(manager);
        var routine = new TypeDefinition("", "<BeginSceneTransitionRoutine>d__177", TypeAttributes.NestedPrivate, module.TypeSystem.Object);
        manager.NestedTypes.Add(routine);
        var il = Fixture.Method(routine, "MoveNext", module.TypeSystem.Void, isStatic: false).Body.GetILProcessor();
        for (int i = 0; i < reads; i++) { il.Emit(OpCodes.Call, delta); il.Emit(OpCodes.Pop); }
        il.Emit(OpCodes.Ret);
        return game;
    }

    static AssemblyDefinition Patches(bool hook)
    {
        var patches = Fixture.NewAssembly("HollowKnightPatches");
        var type = new TypeDefinition(Hooks, "HollowKnightGameplayHooks", TypeAttributes.Public, patches.MainModule.TypeSystem.Object);
        patches.MainModule.Types.Add(type);
        if (!hook) return patches;
        var il = Fixture.Method(type, "FadeDelta", patches.MainModule.TypeSystem.Single).Body.GetILProcessor();
        il.Emit(OpCodes.Ldc_R4, 0.25f); il.Emit(OpCodes.Ret);
        return patches;
    }

    static void Expect(bool holds, string what) { if (!holds) throw new InvalidOperationException(what); }

    internal static void Run()
    {
        using var game = Game(1);
        using var patches = Patches(true);
        var notes = new List<string>();
        Expect(Builtin.WeaveHollowKnightFadeWait(game, patches, notes), "one reading is replaced");
        var called = (MethodReference)game.MainModule.GetType("GameManager").NestedTypes[0].Methods[0].Body.Instructions[0].Operand;
        Expect(called.FullName.Contains(Hooks + ".HollowKnightGameplayHooks::FadeDelta"), "the wait asks the patches: " + called.FullName);
        Expect(!Builtin.WeaveHollowKnightFadeWait(game, patches, notes) && notes[^1].Contains("already"), "a second time changes nothing");

        foreach (var (reads, hook) in new[] { (0, true), (2, true), (1, false) })
        {
            using var other = Game(reads);
            using var with = Patches(hook);
            Expect(!Builtin.WeaveHollowKnightFadeWait(other, with, notes) && notes[^1].Contains("not shortened"),
                "nothing is changed with " + reads + " readings, hook " + hook);
        }
    }
}
