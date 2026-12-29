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
    /// Silksong's restore points are saves of their own and are told of as well, and
    /// so is the file with what the slots share, in both games. A new game in a slot
    /// that was emptied in another way than by clearing it counts as clearing it.
    /// </summary>
    internal static bool WeaveSaveMarks(AssemblyDefinition game, AssemblyDefinition patches, List<string> notes)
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
        var start = Find(module.GetType("Platform"), "PrepareForNewGame", false, "System.Int32");
        if (start is not null)
        {
            LengthenBranches(start);
            Before(start, beforeClear);
        }
        module.Types.Add(new TypeDefinition("", SaveMarksGate,
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, module.TypeSystem.Object));
        notes.Add("save marks: woven into the game's save method");
        notes.Add(start is not null
            ? "save marks: woven into the start of a new game"
            : "save marks: the start of a new game is not as expected; only a cleared slot is noticed");
        notes.Add(WeaveShared()
            ? "save marks: woven into the game's shared progress"
            : "save marks: the game's shared progress is not as expected; the launcher will ask about it");
        if (module.GetType("DesktopSaveRestoreHandler") is { } restore)
            notes.Add(WeaveRestorePoints(module, restore)
                ? "save marks: woven into the game's restore points"
                : "save marks: the game's restore points are not as expected; the launcher will ask about them");
        return true;

        // Changed: where the slot being played is known. Written: where the content is, on a thread of its own in Silksong.
        bool WeaveShared()
        {
            var changed = Find(module.GetType("CustomSharedData"), "OnModified", false);
            var written = Find(module.GetType("JsonSharedData"), "WriteAllBytesSafe", true, "System.String", "System.Byte[]");
            var onChange = Find(marks, "SharedChanged", true);
            var beforeShared = Find(marks, "BeforeSharedWrite", true, "System.String", "System.Byte[]");
            if (changed is null || written is null || onChange is null || beforeShared is null) return false;
            LengthenBranches(changed);
            LengthenBranches(written);
            Before(changed, onChange);
            Before(written, beforeShared);
            return true;
        }

        // Silksong only. Written: the call that writes the file, which lies in a lambda, becomes the marks' own.
        // Restored: the marks are told before the game makes one of them the slot's save.
        bool WeaveRestorePoints(ModuleDefinition module, TypeDefinition handler)
        {
            var writes = handler.NestedTypes.Append(handler).SelectMany(type => type.Methods)
                .Where(method => method.HasBody && method.Body.Instructions.Any(i =>
                    i.OpCode == OpCodes.Newobj && i.Operand is MethodReference { DeclaringType.Name: "RestorePointFileWrapper" }))
                .SelectMany(method => method.Body.Instructions)
                .Where(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference
                    { Name: "WriteAllBytes", DeclaringType.FullName: "System.IO.File", Parameters.Count: 2 }).ToList();
            var button = module.GetType("UnityEngine.UI.SaveSlotButton");
            var back = Find(button, "OverrideSaveData", false, "RestorePointData");
            var slot = button?.Properties.SingleOrDefault(p => p.Name == "SaveSlotIndex" && p.PropertyType.MetadataType == MetadataType.Int32)?.GetMethod;
            var writePoint = Find(marks, "WriteRestorePoint", true, "System.String", "System.Byte[]");
            var beforeRestore = Find(marks, "BeforeRestore", true, "System.Int32");
            if (writes.Count != 1 || back is null || slot is null || writePoint is null || beforeRestore is null) return false;

            writes[0].Operand = module.ImportReference(writePoint);
            LengthenBranches(back);
            var il = back.Body.GetILProcessor();
            var first = back.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Call, slot));
            il.InsertBefore(first, il.Create(OpCodes.Call, module.ImportReference(beforeRestore)));
            return true;
        }
    }
}
