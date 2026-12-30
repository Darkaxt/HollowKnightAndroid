using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver;

// The optional hooks behind the voices' achievements, menu style and title picture.
internal static partial class Builtin
{
    const string HollowKnightVoiceExtrasHooks = "DualSouls.Voices.VoiceExtrasHooks";
    const string HollowKnightVoiceAchievementGate = "DualSoulsHollowKnightVoiceAchievementGate";
    const string HollowKnightVoiceDreamImpactGate = "DualSoulsHollowKnightVoiceDreamImpactGate";
    const string HollowKnightVoiceStyleGate = "DualSoulsHollowKnightVoiceStyleGate";
    const string HollowKnightVoiceTitleGate = "DualSoulsHollowKnightVoiceTitleGate";
    const string AchievementListType = "System.Collections.Generic.IReadOnlyList`1<Achievement>";

    /// <summary>
    /// Each of the four is woven whole or not at all, and on its own: without one, only what it serves is
    /// missing. The achievements hook the menu's list, never the game's awarding, which is what the port reports.
    /// </summary>
    static bool WeaveVoiceExtras(AssemblyDefinition game, AssemblyDefinition patches, List<string> notes)
    {
        var hooks = patches.MainModule.GetType(HollowKnightVoiceExtrasHooks);
        var changed = WeaveVoicePart(game.MainModule, "achievement list", HollowKnightVoiceAchievementGate, notes,
            module => PlanAchievementList(module, hooks));
        changed |= WeaveVoicePart(game.MainModule, "dream impact", HollowKnightVoiceDreamImpactGate, notes,
            module => PlanDreamImpact(module, hooks));
        changed |= WeaveVoicePart(game.MainModule, "menu style", HollowKnightVoiceStyleGate, notes,
            module => PlanMenuStyle(module, hooks));
        changed |= WeaveVoicePart(game.MainModule, "title", HollowKnightVoiceTitleGate, notes,
            module => PlanTitle(module, hooks));
        return changed;
    }

    /// <summary>The plan looks at everything first and changes nothing; it is null when anything does not fit.</summary>
    static bool WeaveVoicePart(
        ModuleDefinition module, string what, string gate, List<string> notes, Func<ModuleDefinition, Action?> plan)
    {
        if (module.GetType(gate) is not null)
        {
            notes.Add($"Hollow Knight voices ({what}): already woven; nothing to do");
            return false;
        }
        var weave = plan(module);
        if (weave is null)
        {
            notes.Add($"Hollow Knight voices ({what}): the game is not as expected; skipped");
            return false;
        }
        weave();
        AddVoiceGate(module, gate);
        notes.Add($"Hollow Knight voices ({what}): woven");
        return true;
    }

    static Action? PlanAchievementList(ModuleDefinition module, TypeDefinition? hooks)
    {
        var fill = FindVoiceMethod(module.GetType("MenuAchievementsList"), "PreInit", false, MetadataType.Void);
        var refresh = FindVoiceMethod(module.GetType("MenuAchievement"), "Refresh", false, MetadataType.Void);
        var with = FindVoiceMethod(hooks, "WithAchievements", true, MetadataType.GenericInstance, AchievementListType);
        var awarded = FindVoiceMethod(hooks, "IsAwarded", true, MetadataType.Boolean, "GameManager", "System.String");
        var text = FindVoiceMethod(hooks, "AchievementText", true, MetadataType.String, "System.String", "System.String");
        if (fill is null || refresh is null || with is null || awarded is null || text is null ||
            with.ReturnType.FullName != AchievementListType) return null;
        var lists = fill.Body.Instructions.Where(i => i.Operand is MethodReference
            { Name: "get_Achievements", Parameters.Count: 0 } get && get.ReturnType.FullName == AchievementListType).ToList();
        var questions = refresh.Body.Instructions.Where(i => i.Operand is MethodReference
            { Name: "IsAchievementAwarded", HasThis: true, Parameters.Count: 1, DeclaringType.FullName: "GameManager" }).ToList();
        var texts = LanguageCalls(refresh);
        if (lists.Count != 1 || questions.Count != 1 || texts.Count == 0) return null;
        return () =>
        {
            var il = fill.Body.GetILProcessor();
            il.InsertAfter(lists[0], il.Create(OpCodes.Call, module.ImportReference(with)));
            Redirect(questions, module.ImportReference(awarded));
            Redirect(texts, module.ImportReference(text));
        };
    }

