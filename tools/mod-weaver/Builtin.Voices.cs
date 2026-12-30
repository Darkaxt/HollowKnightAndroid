using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver;

// The optional hooks of the voices; Builtin.cs has the ones a port cannot do without.
internal static partial class Builtin
{
    const string HollowKnightVoiceHooks = "DualSouls.Voices.HollowKnightVoiceHooks";
    const string HollowKnightVoiceGate = "DualSoulsHollowKnightVoiceGate";
    const string HollowKnightVoiceLangGate = "DualSoulsHollowKnightVoiceLangGate";
    const string HollowKnightVoiceAudioGate = "DualSoulsHollowKnightVoiceAudioGate";
    const string HollowKnightVoiceSceneGate = "DualSoulsHollowKnightVoiceSceneGate";
    const string LocalizationAssembly = "TeamCherry.Localization.dll";
    const string BehaviourType = "UnityEngine.MonoBehaviour";

    static readonly string[] VoiceAudioActionTypes =
    {
        "HutongGames.PlayMaker.Actions.AudioPlayerOneShot",
        "HutongGames.PlayMaker.Actions.AudioPlayerOneShotSingle",
        "HutongGames.PlayMaker.Actions.AudioPlaySimple",
    };

    /// <summary>
    /// Weaves the optional voice hooks: dialogue pages, Language.Get, and the three
    /// PlayMaker audio actions. When a target does not fit, it is skipped, noted, and
    /// the port continues. Without the dialogue pages nothing else is woven: the audio
    /// hooks would hold the game's own sounds back for a page that never comes.
    /// </summary>
    static bool WeaveHollowKnightVoiceHooks(
        AssemblyDefinition game, AssemblyDefinition patches,
        string assemblies, IAssemblyResolver resolver, List<string> notes)
    {
        var hooks = patches.MainModule.GetType(HollowKnightVoiceHooks);
        var changed = false;
        changed |= WeaveVoiceDialogue(game, hooks, notes);
        if (game.MainModule.GetType(HollowKnightVoiceGate) is null) return changed;
        changed |= WeaveVoiceAudioActions(game, hooks, notes);
        changed |= WeaveVoiceScenes(game, hooks, notes);
        changed |= WeaveVoiceDream(game, patches, notes);
        changed |= WeaveVoiceExtras(game, patches, notes);
        changed |= WeaveVoiceLanguage(game, hooks, assemblies, resolver, notes);
        return changed;
    }

