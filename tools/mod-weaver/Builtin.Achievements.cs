using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver;

// Tells EarnedAchievements when the game awards an achievement, in both games.
internal static partial class Builtin
{
    const string AchievementsType = "DualSouls.Saves.EarnedAchievements";
    const string AchievementsGate = "DualSoulsAchievementsGate";

    /// <summary>
    /// Five places, all or none of them. Optional like the save marks: without them a port plays as before,
    /// and no achievement goes to Steam.
    ///
    /// Awarded: behind the game's own checks and in front of its question whether it is unlocked already.
    /// Shown: the question of the game's list. Checked: everything the save has reached, which
    /// Hollow Knight asks for at every rest and Silksong no longer does. All: the game's own "award all". Asked before: Silksong's cutscenes award only what is not unlocked yet.
    /// </summary>
    internal static bool WeaveAchievements(AssemblyDefinition game, AssemblyDefinition patches, List<string> notes)
    {
        var module = game.MainModule;
        if (module.GetType(AchievementsGate) is not null)
        {
            notes.Add("achievements: already woven; nothing to do");
            return false;
        }
        MethodDefinition? Find(TypeDefinition? type, string name, bool isStatic, MetadataType returns, params MetadataType[] parameters)
        {
            var matches = (type?.Methods ?? Enumerable.Empty<MethodDefinition>()).Where(method =>
                method.Name == name && method.HasBody && method.IsStatic == isStatic && !method.HasGenericParameters &&
                method.ReturnType.MetadataType == returns &&
                method.Parameters.Select(parameter => parameter.ParameterType.MetadataType).SequenceEqual(parameters)).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }
        bool Calls(Instruction instruction, string type, string name) =>
            instruction.OpCode.Code is Code.Call or Code.Callvirt && instruction.Operand is MethodReference called &&
            called.Name == name && called.DeclaringType.FullName == type;

        const MetadataType nothing = MetadataType.Void, yesNo = MetadataType.Boolean, text = MetadataType.String;
        var handler = module.GetType("AchievementHandler");
        var award = Find(handler, "AwardAchievementToPlayer", false, nothing, text);
        var shown = Find(handler, "AchievementWasAwarded", false, yesNo, text);
        var check = Find(module.GetType("GameManager"), "CheckAllAchievements", false, nothing);
        var all = Find(handler, "AwardAllAchievements", false, nothing);
        var hooks = patches.MainModule.GetType(AchievementsType);
        var awarding = Find(hooks, "Awarding", true, yesNo, text);
        var showUnlocked = Find(hooks, "ShowUnlocked", true, yesNo, text);
        var before = Find(hooks, "BeforeCheck", true, nothing);
        var after = Find(hooks, "AfterCheck", true, nothing);
        var beforeAll = Find(hooks, "BeforeAwardAll", true, nothing);
        var afterAll = Find(hooks, "AfterAwardAll", true, nothing);
        var asked = Find(hooks, "AskedBeforeAward", true, yesNo, MetadataType.Object, text);
        var checks = award?.Body.Instructions.Where(i => Calls(i, "AchievementHandler", "CanAwardAchievement") &&
            i.Next?.OpCode.Code is Code.Brfalse or Code.Brfalse_S).ToList();
        if (award is null || shown is null || check is null || all is null || awarding is null || showUnlocked is null ||
            before is null || after is null || beforeAll is null || afterAll is null || asked is null || checks is not { Count: 1 })
        {
            notes.Add("achievements: the game's award call is not as expected; none will be sent to Steam");
            return false;
        }

        LengthenBranches(award);
        var il = award.Body.GetILProcessor();
        var refused = checks[0].Next;
        var ask = il.Create(OpCodes.Call, module.ImportReference(awarding));
        il.InsertAfter(refused, il.Create(OpCodes.Brfalse, (Instruction)refused.Operand));
        il.InsertAfter(refused, ask);
        il.InsertAfter(refused, il.Create(OpCodes.Ldarg, award.Parameters[0]));

        LengthenBranches(shown);
        il = shown.Body.GetILProcessor();
        var first = shown.Body.Instructions[0];
        foreach (var added in new[]
        {
            il.Create(OpCodes.Ldarg, shown.Parameters[0]), il.Create(OpCodes.Call, module.ImportReference(showUnlocked)),
            il.Create(OpCodes.Brfalse, first), il.Create(OpCodes.Ldc_I4_1), il.Create(OpCodes.Ret),
        }) il.InsertBefore(first, added);

        WrapInFinally(check, module.ImportReference(before), module.ImportReference(after));
        WrapInFinally(all, module.ImportReference(beforeAll), module.ImportReference(afterAll));

        int questions = 0;
        foreach (var method in module.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody))
        {
            var body = method.Body.Instructions;
            if (!body.Any(i => Calls(i, "GameManager", "AwardAchievement"))) continue;
            foreach (var question in body.Where(i => Calls(i, "GameManager", "IsAchievementAwarded")))
            {
                question.OpCode = OpCodes.Call;
                question.Operand = module.ImportReference(asked);
                questions++;
            }
        }
        module.Types.Add(new TypeDefinition("", AchievementsGate,
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, module.TypeSystem.Object));
        notes.Add($"achievements: woven into the game's award call, its list, its check of the whole save and its \"award all\", and {questions} question(s) before an award");
        return true;
    }

    /// <summary>Calls <paramref name="before"/> first and <paramref name="after"/> however a void method ends.</summary>
    static void WrapInFinally(MethodDefinition method, MethodReference before, MethodReference after)
    {
        LengthenBranches(method);
        var body = method.Body;
        var il = body.GetILProcessor();
        var start = body.Instructions[0];
        var returns = body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList();
        var end = il.Create(OpCodes.Call, after);
        var exit = il.Create(OpCodes.Ret);
        foreach (var existing in body.ExceptionHandlers)
        {
            existing.TryEnd ??= end;
            existing.HandlerEnd ??= end;
        }
        il.Append(end);
        il.Append(il.Create(OpCodes.Endfinally));
        il.Append(exit);
        foreach (var back in returns)
        {
            back.OpCode = OpCodes.Leave;
            back.Operand = exit;
        }
        body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
        {
            TryStart = start, TryEnd = end, HandlerStart = end, HandlerEnd = exit,
        });
        il.InsertBefore(start, il.Create(OpCodes.Call, before));
    }
}