    static Action? PlanDreamImpact(ModuleDefinition module, TypeDefinition? hooks)
    {
        var type = module.GetType("EnemyDreamnailReaction");
        var impact = FindVoiceMethod(type, "RecieveDreamImpact", false, MetadataType.Void);
        var before = FindVoiceMethod(hooks, "BeforeDreamImpact", true, MetadataType.Void, BehaviourType);
        if (impact is null || before is null || type!.BaseType?.FullName != BehaviourType) return null;
        return () =>
        {
            LengthenBranches(impact);
            var il = impact.Body.GetILProcessor();
            var first = impact.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Call, module.ImportReference(before)));
        };
    }

    static Action? PlanMenuStyle(ModuleDefinition module, TypeDefinition? hooks)
    {
        var styles = module.GetType("MenuStyles");
        var load = FindVoiceMethod(styles, "LoadStyle", false, MetadataType.Void, "System.Boolean", "System.Boolean");
        var set = FindVoiceMethod(styles, "SetStyle", false, MetadataType.Void, "System.Int32", "System.Boolean", "System.Boolean");
        var option = module.GetType("UnityEngine.UI.MenuOptionHorizontal");
        var update = FindVoiceMethod(option, "UpdateText", false, MetadataType.Void);
        var selected = FindVoiceMethod(option, "GetSelectedOptionText", false, MetadataType.String);
        var beforeLoad = FindVoiceMethod(hooks, "BeforeLoadStyle", true, MetadataType.Void);
        var afterLoad = FindVoiceMethod(hooks, "AfterLoadStyle", true, MetadataType.Void, "MenuStyles");
        var beforeSet = FindVoiceMethod(hooks, "BeforeSetStyle", true, MetadataType.Boolean, "MenuStyles", "System.Int32", "System.Boolean");
        var text = FindVoiceMethod(hooks, "StyleText", true, MetadataType.String, "System.String", "System.String");
        if (load is null || set is null || update is null || selected is null ||
            beforeLoad is null || afterLoad is null || beforeSet is null || text is null) return null;
        var updateTexts = LanguageCalls(update);
        var selectedTexts = LanguageCalls(selected);
        if (updateTexts.Count == 0 || selectedTexts.Count == 0) return null;
        return () =>
        {
            CallBeforeReturns(load, module.ImportReference(afterLoad));
            var loadIl = load.Body.GetILProcessor();
            loadIl.InsertBefore(load.Body.Instructions[0], loadIl.Create(OpCodes.Call, module.ImportReference(beforeLoad)));

            LengthenBranches(set);
            var il = set.Body.GetILProcessor();
            var first = set.Body.Instructions[0];
            foreach (var next in new[]
            {
                il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldarg, set.Parameters[0]), il.Create(OpCodes.Ldarg, set.Parameters[2]),
                il.Create(OpCodes.Call, module.ImportReference(beforeSet)), il.Create(OpCodes.Starg, set.Parameters[2]),
            }) il.InsertBefore(first, next);

            Redirect(updateTexts, module.ImportReference(text));
            Redirect(selectedTexts, module.ImportReference(text));
        };
    }

    static Action? PlanTitle(ModuleDefinition module, TypeDefinition? hooks)
    {
        var title = module.GetType("MenuStyleTitle");
        var set = FindVoiceMethod(title, "SetTitle", false, MetadataType.Void, "System.Int32");
        var after = FindVoiceMethod(hooks, "AfterSetTitle", true, MetadataType.Void, "MenuStyleTitle");
        if (set is null || after is null) return null;
        return () => CallBeforeReturns(set, module.ImportReference(after));
    }

    /// <summary>Language.Get(key, sheet): in the game itself, or in an assembly of its own in later versions.</summary>
    static List<Instruction> LanguageCalls(MethodDefinition method) =>
        method.Body.Instructions.Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference
        {
            Name: "Get", HasThis: false, Parameters.Count: 2, ReturnType.MetadataType: MetadataType.String,
            DeclaringType.Name: "Language",
        } get && get.Parameters.All(parameter => parameter.ParameterType.MetadataType == MetadataType.String)).ToList();

    static void Redirect(List<Instruction> calls, MethodReference hook)
    {
        foreach (var call in calls)
        {
            call.OpCode = OpCodes.Call;
            call.Operand = hook;
        }
    }

    static void CallBeforeReturns(MethodDefinition target, MethodReference hook)
    {
        LengthenBranches(target);
        var il = target.Body.GetILProcessor();
        foreach (var exit in target.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ret).ToList())
        {
            // The return itself becomes the first new instruction, so whatever jumped to it runs the hook too.
            exit.OpCode = OpCodes.Ldarg_0;
            var call = il.Create(OpCodes.Call, hook);
            il.InsertAfter(exit, call);
            il.InsertAfter(call, il.Create(OpCodes.Ret));
        }
    }
}
