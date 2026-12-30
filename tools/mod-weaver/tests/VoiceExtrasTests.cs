using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver.RegressionTests;

// The hooks behind the voices' achievements, menu style and title: each part fits or is skipped on its own.
internal static class VoiceExtrasTests
{
    static readonly (string Gate, string Member)[] Parts =
    {
        ("Achievement", "MenuAchievementsList.PreInit"),
        ("DreamImpact", "EnemyDreamnailReaction.RecieveDreamImpact"),
        ("Style", "MenuStyles.SetStyle"),
        ("Title", "MenuStyleTitle.SetTitle"),
    };

    static AssemblyDefinition Read(string path) =>
        AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true });

    static TypeDefinition? Gate(AssemblyDefinition game, string name) =>
        game.MainModule.GetType("DualSoulsHollowKnightVoice" + name + "Gate");

    static Mono.Collections.Generic.Collection<Instruction> Body(AssemblyDefinition game, string type, string method) =>
        game.MainModule.GetType(type).Methods.Single(m => m.Name == method).Body.Instructions;

    static List<string> Calls(AssemblyDefinition game, string type, string method) =>
        Body(game, type, method).Where(i => i.Operand is MethodReference)
            .Select(i => ((MethodReference)i.Operand).DeclaringType.Name + "." + ((MethodReference)i.Operand).Name).ToList();

    static GenericInstanceType ListOf(ModuleDefinition module, TypeReference one)
    {
        var list = new GenericInstanceType(module.ImportReference(typeof(IReadOnlyList<>)));
        list.GenericArguments.Add(module.ImportReference(one));
        return list;
    }

    /// <summary>The menus as the game has them; the method named by [missing] has another name.</summary>
    static string Prepare(Fixture fixture, string missing = "")
    {
        Program.PrepareHollowKnightRequiredFixture(fixture);
        Program.AddVoiceFixture(fixture);
        var gamePath = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        var patchPath = Path.Combine(fixture.Staged, "HollowKnightPatches.dll");
        using var game = Read(gamePath);
        using var patch = Read(patchPath);
        var module = game.MainModule;
        var types = module.TypeSystem;
        var behaviour = module.GetType("UnityEngine.MonoBehaviour");
        TypeDefinition Class(string name, string space = "")
        {
            var type = new TypeDefinition(space, name, TypeAttributes.Public, behaviour);
            module.Types.Add(type);
            return type;
        }
        ILProcessor Method(TypeDefinition type, string name, TypeReference returns, params TypeReference[] parameters)
        {
            var method = Fixture.Method(type, type.Name + "." + name == missing ? "Other" : name, returns, isStatic: false);
            for (var i = 0; i < parameters.Length; i++) Fixture.Parameter(method, "p" + i, parameters[i]);
            return method.Body.GetILProcessor();
        }

        var language = Class("Language", "Language");
        var get = Fixture.Method(language, "Get", types.String);
        Fixture.Parameter(get, "key", types.String);
        Fixture.Parameter(get, "sheet", types.String);
        get.Body.GetILProcessor().Emit(OpCodes.Ldarg_0);
        get.Body.GetILProcessor().Emit(OpCodes.Ret);
        void Text(ILProcessor to)
        {
            to.Emit(OpCodes.Ldstr, "KEY");
            to.Emit(OpCodes.Ldstr, "Sheet");
            to.Emit(OpCodes.Call, get);
        }

        // The list of the menu, one line of it, and the awarding of the game.
        var achievement = Class("Achievement");
        var all = Class("AchievementsList");
        var il = Method(all, "get_Achievements", ListOf(module, achievement));
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ret);
        il = Method(Class("MenuAchievementsList"), "PreInit", types.Void);
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Callvirt, all.Methods.Single());
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ret);
        var manager = module.GetType("GameManager");
        il = Method(manager, "IsAchievementAwarded", types.Boolean, types.String);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
        var asked = manager.Methods.Single(m => m.Name == "IsAchievementAwarded");
        void Ask(ILProcessor to)
        {
            to.Emit(OpCodes.Ldnull);
            to.Emit(OpCodes.Ldstr, "KEY");
            to.Emit(OpCodes.Callvirt, asked);
            to.Emit(OpCodes.Pop);
        }
        il = Method(Class("MenuAchievement"), "Refresh", types.Void);
        Ask(il);
        for (var i = 0; i < 2; i++)
        {
            Text(il);
            il.Emit(OpCodes.Pop);
        }
        il.Emit(OpCodes.Ret);
        il = Method(manager, "CheckAllAchievements", types.Void);
        Ask(il);
        il.Emit(OpCodes.Ret);
        il = Method(Class("AchievementHandler"), "AwardAchievementToPlayer", types.Void, types.String);
        il.Emit(OpCodes.Ret);

        Method(Class("EnemyDreamnailReaction"), "RecieveDreamImpact", types.Void).Emit(OpCodes.Ret);

        var styles = Class("MenuStyles");
        il = Method(styles, "LoadStyle", types.Void, types.Boolean, types.Boolean);
        var last = il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Brtrue_S, last);
        il.Emit(OpCodes.Ret);
        il.Append(last);
        Method(styles, "SetStyle", types.Void, types.Int32, types.Boolean, types.Boolean).Emit(OpCodes.Ret);
        var option = Class("MenuOptionHorizontal", "UnityEngine.UI");
        il = Method(option, "UpdateText", types.Void);
        Text(il);
        il.Emit(OpCodes.Pop);
        il.Emit(OpCodes.Ret);
        il = Method(option, "GetSelectedOptionText", types.String);
        Text(il);
        il.Emit(OpCodes.Ret);
        var title = Class("MenuStyleTitle");
        Method(title, "SetTitle", types.Void, types.Int32).Emit(OpCodes.Ret);
        game.Write(gamePath);

        var hooks = new TypeDefinition("DualSouls.Voices", "VoiceExtrasHooks",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, patch.MainModule.TypeSystem.Object);
        patch.MainModule.Types.Add(hooks);
        var own = patch.MainModule.TypeSystem;
        void Hook(string name, TypeReference returns, params TypeReference[] parameters)
        {
            var hook = Fixture.Method(hooks, name, returns);
            for (var i = 0; i < parameters.Length; i++) Fixture.Parameter(hook, "p" + i, patch.MainModule.ImportReference(parameters[i]));
            var to = hook.Body.GetILProcessor();
            if (returns.MetadataType == MetadataType.Boolean) to.Emit(OpCodes.Ldc_I4_0);
            else if (returns.MetadataType != MetadataType.Void) to.Emit(OpCodes.Ldnull);
            to.Emit(OpCodes.Ret);
        }
        Hook("WithAchievements", ListOf(patch.MainModule, achievement), ListOf(patch.MainModule, achievement));
        Hook("IsAwarded", own.Boolean, manager, own.String);
        Hook("AchievementText", own.String, own.String, own.String);
        Hook("BeforeDreamImpact", own.Void, behaviour);
        Hook("BeforeLoadStyle", own.Void);
        Hook("AfterLoadStyle", own.Void, styles);
        Hook("BeforeSetStyle", own.Boolean, styles, own.Int32, own.Boolean);
        Hook("StyleText", own.String, own.String, own.String);
        Hook("AfterSetTitle", own.Void, title);
        patch.Write(patchPath);
        return gamePath;
    }

    internal static void EverythingFits()
    {
        using var fixture = new Fixture();
        var gamePath = Prepare(fixture);
        Builtin.Apply(fixture.Staged);
        using (var game = Read(gamePath))
        {
            foreach (var (gate, _) in Parts) Program.True(Gate(game, gate) != null, "woven: " + gate);

            Program.True(Calls(game, "MenuAchievementsList", "PreInit").SequenceEqual(
                new[] { "AchievementsList.get_Achievements", "VoiceExtrasHooks.WithAchievements" }), "the menu's list gets ours");
            Program.True(Calls(game, "MenuAchievement", "Refresh").SequenceEqual(new[]
                { "VoiceExtrasHooks.IsAwarded", "VoiceExtrasHooks.AchievementText", "VoiceExtrasHooks.AchievementText" }),
                "a line of the list asks us");
            // What awards, and what checks the whole save at a bench, is the game's alone.
            Program.True(Calls(game, "GameManager", "CheckAllAchievements").SequenceEqual(new[] { "GameManager.IsAchievementAwarded" }),
                "the check of the save is unchanged");
            Program.Equal(1, Body(game, "AchievementHandler", "AwardAchievementToPlayer").Count, "awarding is unchanged");
            Program.Equal(2, Body(game, "AchievementsList", "get_Achievements").Count, "the game's list is unchanged");

            Program.True(Body(game, "EnemyDreamnailReaction", "RecieveDreamImpact")[1].Operand
                is MethodReference { Name: "BeforeDreamImpact" }, "the enemy is known at the impact");

            var load = Body(game, "MenuStyles", "LoadStyle");
            Program.True(load[0].Operand is MethodReference { Name: "BeforeLoadStyle" }, "told before the style loads");
            var exits = load.Where(i => i.OpCode == OpCodes.Ret).ToList();
            Program.Equal(2, exits.Count, "both returns are kept");
            Program.True(exits.All(i => i.Previous.Operand is MethodReference { Name: "AfterLoadStyle" }), "told after it, on every way");
            var target = (Instruction)load.Single(i => i.OpCode == OpCodes.Brtrue).Operand;
            Program.True(target.Next.Operand is MethodReference { Name: "AfterLoadStyle" }, "a jump to a return runs the hook");
            var set = Body(game, "MenuStyles", "SetStyle");
            Program.True(set[3].Operand is MethodReference { Name: "BeforeSetStyle" } && set[4].OpCode.Code is Code.Starg or Code.Starg_S,
                "whether it is saved is ours to say");
            foreach (var method in new[] { "UpdateText", "GetSelectedOptionText" })
                Program.True(Calls(game, "UnityEngine.UI.MenuOptionHorizontal", method).SequenceEqual(new[] { "VoiceExtrasHooks.StyleText" }),
                    method + " asks us for the name");
            Program.True(Body(game, "MenuStyleTitle", "SetTitle")[1].Operand is MethodReference { Name: "AfterSetTitle" }, "told of the title");
        }
        var before = File.ReadAllBytes(gamePath);
        Builtin.Apply(fixture.Staged);
        Program.True(before.SequenceEqual(File.ReadAllBytes(gamePath)), "second run changes nothing");
    }

    internal static void OneMisfitLeavesTheOthers()
    {
        foreach (var (missingGate, member) in Parts)
        {
            using var fixture = new Fixture();
            var gamePath = Prepare(fixture, member);
            var notes = Builtin.Apply(fixture.Staged);
            Program.Equal(1, notes.Count(n => n.Contains("the game is not as expected; skipped", StringComparison.Ordinal)),
                "one misfit is reported without " + member);
            using var game = Read(gamePath);
            foreach (var (gate, _) in Parts)
                Program.True((Gate(game, gate) is null) == (gate == missingGate), gate + ", without " + member);
            Program.True(Gate(game, "") != null, "the dialogue pages are woven all the same");
            if (missingGate == "Style")
                Program.True(!Calls(game, "MenuStyles", "LoadStyle").Any(), "a part that does not fit leaves nothing half done");
        }
    }
}
