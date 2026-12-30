using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver.RegressionTests;

// The hooks behind enemies' thoughts and boss shouts: each fits or is skipped on its own.
internal static class VoiceDreamTests
{
    static AssemblyDefinition Read(string path) =>
        AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true });

    static TypeDefinition? Gate(AssemblyDefinition game, string name) =>
        game.MainModule.GetType("DualSoulsHollowKnightVoice" + name + "Gate");

    static Mono.Collections.Generic.Collection<Instruction> Body(AssemblyDefinition game, string type, string method) =>
        game.MainModule.GetType(type).Methods.Single(m => m.Name == method).Body.Instructions;

    static string Prepare(Fixture fixture, string thoughtMethod, string startMethod)
    {
        Program.PrepareHollowKnightRequiredFixture(fixture);
        Program.AddVoiceFixture(fixture);
        var gamePath = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        var patchPath = Path.Combine(fixture.Staged, "HollowKnightPatches.dll");
        using var game = Read(gamePath);
        using var patch = Read(patchPath);
        var types = game.MainModule.TypeSystem;
        var behaviour = game.MainModule.GetType("UnityEngine.MonoBehaviour");

        var reaction = new TypeDefinition("", "EnemyDreamnailReaction", TypeAttributes.Public, behaviour);
        game.MainModule.Types.Add(reaction);
        Fixture.Method(reaction, thoughtMethod, types.Void, isStatic: false).Body.GetILProcessor().Emit(OpCodes.Ret);

        // Two returns, one reached by a branch.
        var health = game.MainModule.GetType("HealthManager");
        health.BaseType = behaviour;
        var start = Fixture.Method(health, startMethod, types.Void, isStatic: false);
        var il = start.Body.GetILProcessor();
        var last = il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Brtrue_S, last);
        il.Emit(OpCodes.Ret);
        il.Append(last);
        game.Write(gamePath);

        var hooks = new TypeDefinition("DualSouls.Voices", "VoiceDreamNailHooks",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, patch.MainModule.TypeSystem.Object);
        patch.MainModule.Types.Add(hooks);
        foreach (var name in new[] { "BeforeEnemyThought", "AfterEnemyStart" })
        {
            var hook = Fixture.Method(hooks, name, patch.MainModule.TypeSystem.Void);
            Fixture.Parameter(hook, "enemy", patch.MainModule.ImportReference(behaviour));
            hook.Body.GetILProcessor().Emit(OpCodes.Ret);
        }
        patch.Write(patchPath);
        return gamePath;
    }

    internal static void BothFit()
    {
        using var fixture = new Fixture();
        var gamePath = Prepare(fixture, "ShowConvo", "Start");
        Builtin.Apply(fixture.Staged);
        using (var game = Read(gamePath))
        {
            var thought = Body(game, "EnemyDreamnailReaction", "ShowConvo");
            Program.True(thought[0].OpCode == OpCodes.Ldarg_0 &&
                thought[1].Operand is MethodReference { Name: "BeforeEnemyThought" }, "the enemy is known before its thought");
            var start = Body(game, "HealthManager", "Start");
            var exits = start.Where(i => i.OpCode == OpCodes.Ret).ToList();
            Program.Equal(2, exits.Count, "both returns are kept");
            Program.True(exits.All(i => i.Previous.Operand is MethodReference { Name: "AfterEnemyStart" }),
                "every return tells the voices");
            var target = (Instruction)start.Single(i => i.OpCode == OpCodes.Brtrue || i.OpCode == OpCodes.Brtrue_S).Operand;
            Program.True(target.OpCode == OpCodes.Ldarg_0 && target.Next.Operand is MethodReference { Name: "AfterEnemyStart" },
                "a jump to a return runs the hook");
            Program.True(Gate(game, "Thought") != null && Gate(game, "Boss") != null, "both report themselves available");
        }
        var before = File.ReadAllBytes(gamePath);
        Builtin.Apply(fixture.Staged);
        Program.True(before.SequenceEqual(File.ReadAllBytes(gamePath)), "second run changes nothing");
    }

    internal static void OneMisfitLeavesTheOther()
    {
        foreach (var thoughtMissing in new[] { true, false })
        {
            using var fixture = new Fixture();
            var gamePath = Prepare(fixture, thoughtMissing ? "Other" : "ShowConvo", thoughtMissing ? "Start" : "Other");
            var notes = Builtin.Apply(fixture.Staged);
            var missing = thoughtMissing ? "EnemyDreamnailReaction.ShowConvo" : "HealthManager.Start";
            Program.True(notes.Any(n => n.Contains(missing + " is not as expected; skipped", StringComparison.Ordinal)),
                "the misfit is reported: " + missing);
            using var game = Read(gamePath);
            Program.True((Gate(game, "Thought") is null) == thoughtMissing, "thoughts, with " + missing + " missing");
            Program.True((Gate(game, "Boss") is null) == !thoughtMissing, "boss shouts, with " + missing + " missing");
            Program.True(Gate(game, "") != null, "the dialogue pages are woven all the same");
        }
    }
}
