using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver;

// The optional hooks of the voices; Builtin.cs has the ones a port cannot do without.
internal static partial class Builtin
{
    const string HollowKnightVoiceHooks = "DualSouls.Voices.HollowKnightVoiceHooks";
    const string HollowKnightVoiceGate = "DualSoulsHollowKnightVoiceGate";
    const string BehaviourType = "UnityEngine.MonoBehaviour";

    /// <summary>
    /// Lets the voices know when a page of dialogue appears and goes.
    ///
    /// Unlike the gameplay hooks these are optional. When the game does not look
    /// as expected nothing is changed, the port goes on, and the missing gate
    /// type tells the patches that voices are unavailable. What the hook needs from
    /// the dialogue box is read here, so the patches compile whatever it looks like.
    /// </summary>
    static bool WeaveHollowKnightVoiceHooks(
        AssemblyDefinition game, AssemblyDefinition patches, List<string> notes)
    {
        var module = game.MainModule;
        if (module.GetType(HollowKnightVoiceGate) is not null)
        {
            notes.Add("Hollow Knight voices: already woven; nothing to do");
            return false;
        }
        MethodDefinition? Find(TypeDefinition? type, string name, bool isStatic, params string[] parameters)
        {
            var matches = (type?.Methods ?? Enumerable.Empty<MethodDefinition>()).Where(method =>
                method.Name == name && method.HasBody && method.IsStatic == isStatic && !method.HasGenericParameters &&
                method.ReturnType.MetadataType == MetadataType.Void &&
                method.Body.Instructions.Any(instruction => instruction.OpCode == OpCodes.Ret) &&
                method.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(parameters)).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }
        var box = module.GetType("DialogueBox");
        var hooks = patches.MainModule.GetType(HollowKnightVoiceHooks);
        FieldDefinition? Field(string name, string type)
        {
            var field = box?.Fields.FirstOrDefault(field => field.Name == name);
            return field is { IsStatic: false } && field.FieldType.FullName == type ? field : null;
        }
        var conversation = Field("currentConversation", "System.String");
        var current = Field("currentPage", "System.Int32");
        var show = Find(box, "ShowPage", false, "System.Int32");
        var hide = Find(box, "HideText", false);
        var shown = Find(hooks, "AfterShowPage", true,
            BehaviourType, "System.String", "System.Int32", "System.Int32");
        var hidden = Find(hooks, "BeforeHideText", true);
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
        hide.Body.GetILProcessor().InsertBefore(hide.Body.Instructions[0],
            Instruction.Create(OpCodes.Call, hiddenReference));
        module.Types.Add(new TypeDefinition("", HollowKnightVoiceGate,
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, module.TypeSystem.Object));
        notes.Add("Hollow Knight voices: dialogue pages woven");
        return true;
    }
}
