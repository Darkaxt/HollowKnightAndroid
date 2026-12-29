using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver.RegressionTests;

// The award call, the list, the check of the whole save, "award all" and the question before an award, as both games have them.
internal static class AchievementTests
{
    static TypeDefinition Class(ModuleDefinition module, string space, string name)
    {
        var type = new TypeDefinition(space, name, TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(type);
        return type;
    }

    static MethodDefinition Static(TypeDefinition type, string name, TypeReference returns, params TypeReference[] parameters)
    {
        var method = Fixture.Method(type, name, returns);
        for (int i = 0; i < parameters.Length; i++) Fixture.Parameter(method, "p" + i, parameters[i]);
        return method;
    }

    static MethodDefinition Instance(TypeDefinition type, string name, TypeReference returns, params TypeReference[] parameters)
    {
        var method = Fixture.Method(type, name, returns, isStatic: false);
        for (int i = 0; i < parameters.Length; i++) Fixture.Parameter(method, "p" + i, parameters[i]);
        return method;
    }

    /// <summary>Everything is called on null, as the test only looks at who is called and in which order.</summary>
    static AssemblyDefinition Game(bool checkAwards, bool asksBefore, string can = "CanAwardAchievement")
    {
        var game = Fixture.NewAssembly("Assembly-CSharp");
        var module = game.MainModule;
        var types = module.TypeSystem;
        var log = Fixture.Field(Class(module, "", "Log"), "Text", types.String);
        void Note(ILProcessor to, string text)
        {
            to.Emit(OpCodes.Ldsfld, log);
            to.Emit(OpCodes.Ldstr, text);
            to.Emit(OpCodes.Call, module.ImportReference(typeof(string).GetMethod("Concat", new[] { typeof(string), typeof(string) })!));
            to.Emit(OpCodes.Stsfld, log);
        }

        var handler = Class(module, "", "AchievementHandler");
        var allowed = Instance(handler, can, types.Boolean, types.String);
        var il = allowed.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldstr, "REFUSED");
        il.Emit(OpCodes.Call, module.ImportReference(typeof(string).GetMethod("op_Inequality")!));
        il.Emit(OpCodes.Ret);
        var award = Instance(handler, "AwardAchievementToPlayer", types.Void, types.String);
        il = award.Body.GetILProcessor();
        var end = il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, allowed);
        il.Emit(OpCodes.Brfalse_S, end);
        Note(il, "award;");
        il.Append(end);
        var shown = Instance(handler, "AchievementWasAwarded", types.Boolean, types.String);
        il = shown.Body.GetILProcessor();
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);

        var all = Instance(handler, "AwardAllAchievements", types.Void);
        il = all.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldstr, "CHARMED");
        il.Emit(OpCodes.Call, award);
        il.Emit(OpCodes.Ret);

        var manager = Class(module, "", "GameManager");
        var awards = Instance(manager, "AwardAchievement", types.Void, types.String);
        awards.Body.GetILProcessor().Emit(OpCodes.Ret);
        var isAwarded = Instance(manager, "IsAchievementAwarded", types.Boolean, types.String);
        il = isAwarded.Body.GetILProcessor();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);
        var check = Instance(manager, "CheckAllAchievements", types.Void);
        il = check.Body.GetILProcessor();
        if (checkAwards)
        {
            // Two ways out, as in Hollow Knight.
            var second = il.Create(OpCodes.Nop);
            il.Emit(OpCodes.Ldsfld, log);
            il.Emit(OpCodes.Brtrue_S, second);
            il.Emit(OpCodes.Ret);
            il.Append(second);
            Note(il, "check;");
        }
        il.Emit(OpCodes.Ret);

        var cutscene = Class(module, "", "Cutscene");
        MethodDefinition Asking(string name, bool awardsToo)
        {
            var method = Static(cutscene, name, types.Boolean);
            var body = method.Body.GetILProcessor();
            if (awardsToo)
            {
                body.Emit(OpCodes.Ldnull);
                body.Emit(OpCodes.Ldstr, "END");
                body.Emit(OpCodes.Call, awards);
            }
            body.Emit(OpCodes.Ldnull);
            body.Emit(OpCodes.Ldstr, "END");
            body.Emit(OpCodes.Call, isAwarded);
            body.Emit(OpCodes.Ret);
            return method;
        }
        if (asksBefore) Asking("Start", true);
        Asking("OnlyAsks", false);
        return game;
    }

    static AssemblyDefinition Patches(bool complete = true)
    {
        var patches = Fixture.NewAssembly("Patches");
        var types = patches.MainModule.TypeSystem;
        var hooks = Class(patches.MainModule, "DualSouls.Saves", "EarnedAchievements");
        var calls = Fixture.Field(hooks, "Calls", types.String);
        void Hook(string name, bool? answer, params TypeReference[] parameters)
        {
            var il = Static(hooks, name, answer is null ? types.Void : types.Boolean, parameters).Body.GetILProcessor();
            il.Emit(OpCodes.Ldsfld, calls);
            il.Emit(OpCodes.Ldstr, name + ";");
            il.Emit(OpCodes.Call, patches.MainModule.ImportReference(typeof(string).GetMethod("Concat", new[] { typeof(string), typeof(string) })!));
            il.Emit(OpCodes.Stsfld, calls);
            if (parameters.Length == 1)
            {
                // Yes for every name but this one.
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldstr, "QUIET");
                il.Emit(OpCodes.Call, patches.MainModule.ImportReference(typeof(string).GetMethod("op_Inequality")!));
            }
            else if (answer is not null) il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
        }
        Hook("Awarding", true, types.String);
        Hook("ShowUnlocked", true, types.String);
        foreach (string name in new[] { "BeforeCheck", "AfterCheck", "BeforeAwardAll", "AfterAwardAll" }) Hook(name, null);
        if (complete) Hook("AskedBeforeAward", false, types.Object, types.String);
        return patches;
    }

    static void Expect(bool holds, string what) { if (!holds) throw new InvalidOperationException(what); }

    /// <summary>Hollow Knight checks the whole save at a rest, Silksong asks before an award.</summary>
    internal static void Fits(bool silksong)
    {
        using var patches = Patches();
        using var game = Game(!silksong, silksong);
        var notes = new List<string>();
        Expect(Builtin.WeaveAchievements(game, patches, notes), "the hooks are woven");
        Expect(notes.Single().Contains($"and {(silksong ? 1 : 0)} question(s)"), "and say how many questions there were: " + notes.Single());
        byte[] once = Bytes(game);
        Expect(!Builtin.WeaveAchievements(game, patches, notes) && notes[^1].Contains("already"), "a second time changes nothing");
        Expect(Bytes(game).Length == once.Length, "and adds no code");

        var context = new AssemblyLoadContext("achievements", isCollectible: true);
        try
        {
            var hooks = context.LoadFromStream(new MemoryStream(Bytes(patches))).GetType("DualSouls.Saves.EarnedAchievements")!;
            var loadedGame = context.LoadFromStream(new MemoryStream(once));
            context.Resolving += (_, name) => name.Name == "Patches" ? hooks.Assembly : null;
            var calls = hooks.GetField("Calls")!;
            var log = loadedGame.GetType("Log")!.GetField("Text")!;
            object? Run(string type, string method, params object[] arguments)
            {
                calls.SetValue(null, "");
                log.SetValue(null, "");
                var found = loadedGame.GetType(type)!.GetMethod(method)!;
                return found.Invoke(found.IsStatic ? null : RuntimeHelpers.GetUninitializedObject(loadedGame.GetType(type)!), arguments);
            }
            string Called() => (string)calls.GetValue(null)! + "|" + log.GetValue(null);

            Run("AchievementHandler", "AwardAchievementToPlayer", "CHARMED");
            Expect(Called() == "Awarding;|award;", "the hook is told and the game awards: " + Called());
            Run("AchievementHandler", "AwardAchievementToPlayer", "QUIET");
            Expect(Called() == "Awarding;|", "the hook can keep the game from it: " + Called());
            Run("AchievementHandler", "AwardAchievementToPlayer", "REFUSED");
            Expect(Called() == "|", "what the game refuses is no award: " + Called());

            Expect((bool)Run("AchievementHandler", "AchievementWasAwarded", "CHARMED")!, "the account's achievement shows");
            Expect(!(bool)Run("AchievementHandler", "AchievementWasAwarded", "QUIET")!, "for others the game answers");

            Run("AchievementHandler", "AwardAllAchievements");
            Expect(Called() == "BeforeAwardAll;Awarding;AfterAwardAll;|award;", "award all is wrapped: " + Called());

            Run("GameManager", "CheckAllAchievements");
            Expect(Called() == "BeforeCheck;AfterCheck;|" + (silksong ? "" : "check;"), "the check is wrapped: " + Called());
            if (!silksong)
            {
                log.SetValue(null, null);
                calls.SetValue(null, "");
                loadedGame.GetType("GameManager")!.GetMethod("CheckAllAchievements")!
                    .Invoke(RuntimeHelpers.GetUninitializedObject(loadedGame.GetType("GameManager")!), null);
                Expect((string)calls.GetValue(null)! == "BeforeCheck;AfterCheck;", "also on its early way out");
            }
            else Expect(!(bool)Run("Cutscene", "Start")! && Called().StartsWith("AskedBeforeAward;"), "the question before an award is answered with no");
            Expect((bool)Run("Cutscene", "OnlyAsks")! && Called() == "|", "a question without an award stays the game's");
        }
        finally { context.Unload(); }
    }

    /// <summary>A miss is noted, changes nothing and stops nothing.</summary>
    internal static void Misfit()
    {
        foreach (var (can, complete) in new[] { ("AnotherQuestion", true), ("CanAwardAchievement", false) })
        {
            using var patches = Patches(complete);
            using var game = Game(true, true, can);
            int before = Bytes(game).Length;
            var notes = new List<string>();
            Expect(!Builtin.WeaveAchievements(game, patches, notes), "nothing is woven");
            Expect(notes.Single().Contains("not as expected"), "and the note says so");
            Expect(Bytes(game).Length == before, "the game is left alone as a whole");
        }
    }

    static byte[] Bytes(AssemblyDefinition assembly)
    {
        using var stream = new MemoryStream();
        assembly.Write(stream);
        return stream.ToArray();
    }
}
