using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver;

internal static partial class Builtin
{
    /// <summary>
    /// Lets FAST TRANSITIONS shorten the wait for the fade before a room change (#174).
    ///
    /// Hollow Knight counts that half second in real time, which a faster game does not shorten. The one place
    /// that reads the time there asks the patches instead. Silksong counts game time and needs none of this.
    /// </summary>
    internal static bool WeaveHollowKnightFadeWait(
        AssemblyDefinition game, AssemblyDefinition patches, List<string> notes)
    {
        const string Name = "Hollow Knight fade wait";
        var move = game.MainModule.GetType("GameManager")?.NestedTypes
            .Where(type => type.Name.StartsWith("<BeginSceneTransitionRoutine>", StringComparison.Ordinal))
            .SelectMany(type => type.Methods).Where(method => method.Name == "MoveNext" && method.HasBody).ToList();
        var hook = patches.MainModule.GetType("DualSouls.Mods.HollowKnight.HollowKnightGameplayHooks")?.Methods
            .SingleOrDefault(method => method.Name == "FadeDelta" && method.IsPublic && method.IsStatic &&
                !method.HasParameters && method.ReturnType.MetadataType == MetadataType.Single);
        if (move is not { Count: 1 } || hook is null)
        {
            notes.Add(Name + ": the room change is not as expected; not shortened");
            return false;
        }
        var calls = move[0].Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Call).ToList();
        bool Calls(Instruction call, string type, string name) => call.Operand is MethodReference method &&
            method.Name == name && method.DeclaringType.FullName == type;
        if (calls.Any(call => Calls(call, hook.DeclaringType.FullName, hook.Name)))
        {
            notes.Add(Name + ": already woven; nothing to do");
            return false;
        }
        var reads = calls.Where(call => Calls(call, "UnityEngine.Time", "get_unscaledDeltaTime")).ToList();
        if (reads.Count != 1)
        {
            notes.Add(Name + ": " + reads.Count + " readings of the time instead of one; not shortened");
            return false;
        }
        reads[0].Operand = game.MainModule.ImportReference(hook);
        notes.Add(Name + ": woven; fast transitions shorten it");
        return true;
    }
}