    static MethodDefinition? FindVoiceMethod(
        TypeDefinition? type, string name, bool isStatic, MetadataType returnType, params string[] parameters)
    {
        var matches = (type?.Methods ?? Enumerable.Empty<MethodDefinition>()).Where(method =>
            method.Name == name && method.HasBody && method.IsStatic == isStatic && !method.HasGenericParameters &&
            method.ReturnType.MetadataType == returnType &&
            method.Body.Instructions.Any(instruction => instruction.OpCode == OpCodes.Ret) &&
            method.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(parameters)).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    static bool WeaveVoiceDialogue(AssemblyDefinition game, TypeDefinition? hooks, List<string> notes)
    {
        var module = game.MainModule;
        if (module.GetType(HollowKnightVoiceGate) is not null)
        {
            notes.Add("Hollow Knight voices: already woven; nothing to do");
            return false;
        }
        var box = module.GetType("DialogueBox");
        FieldDefinition? Field(string name, string type)
        {
            var field = box?.Fields.FirstOrDefault(field => field.Name == name);
            return field is { IsStatic: false } && field.FieldType.FullName == type ? field : null;
        }
        var conversation = Field("currentConversation", "System.String");
        var current = Field("currentPage", "System.Int32");
        var show = FindVoiceMethod(box, "ShowPage", false, MetadataType.Void, "System.Int32");
        var hide = FindVoiceMethod(box, "HideText", false, MetadataType.Void);
        var shown = FindVoiceMethod(hooks, "AfterShowPage", true, MetadataType.Void,
            BehaviourType, "System.String", "System.Int32", "System.Int32");
        var hiddenWithBox = FindVoiceMethod(hooks, "BeforeHideText", true, MetadataType.Void, BehaviourType);
        var hiddenPlain = hiddenWithBox is null
            ? FindVoiceMethod(hooks, "BeforeHideText", true, MetadataType.Void)
            : null;
        var hidden = hiddenWithBox ?? hiddenPlain;
        if (show is null || hide is null || shown is null || hidden is null ||
            conversation is null || current is null || box!.BaseType?.FullName != BehaviourType)
        {
            notes.Add("Hollow Knight voices: the dialogue box is not as expected; ported without voices");
            return false;
        }

        var shownReference = module.ImportReference(shown);
        var hiddenReference = module.ImportReference(hidden);
        LengthenBranches(show);
        var il = show.Body.GetILProcessor();
        foreach (var exit in show.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ret).ToList())
        {
            // The return itself becomes the first new instruction, so whatever jumped to it runs the hook too.
            exit.OpCode = OpCodes.Ldarg_0;
            var last = exit;
            foreach (var next in new[]
            {
                il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, conversation),
                il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, current),
                il.Create(OpCodes.Ldarg, show.Parameters[0]), il.Create(OpCodes.Call, shownReference),
                il.Create(OpCodes.Ret),
            })
            {
                il.InsertAfter(last, next);
                last = next;
            }
        }
        var hideIl = hide.Body.GetILProcessor();
        var hideFirst = hide.Body.Instructions[0];
        if (hiddenWithBox is not null)
            hideIl.InsertBefore(hideFirst, hideIl.Create(OpCodes.Ldarg_0));
        hideIl.InsertBefore(hideFirst, hideIl.Create(OpCodes.Call, hiddenReference));
        AddVoiceGate(module, HollowKnightVoiceGate);
        notes.Add("Hollow Knight voices: dialogue pages woven");
        return true;
    }

    static bool WeaveVoiceAudioActions(AssemblyDefinition game, TypeDefinition? hooks, List<string> notes)
    {
        var module = game.MainModule;
        if (module.GetType(HollowKnightVoiceAudioGate) is not null)
        {
            notes.Add("Hollow Knight voices (audio): already woven; nothing to do");
            return false;
        }
        var before = FindVoiceMethod(hooks, "BeforeAudioAction", true, MetadataType.Boolean, "System.Object");
        if (before is null)
        {
            notes.Add("Hollow Knight voices (audio): hook missing; skipped");
            return false;
        }

        var targets = new List<MethodDefinition>();
        foreach (var typeName in VoiceAudioActionTypes)
        {
            var actionType = module.GetType(typeName);
            var onEnter = FindVoiceMethod(actionType, "OnEnter", false, MetadataType.Void);
            if (onEnter is null)
            {
                notes.Add($"Hollow Knight voices (audio): {typeName}.OnEnter is not as expected; skipped");
                return false;
            }
            targets.Add(onEnter);
        }

        var beforeRef = module.ImportReference(before);
        foreach (var onEnter in targets)
        {
            LengthenBranches(onEnter);
            var il = onEnter.Body.GetILProcessor();
            var first = onEnter.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Call, beforeRef));
            il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
            il.InsertBefore(first, il.Create(OpCodes.Ret));
        }

        AddVoiceGate(module, HollowKnightVoiceAudioGate);
        notes.Add("Hollow Knight voices (audio): PlayMaker audio actions woven");
        return true;
    }

    static bool WeaveVoiceScenes(AssemblyDefinition game, TypeDefinition? hooks, List<string> notes)
    {
        var module = game.MainModule;
        if (module.GetType(HollowKnightVoiceSceneGate) is not null)
        {
            notes.Add("Hollow Knight voices (scenes): already woven; nothing to do");
            return false;
        }
        var animType = module.GetType("AnimatorSequence");
        var chainType = module.GetType("ChainSequence");
        var animBegin = FindVoiceMethod(animType, "Begin", false, MetadataType.Void);
        var animSkip = FindVoiceMethod(animType, "Skip", false, MetadataType.Void);
        var chainUpdate = FindVoiceMethod(chainType, "Update", false, MetadataType.Void);
        var afterBegin = FindVoiceMethod(hooks, "AfterAnimatorSequenceBegin", true, MetadataType.Void);
        var beforeSkip = FindVoiceMethod(hooks, "BeforeAnimatorSequenceSkip", true, MetadataType.Boolean);
        var beforeUpdate = FindVoiceMethod(hooks, "BeforeChainSequenceUpdate", true, MetadataType.Boolean);
        if (animBegin is null || animSkip is null || chainUpdate is null ||
            afterBegin is null || beforeSkip is null || beforeUpdate is null)
        {
            notes.Add("Hollow Knight voices (scenes): opening sequence types are not as expected; skipped");
            return false;
        }

        var afterBeginRef = module.ImportReference(afterBegin);
        LengthenBranches(animBegin);
        var beginIl = animBegin.Body.GetILProcessor();
        foreach (var exit in animBegin.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ret).ToList())
        {
            exit.OpCode = OpCodes.Call;
            exit.Operand = afterBeginRef;
            beginIl.InsertAfter(exit, beginIl.Create(OpCodes.Ret));
        }

        foreach (var (target, hook) in new[] { (animSkip, beforeSkip), (chainUpdate, beforeUpdate) })
        {
            var hookRef = module.ImportReference(hook);
            LengthenBranches(target);
            var il = target.Body.GetILProcessor();
            var first = target.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Call, hookRef));
            il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
            il.InsertBefore(first, il.Create(OpCodes.Ret));
        }

        AddVoiceGate(module, HollowKnightVoiceSceneGate);
        notes.Add("Hollow Knight voices (scenes): opening sequence hooks woven");
        return true;
    }

    static bool WeaveVoiceLanguage(
        AssemblyDefinition game, TypeDefinition? hooks,
        string assemblies, IAssemblyResolver resolver, List<string> notes)
    {
        var after = FindVoiceMethod(hooks, "AfterLanguageGet", true, MetadataType.String,
            "System.String", "System.String", "System.String");
        if (after is null)
        {
            notes.Add("Hollow Knight voices (language): hook missing; skipped");
            return false;
        }

        var locPath = Path.Combine(assemblies, LocalizationAssembly);
        if (File.Exists(locPath))
        {
            using var loc = AssemblyDefinition.ReadAssembly(locPath, new ReaderParameters
            {
                InMemory = true,
                AssemblyResolver = resolver,
            });
            if (!WeaveLanguageModule(loc.MainModule, "TeamCherry.Localization.Language", after, notes))
                return false;
            var tmpPath = locPath + ".tmp";
            try
            {
                loc.Write(tmpPath);
                File.Move(tmpPath, locPath, overwrite: true);
                notes.Add("Hollow Knight voices (language): TeamCherry.Localization.dll rewritten");
            }
            catch (Exception e)
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                notes.Add($"Hollow Knight voices (language): could not write {LocalizationAssembly} ({e.GetType().Name}: {e.Message})");
            }
            return false;
        }

        return WeaveLanguageModule(game.MainModule, "Language.Language", after, notes);
    }

    static bool WeaveLanguageModule(
        ModuleDefinition module, string typeName, MethodDefinition after, List<string> notes)
    {
        if (module.GetType(HollowKnightVoiceLangGate) is not null)
        {
            notes.Add("Hollow Knight voices (language): already woven; nothing to do");
            return false;
        }
        var langType = module.GetType(typeName);
        var get = FindVoiceMethod(langType, "Get", true, MetadataType.String, "System.String", "System.String");
        if (get is null)
        {
            notes.Add("Hollow Knight voices (language): Language.Get is not as expected; skipped");
            return false;
        }

        var afterRef = module.ImportReference(after);
        LengthenBranches(get);
        var il = get.Body.GetILProcessor();
        foreach (var exit in get.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ret).ToList())
        {
            // Evaluation stack already holds the return string; pass (value, key, sheetTitle).
            exit.OpCode = OpCodes.Ldarg_0;
            var last = exit;
            foreach (var next in new[]
            {
                il.Create(OpCodes.Ldarg_1),
                il.Create(OpCodes.Call, afterRef),
                il.Create(OpCodes.Ret),
            })
            {
                il.InsertAfter(last, next);
                last = next;
            }
        }
        AddVoiceGate(module, HollowKnightVoiceLangGate);
        notes.Add("Hollow Knight voices (language): Language.Get woven");
        return true;
    }

    static void AddVoiceGate(ModuleDefinition module, string gateType)
    {
        module.Types.Add(new TypeDefinition("", gateType,
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, module.TypeSystem.Object));
    }
}
