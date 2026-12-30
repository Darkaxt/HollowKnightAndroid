using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using static ModWeaver.RegressionTests.Program;
using Reflection = System.Reflection;

namespace ModWeaver.RegressionTests;

// The gameplay hooks as both versions of Silksong get them: where they are called, what a grant does at run time, and that a
// half-done weave is refused.
internal static class SilksongGameplayTests
{
    internal static void Hooks(bool current)
    {
        using var fixture = new Fixture();
        SilksongGameplayFixture.Prepare(fixture, current);

        var notes = Builtin.Apply(fixture.Staged);
        True(notes.Any(n => n.Contains("Silksong gameplay hooks", StringComparison.Ordinal)),
            "Silksong gameplay hooks report their result");
        using (var rewritten = AssemblyDefinition.ReadAssembly(Path.Combine(fixture.Staged, "Assembly-CSharp.dll")))
        {
            foreach (var expected in new[]
            {
                ("HealthManager", "Hit", "BeforeEnemyHit"),
                ("HeroController", "TakeDamage", "BeforeHeroDamage"),
                ("HeroController", "Die", "BeforeHeroDeath"),
                ("CurrencyManager", "ChangeCurrency", "BeforeCurrencyChange"),
                ("CurrencyManager", "AddGeoQuietly", "BeforeAddGeoQuietly"),
                ("EnemyJournalManager", "RecordKill", "BeforeJournalKill"),
                ("ToolItem", "get_IsEquipped", "ShouldForceToolEquipped"),
                ("ToolItemManager", "TryReplenishTools", "BeforeToolReplenishCost"),
                ("PlayerData", "SetBool", "BeforeAuthoritativeBoolSet"),
                ("PlayerData", "AddSilk", "BeginAuthoritativeSilkGrant"),
                ("PlayerData", "AddSilk", "EndAuthoritativeSilkGrant"),
                ("HeroController", "AddSilkParts", "BeginAuthoritativeSilkPartsGrant"),
                ("HeroController", "AddSilkParts", "EndAuthoritativeSilkPartsGrant"),
                ("GameMap", "UpdateGameMap", "BeginAuthoritativeMapUpdate"),
                ("GameMap", "UpdateGameMap", "EndAuthoritativeMapUpdate"),
                ("InventoryToolCrestSlot", "set_SaveData", "BeforeAuthoritativeCrestSlotSet"),
                ("DeliveryQuestItem", "TakeHit", "BeforeDeliveryHit"),
                ("DeliveryQuestItem", "BreakAll", "ShouldKeepDeliveries"),
                ("DeliveryQuestItem", "BreakAllNoEffects", "ShouldKeepDeliveries"),
                ("SaveGameData", ".ctor", "BeforeSaveGameData"),
                ("PlayerData", "get_FleaGamesIsJugglingChampion", "FleaGameTarget"),
                ("PlayerData", "get_FleaGamesIsDodgingSethChampion", "FleaGameTarget"),
                ("GetConstantsValue", "OnEnter", "FinishConstantsValue"),
            })
            {
                var target = rewritten.MainModule.GetType(expected.Item1).Methods.Single(m => m.Name == expected.Item2);
                True(target.Body.Instructions.Any(i => i.OpCode == OpCodes.Call &&
                    i.Operand is MethodReference called && called.DeclaringType.FullName ==
                    "DualSouls.Mods.Silksong.SilksongGameplayHooks" && called.Name == expected.Item3),
                    expected.Item1 + "." + expected.Item2 + " calls " + expected.Item3);
            }
            True(rewritten.MainModule.GetType("GetConstantsValue").Methods.Single(m => m.Name == "OnEnter")
                .Body.Instructions.All(i => !(i.Operand is MethodReference called && called.Name == "Finish")),
                "GetConstantsValue.OnEnter finishes through FinishConstantsValue only");
            var saveCtorWoven = rewritten.MainModule.GetType("SaveGameData").Methods.Single(m => m.Name == ".ctor");
            True(saveCtorWoven.Body.Instructions[0].OpCode.Code is Code.Ldarga or Code.Ldarga_S &&
                saveCtorWoven.Body.Instructions[0].Operand == saveCtorWoven.Parameters[0],
                "SaveGameData.ctor passes playerData by reference before the base constructor");
            var updateMap = rewritten.MainModule.GetType("GameMap").Methods.Single(m => m.Name == "UpdateGameMap");
            Equal(1, updateMap.Body.Instructions.Count(i => i.OpCode == OpCodes.Ret),
                "GameMap.UpdateGameMap has one guarded return epilogue");
            Equal(1, updateMap.Body.Instructions.Count(i => i.OpCode == OpCodes.Call &&
                i.Operand is MethodReference called && called.Name == "EndAuthoritativeMapUpdate"),
                "GameMap.UpdateGameMap ends authoritative ownership exactly once");
            var addSilk = rewritten.MainModule.GetType("PlayerData").Methods.Single(m => m.Name == "AddSilk");
            Equal(1, addSilk.Body.Instructions.Count(i => i.OpCode == OpCodes.Ret),
                "PlayerData.AddSilk has one guarded return epilogue");
            Equal(1, addSilk.Body.Instructions.Count(i => i.OpCode == OpCodes.Call &&
                i.Operand is MethodReference called && called.Name == "EndAuthoritativeSilkGrant"),
                "PlayerData.AddSilk ends authoritative rebasing exactly once");
            Equal(1, addSilk.Body.ExceptionHandlers.Count(handler =>
                handler.HandlerType == ExceptionHandlerType.Finally),
                "PlayerData.AddSilk guards authoritative rebasing with finally");
            var addSilkFinally = addSilk.Body.ExceptionHandlers.Single();
            var addSilkBegin = addSilk.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
                i.Operand is MethodReference called && called.Name == "BeginAuthoritativeSilkGrant");
            True(addSilk.Body.Instructions.IndexOf(addSilkBegin) <
                addSilk.Body.Instructions.IndexOf(addSilkFinally.TryStart),
                "PlayerData.AddSilk begin runs before the guarded original body");
            var addSilkParts = rewritten.MainModule.GetType("HeroController").Methods.Single(m => m.Name == "AddSilkParts");
            Equal(1, addSilkParts.Body.Instructions.Count(i => i.OpCode == OpCodes.Ret),
                "HeroController.AddSilkParts has one guarded return epilogue");
            Equal(1, addSilkParts.Body.Instructions.Count(i => i.OpCode == OpCodes.Call &&
                i.Operand is MethodReference called && called.Name == "EndAuthoritativeSilkPartsGrant"),
                "HeroController.AddSilkParts ends authoritative rebasing exactly once");
            Equal(1, addSilkParts.Body.ExceptionHandlers.Count(handler =>
                handler.HandlerType == ExceptionHandlerType.Finally),
                "HeroController.AddSilkParts guards authoritative rebasing with finally");
            var addSilkPartsFinally = addSilkParts.Body.ExceptionHandlers.Single();
            var addSilkPartsBegin = addSilkParts.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
                i.Operand is MethodReference called && called.Name == "BeginAuthoritativeSilkPartsGrant");
            True(addSilkParts.Body.Instructions.IndexOf(addSilkPartsBegin) <
                addSilkParts.Body.Instructions.IndexOf(addSilkPartsFinally.TryStart),
                "HeroController.AddSilkParts begin runs before the guarded original body");
            foreach (string hook in new[] { "BeginAuthoritativeSilkPartsGrant", "EndAuthoritativeSilkPartsGrant" })
            {
                var call = addSilkParts.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
                    i.Operand is MethodReference called && called.Name == hook);
                Equal("playerData", (call.Previous?.Operand as FieldReference)?.Name,
                    hook + " receives the exact HeroController PlayerData owner");
            }
        }
        AssertSilkGrantRuntime(fixture.Staged);
        True(Builtin.Apply(fixture.Staged).Any(n => n.Contains("already woven", StringComparison.Ordinal)),
            "Silksong gameplay weave is idempotent");
    }

    static void AssertSilkGrantRuntime(string staged)
    {
        var context = new AssemblyLoadContext("silk-grant-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        Reflection.Assembly Open(string path)
        {
            using var stream = File.OpenRead(path);
            return context.LoadFromStream(stream);
        }
        context.Resolving += (_, name) =>
        {
            string path = Path.Combine(staged, name.Name + ".dll");
            return File.Exists(path) ? Open(path) : null;
        };
        try
        {
            var game = Open(Path.Combine(staged, "Assembly-CSharp.dll"));
            var patches = Open(Path.Combine(staged, "SilksongPatches.dll"));
            var playerType = game.GetType("PlayerData")!;
            var heroType = game.GetType("HeroController")!;
            var hooks = patches.GetType("DualSouls.Mods.Silksong.SilksongGameplayHooks")!;
            var addSilk = playerType.GetMethod("AddSilk")!;
            var addSilkParts = heroType.GetMethod("AddSilkParts")!;

            void ResetHooks()
            {
                foreach (string field in new[] { "Depth", "MaxDepth", "BeginCalls", "EndCalls" })
                    hooks.GetField(field)!.SetValue(null, 0);
            }
            int Hook(string field) => (int)hooks.GetField(field)!.GetValue(null)!;
            void Balanced(int calls, int maxDepth, string path)
            {
                Equal(calls, Hook("BeginCalls"), path + " begin count");
                Equal(calls, Hook("EndCalls"), path + " end count");
                Equal(0, Hook("Depth"), path + " balanced depth");
                Equal(maxDepth, Hook("MaxDepth"), path + " maximum nesting");
            }
            static void InvokeThrows(Reflection.MethodInfo method, object target, int amount, string path)
            {
                try { method.Invoke(target, new object[] { amount }); }
                catch (Reflection.TargetInvocationException error)
                    when (error.InnerException is InvalidOperationException) { return; }
                throw new InvalidOperationException(path + ": expected InvalidOperationException");
            }

            ResetHooks();
            object player = Activator.CreateInstance(playerType)!;
            Equal(true, addSilk.Invoke(player, new object[] { 2 }), "PlayerData.AddSilk Boolean result");
            Balanced(1, 1, "PlayerData.AddSilk normal return");

            ResetHooks();
            player = Activator.CreateInstance(playerType)!;
            InvokeThrows(addSilk, player, -1, "PlayerData.AddSilk throw");
            Balanced(1, 1, "PlayerData.AddSilk throw");

            ResetHooks();
            player = Activator.CreateInstance(playerType)!;
            object hero = Activator.CreateInstance(heroType, player)!;
            InvokeThrows(addSilkParts, hero, -1, "HeroController.AddSilkParts throw");
            Balanced(1, 1, "HeroController.AddSilkParts throw");

            ResetHooks();
            player = Activator.CreateInstance(playerType)!;
            hero = Activator.CreateInstance(heroType, player)!;
            addSilkParts.Invoke(hero, new object[] { 2 });
            Balanced(2, 2, "nested AddSilkParts to AddSilk");
            Equal(2, playerType.GetField("silk")!.GetValue(player), "nested whole-Silk mutation");
            Equal(2, playerType.GetField("silkParts")!.GetValue(player), "nested Silk-part mutation");
        }
        finally { context.Unload(); }
    }

    internal static void PartialWeaveFailsClosed()
    {
        using var fixture = new Fixture();
        SilksongGameplayFixture.Prepare(fixture);
        Builtin.Apply(fixture.Staged);
        string path = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        using (var game = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true }))
        {
            var hit = game.MainModule.GetType("HealthManager").Methods.Single(m => m.Name == "Hit");
            var call = hit.Body.Instructions.Single(i => i.OpCode == OpCodes.Call &&
                i.Operand is MethodReference called && called.Name == "BeforeEnemyHit");
            var processor = hit.Body.GetILProcessor();
            processor.Remove(call.Previous.Previous);
            processor.Remove(call.Previous);
            processor.Remove(call);
            game.Write(path);
        }
        Throws<InvalidOperationException>(() => Builtin.Apply(fixture.Staged),
            "partial Silksong gameplay weave must fail closed");
    }

    internal static void MissingSignatureFailsClosed()
    {
        using var fixture = new Fixture();
        SilksongGameplayFixture.Prepare(fixture);
        string path = Path.Combine(fixture.Staged, "SilksongPatches.dll");
        using (var patches = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true }))
        {
            var hooks = patches.MainModule.GetType("DualSouls.Mods.Silksong.SilksongGameplayHooks");
            hooks.Methods.Remove(hooks.Methods.Single(method => method.Name == "BeforeHeroDamage"));
            patches.Write(path);
        }
        Throws<InvalidOperationException>(() => Builtin.Apply(fixture.Staged),
            "missing Silksong gameplay hook signature must fail closed");
    }
}
