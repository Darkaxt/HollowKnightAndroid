using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver.RegressionTests;

internal static class RestorePointFixture
{
    // The two places of Silksong's restore points: a lambda that writes the file, and the menu's way back to one.
    internal static void Add(ModuleDefinition module)
    {
        var types = module.TypeSystem;
        TypeDefinition Class(string space, string name)
        {
            var type = new TypeDefinition(space, name, TypeAttributes.Public, types.Object);
            module.Types.Add(type);
            return type;
        }
        MethodDefinition Constructor(TypeDefinition type)
        {
            var made = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName |
                MethodAttributes.RTSpecialName | MethodAttributes.HideBySig, types.Void);
            made.Body.GetILProcessor().Emit(OpCodes.Ret);
            type.Methods.Add(made);
            return made;
        }
        var wrapper = Constructor(Class("", "RestorePointFileWrapper"));
        var writeAll = module.ImportReference(typeof(File).GetMethod("WriteAllBytes", new[] { typeof(string), typeof(byte[]) }));
        var closure = new TypeDefinition("", "<>c__DisplayClass2_0", TypeAttributes.NestedPrivate, types.Object);
        Class("", "DesktopSaveRestoreHandler").NestedTypes.Add(closure);
        foreach (string name in new[] { "WritePoint", "WriteVersionCopy" })
        {
            var il = Fixture.Method(closure, name, types.Void, isStatic: false).Body.GetILProcessor();
            if (name == "WritePoint") { il.Emit(OpCodes.Newobj, wrapper); il.Emit(OpCodes.Pop); }
            il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Call, writeAll); il.Emit(OpCodes.Ret);
        }
        var button = Class("UnityEngine.UI", "SaveSlotButton");
        var slot = Fixture.Method(button, "get_SaveSlotIndex", types.Int32, isStatic: false);
        slot.Body.GetILProcessor().Emit(OpCodes.Ldc_I4_1); slot.Body.GetILProcessor().Emit(OpCodes.Ret);
        button.Properties.Add(new PropertyDefinition("SaveSlotIndex", PropertyAttributes.None, types.Int32) { GetMethod = slot });
        var back = Fixture.Method(button, "OverrideSaveData", types.Void, isStatic: false);
        Fixture.Parameter(back, "data", Class("", "RestorePointData"));
        back.Body.GetILProcessor().Emit(OpCodes.Ret);
    }
}
