using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver.RegressionTests;

// What the slots share: a value that changes, and the file it is written to.
internal static class SharedProgressTests
{
    static void Return(MethodDefinition method) => method.Body.GetILProcessor().Emit(OpCodes.Ret);

    static TypeDefinition Class(ModuleDefinition module, string space, string name)
    {
        var type = new TypeDefinition(space, name, TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(type);
        return type;
    }

    static AssemblyDefinition Game(string write, string change, string newGame = "PrepareForNewGame")
    {
        var game = Fixture.NewAssembly("Assembly-CSharp");
        var module = game.MainModule;
        var types = module.TypeSystem;
        var callback = new GenericInstanceType(module.ImportReference(typeof(Action<>)));
        callback.GenericArguments.Add(types.Boolean);
        var platform = Class(module, "", "DesktopPlatform");
        var save = Fixture.Method(platform, "WriteSaveSlot", types.Void, isStatic: false);
        Fixture.Parameter(save, "slotIndex", types.Int32);
        Fixture.Parameter(save, "bytes", new ArrayType(types.Byte));
        Fixture.Parameter(save, "callback", callback);
        Return(save);
        var clear = Fixture.Method(platform, "ClearSaveSlot", types.Void, isStatic: false);
        Fixture.Parameter(clear, "slotIndex", types.Int32);
        Fixture.Parameter(clear, "callback", callback);
        Return(clear);
        var start = Fixture.Method(Class(module, "", "Platform"), newGame, types.Void, isStatic: false);
        Fixture.Parameter(start, "slotIndex", types.Int32);
        Return(start);
        Return(Fixture.Method(Class(module, "", "CustomSharedData"), change, types.Void, isStatic: false));
        var written = Fixture.Method(Class(module, "", "JsonSharedData"), write, types.Void);
        Fixture.Parameter(written, "path", types.String);
        Fixture.Parameter(written, "data", new ArrayType(types.Byte));
        Return(written);
        return game;
    }

    static AssemblyDefinition Patches()
    {
        var patches = Fixture.NewAssembly("Patches");
        var types = patches.MainModule.TypeSystem;
        var marks = Class(patches.MainModule, "DualSouls.Saves", "SaveMarks");
        var bytes = new ArrayType(types.Byte);
        void Hook(string name, params TypeReference[] parameters)
        {
            var hook = Fixture.Method(marks, name, types.Void);
            for (int i = 0; i < parameters.Length; i++) Fixture.Parameter(hook, "p" + i, parameters[i]);
            Return(hook);
        }
        Hook("BeforeWrite", types.Int32, bytes);
        Hook("BeforeClear", types.Int32);
        Hook("SharedChanged");
        Hook("BeforeSharedWrite", types.String, bytes);
        return patches;
    }

    static void Expect(bool holds, string what) { if (!holds) throw new InvalidOperationException(what); }

    static IList<Instruction> Body(AssemblyDefinition game, string type) => game.MainModule.GetType(type).Methods.Single().Body.Instructions;

    internal static void Run()
    {
        using var patches = Patches();
        using (var game = Game("WriteAllBytesSafe", "OnModified"))
        {
            var notes = new List<string>();
            Expect(Builtin.WeaveSaveMarks(game, patches, notes), "the marks are woven");
            Expect(notes.Any(n => n.Contains("woven into the game's shared progress")), "and say so");
            for (int run = 0; run < 2; run++)
            {
                var start = Body(game, "Platform");
                Expect(start.Count == 3 && start[1].Operand is MethodReference { Name: "BeforeClear" }, "a new game counts as clearing the slot");
                Expect(start[0].OpCode == OpCodes.Ldarg_1 || start[0].Operand is ParameterDefinition { Name: "slotIndex" }, "the slot is handed over");
                var change = Body(game, "CustomSharedData");
                Expect(change.Count == 2 && change[0].Operand is MethodReference { Name: "SharedChanged" }, "one call in front of a change");
                var write = Body(game, "JsonSharedData");
                Expect(write.Count == 4 && write[2].Operand is MethodReference { Name: "BeforeSharedWrite" }, "one call in front of the write");
                Expect(write[0].OpCode == OpCodes.Ldarg_0 || write[0].Operand is ParameterDefinition { Name: "path" }, "the path is handed over");
                Expect(write[1].OpCode == OpCodes.Ldarg_1 || write[1].Operand is ParameterDefinition { Name: "data" }, "the content is handed over");
                Expect(!Builtin.WeaveSaveMarks(game, patches, notes) && notes[^1].Contains("already"), "a second time changes nothing");
            }
        }
        using (var game = Game("WriteAllBytesSafe", "OnModified", "PrepareAnotherWay"))
        {
            var notes = new List<string>();
            Expect(Builtin.WeaveSaveMarks(game, patches, notes), "the slots are woven all the same");
            Expect(notes.Any(n => n.Contains("start of a new game is not as expected")), "another start is reported");
            Expect(Body(game, "Platform").Count == 1, "and left alone");
        }
        foreach (var (write, change) in new[] { ("WriteAnotherWay", "OnModified"), ("WriteAllBytesSafe", "OnAnotherEvent") })
        {
            using var game = Game(write, change);
            var notes = new List<string>();
            Expect(Builtin.WeaveSaveMarks(game, patches, notes), "the slots are woven all the same");
            Expect(notes.Any(n => n.Contains("shared progress is not as expected")), "another shape is reported");
            Expect(Body(game, "CustomSharedData").Count == 1 && Body(game, "JsonSharedData").Count == 1, "and left alone as a whole");
        }
    }
}
