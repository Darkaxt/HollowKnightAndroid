using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver.RegressionTests;

// The hooks behind enemies' thoughts, boss shouts and an enemy that is spared: each fits or is skipped on its own.
internal static class VoiceDreamTests
{
    static AssemblyDefinition Read(string path) =>
        AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true });

    static TypeDefinition? Gate(AssemblyDefinition game, string name) =>
        game.MainModule.GetType("DualSoulsHollowKnightVoice" + name + "Gate");

    static Mono.Collections.Generic.Collection<Instruction> Body(AssemblyDefinition game, string type, string method) =>
        game.MainModule.GetType(type).Methods.Single(m => m.Name == method).Body.Instructions;

    static string Prepare(Fixture fixture, string thoughtMethod, string startMethod, string dieMethod = "Die")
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

        var attack = new TypeDefinition("", "AttackTypes", TypeAttributes.Public | TypeAttributes.Sealed,
            game.MainModule.ImportReference(typeof(Enum)));
        attack.Fields.Add(new FieldDefinition("value__",
            FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName, types.Int32));
        game.MainModule.Types.Add(attack);
        var direction = new GenericInstanceType(game.MainModule.ImportReference(typeof(Nullable<>)));
        direction.GenericArguments.Add(types.Single);
        var die = Fixture.Method(health, dieMethod, types.Void, isStatic: false);
        Fixture.Parameter(die, "attackDirection", direction);
        Fixture.Parameter(die, "attackType", attack);
        Fixture.Parameter(die, "ignoreEvasion", types.Boolean);
        die.Body.GetILProcessor().Emit(OpCodes.Ret);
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
        var spare = Fixture.Method(hooks, "BeforeEnemyDeath", patch.MainModule.TypeSystem.Boolean);
        Fixture.Parameter(spare, "enemy", patch.MainModule.ImportReference(behaviour));
        spare.Body.GetILProcessor().Emit(OpCodes.Ldc_I4_0);
        spare.Body.GetILProcessor().Emit(OpCodes.Ret);
        patch.Write(patchPath);
        return gamePath;
    }

    internal static void AllFit()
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
            var die = Body(game, "HealthManager", "Die");
            Program.True(die[0].OpCode == OpCodes.Ldarg_0 &&
                die[1].Operand is MethodReference { Name: "BeforeEnemyDeath" }, "the voices are asked before a death");
            Program.True(die[2].OpCode == OpCodes.Brfalse && ReferenceEquals(die[2].Operand, die[4]) &&
                die[3].OpCode == OpCodes.Ret, "only a yes keeps the enemy alive");
            Program.True(Gate(game, "Thought") != null && Gate(game, "Boss") != null && Gate(game, "Death") != null,
                "all report themselves available");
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
            Program.True(Gate(game, "Death") != null, "sparing, with " + missing + " missing");
            Program.True(Gate(game, "") != null, "the dialogue pages are woven all the same");
        }
    }

    internal static void AnotherDeathLeavesTheRest()
    {
        using var fixture = new Fixture();
        var gamePath = Prepare(fixture, "ShowConvo", "Start", "Other");
        var notes = Builtin.Apply(fixture.Staged);
        Program.True(notes.Any(n => n.Contains("HealthManager.Die is not as expected; skipped", StringComparison.Ordinal)),
            "the misfit is reported");
        using var game = Read(gamePath);
        Program.True(Gate(game, "Death") is null, "nobody is spared");
        Program.True(Gate(game, "Thought") != null && Gate(game, "Boss") != null, "thoughts and shouts stay");
    }
}
