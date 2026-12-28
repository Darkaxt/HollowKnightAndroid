using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver;

// Tells the save marks when the game writes or clears a save, in both games.
internal static partial class Builtin
{
    const string SaveMarksType = "DualSouls.Saves.SaveMarks";
    const string SaveMarksGate = "DualSoulsSaveMarksGate";

    /// <summary>
    /// Calls SaveMarks in front of DesktopPlatform's WriteSaveSlot and ClearSaveSlot.
    ///
    /// Optional, like the voices: without it a port still works, and the launcher
    /// asks about a save it has no mark for instead of uploading it by itself.
    /// </summary>
    static bool WeaveSaveMarks(AssemblyDefinition game, AssemblyDefinition patches, List<string> notes)
    {
        var module = game.MainModule;
        if (module.GetType(SaveMarksGate) is not null)
        {
            notes.Add("save marks: already woven; nothing to do");
            return false;
        }
        MethodDefinition? Find(TypeDefinition? type, string name, bool isStatic, params string[] parameters)
        {
            var matches = (type?.Methods ?? Enumerable.Empty<MethodDefinition>()).Where(method =>
                method.Name == name && method.HasBody && method.IsStatic == isStatic && !method.HasGenericParameters &&
                method.ReturnType.MetadataType == MetadataType.Void &&
                method.Parameters.Select(parameter => parameter.ParameterType.FullName).SequenceEqual(parameters)).ToList();
            return matches.Count == 1 ? matches[0] : null;
        }
        const string callback = "System.Action`1<System.Boolean>";
        var platform = module.GetType("DesktopPlatform");
        var marks = patches.MainModule.GetType(SaveMarksType);
        var write = Find(platform, "WriteSaveSlot", false, "System.Int32", "System.Byte[]", callback);
        var clear = Find(platform, "ClearSaveSlot", false, "System.Int32", callback);
        var beforeWrite = Find(marks, "BeforeWrite", true, "System.Int32", "System.Byte[]");
        var beforeClear = Find(marks, "BeforeClear", true, "System.Int32");
        if (write is null || clear is null || beforeWrite is null || beforeClear is null)
        {
            notes.Add("save marks: the game's save method is not as expected; the launcher will ask about each save");
            return false;
        }

        void Before(MethodDefinition method, MethodDefinition hook)
        {
            var il = method.Body.GetILProcessor();
            var first = method.Body.Instructions[0];
            for (int i = 0; i < hook.Parameters.Count; i++)
                il.InsertBefore(first, il.Create(OpCodes.Ldarg, method.Parameters[i]));
            il.InsertBefore(first, il.Create(OpCodes.Call, module.ImportReference(hook)));
        }
        LengthenBranches(write);
        LengthenBranches(clear);
        Before(write, beforeWrite);
        Before(clear, beforeClear);
        module.Types.Add(new TypeDefinition("", SaveMarksGate,
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, module.TypeSystem.Object));
        notes.Add("save marks: woven into the game's save method");
        return true;
    }
}
