using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Reflection = System.Reflection;

namespace ModWeaver.RegressionTests;

internal static class Program
{
    static int Main()
    {
        (string Name, Action Run)[] tests =
        {
            ("false prefix woven between postfixes", () => Composition(1, 2, 3)),
            ("false prefix woven before postfixes", () => Composition(2, 1, 3)),
            ("false prefix woven after postfixes", () => Composition(1, 3, 2)),
            ("default result when original is skipped", DefaultResult),
            ("prefix ordering and paired state", () => State(skip: false)),
            ("skipped prefix leaves state default, not postfix skipped", () => State(skip: true)),
            ("multiple postfixes in one class", MultiplePostfixes),
            ("void target and multiple returns", VoidTarget),
            ("finally and exceptional original paths", Finally),
            ("protected return and open-ended handler", ProtectedReturn),
            ("rejected patch leaves shared composition intact", RejectedPatch),
            ("missing direct method rejected before weaving", () => InvalidMember(field: false, signature: false)),
            ("missing direct field rejected before weaving", () => InvalidMember(field: true, signature: false)),
            ("wrong method signature rejected before weaving", () => InvalidMember(field: false, signature: true)),
            ("wrong field signature rejected before weaving", () => InvalidMember(field: true, signature: true)),
            ("dependency rejection cascades in reverse input order", DependencyCascade),
            ("missing assembly rejection still cascades", MissingAssembly),
            ("rejected assemblies unavailable to string targets", RejectedStringTarget),
            ("generic member resolution remains best-effort", GenericMembers),
            ("builtin weave survives plugin composition", BuiltinComposition),
            ("builtin Hollow Knight one-hit prefix", HollowKnightOneHitBuiltin),
            ("builtin Hollow Knight fade wait", FadeWaitTests.Run),
            ("builtin Hollow Knight gameplay event hooks", HollowKnightGameplayBuiltins),
            ("builtin HK map authority uses singleton and outer finally", HollowKnightMapAuthorityBuiltin),
            ("builtin HK voices follow every page and survive a second run", HollowKnightVoiceBuiltin),
            ("builtin HK voices never stop a port: another method", () => HollowKnightVoiceMisfit("method")),
            ("builtin HK voices never stop a port: a renamed member", () => HollowKnightVoiceMisfit("member")),
            ("builtin HK voices language and audio hooks fit, misfit, and survive a second run", HollowKnightVoiceExtraHooksBuiltin),
            ("builtin save marks are told of every save, in Hollow Knight", () => SaveMarksBuiltin(false)),
            ("builtin save marks are told of every save, in Silksong", () => SaveMarksBuiltin(true)),
            ("builtin save marks never stop a port", SaveMarksMisfit),
            ("builtin save marks are told of shared progress", SharedProgressTests.Run),
            ("builtin achievement hooks fit Hollow Knight", () => AchievementTests.Fits(false)),
            ("builtin achievement hooks fit Silksong", () => AchievementTests.Fits(true)),
            ("builtin achievement hooks never stop a port", AchievementTests.Misfit),
            ("builtin HK missing game assembly fails closed", () => HollowKnightUnreadableGame(false)),
            ("builtin HK unreadable game assembly fails closed", () => HollowKnightUnreadableGame(true)),
            ("builtin HK missing required target preserves files", () => HollowKnightRequiredFailure("missing")),
            ("builtin HK wrong hook signature preserves files", () => HollowKnightRequiredFailure("signature")),
            ("builtin HK partial prior weave preserves files", () => HollowKnightRequiredFailure("partial")),
            ("builtin HK malformed prior hook preserves files", () => HollowKnightRequiredFailure("malformed")),
            ("builtin HK complete weave wrong argument rejected", () => HollowKnightMalformedComplete("argument")),
            ("builtin HK complete weave wrong hook signature rejected", () => HollowKnightMalformedComplete("signature")),
            ("builtin HK complete weave missing outer finally rejected", () => HollowKnightMalformedComplete("finally")),
            ("builtin HK complete weave missing capability rejected", () => HollowKnightMalformedComplete("gate")),
            ("builtin HK complete weave duplicate hook rejected", () => HollowKnightMalformedComplete("duplicate")),
            ("builtin Silksong gameplay hooks are exact and idempotent", () => SilksongGameplayBuiltins(false)),
            ("builtin Silksong gameplay hooks fit 1.1.33502", () => SilksongGameplayBuiltins(true)),
            ("builtin Silksong partial gameplay weave fails closed", SilksongPartialGameplayWeaveFailsClosed),
            ("builtin Silksong missing gameplay signature fails closed", SilksongMissingGameplaySignatureFailsClosed),
            ("builtin names a target that does not fit and exits 1", BuiltinNamesItsFailure),
            ("builtin tells trouble with the files apart", BuiltinUnwritableGame),
            ("__instance on a static target is null", StaticInstance),
        };
        var failed = 0;
        foreach (var (name, run) in tests)
        {
            try
            {
                run();
                Console.WriteLine("PASS " + name);
            }
            catch (Exception e)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}\n{e}");
            }
        }
        Console.WriteLine($"{tests.Length - failed}/{tests.Length} regression tests passed");
        return failed == 0 ? 0 : 1;
    }

    static void Composition(params int[] order)
    {
        using var fixture = new Fixture();
        var a = fixture.Plugin("A", new Patch { Digit = 1, PostfixArgumentDelta = 1 });
        var b = fixture.Plugin("B", new Patch
        {
            Prefix = false, Result = 4, State = 37, ArgumentDelta = 3,
            PostfixArgumentDelta = 2, Digit = 2, PrefixDigit = 9,
        });
        var c = fixture.Plugin("C", new Patch { Digit = 3, ReturnResult = true, ArgumentByValue = true });
        var plugins = new[] { a, b, c };
        var reports = fixture.Run(order.Select(i => plugins[i - 1]).ToArray());
        foreach (var report in reports) Accepted(report);
        Structure(fixture, "Run", resultLocals: 4);

        using var run = fixture.Load();
        run.Enable("A", "B", "C");
        var expected = order.Aggregate(4, (result, digit) => result * 10 + digit);
        Equal((expected, 8), run.Call(2), "shared result and ref argument");
        Equal(0, run.GameField("OriginalCalls"), "original skipped");
        Equal(order.Aggregate(9, (trace, digit) => trace * 10 + digit), run.GameField("Trace"), "postfix order");
        foreach (var name in new[] { "A", "B", "C" })
        {
            Equal(1, run.PatchField(name, "PostfixCalls"), name + " postfix executes once");
            Equal(10, run.PatchField(name, "InstanceSeen"), name + " __instance");
        }
        Equal(37, run.PatchField("B", "StateSeen"), "state from false prefix");
        Equal(10, run.PatchField("B", "PrefixInstanceSeen"), "prefix __instance");
        var resultBefore = 4;
        var argumentBefore = 5;
        foreach (var digit in order)
        {
            var name = plugins[digit - 1].Name.Name;
            Equal(resultBefore, run.PatchField(name, "ResultSeen"), name + " sees preceding result");
            Equal(argumentBefore, run.PatchField(name, "ArgumentSeen"), name + " sees preceding ref changes");
            resultBefore = resultBefore * 10 + digit;
            if (digit != 3) argumentBefore += digit;
        }

        run.Reset();
        run.Enable("A", "C");
        Equal((1413, 5), run.Call(2), "disabled false prefix cannot skip original");
        Equal(1, run.GameField("OriginalCalls"), "original runs with skip plugin off");
        Equal(0, run.PatchField("B", "PostfixCalls"), "disabled plugin postfix stays off");
        Equal(0, run.PatchField("B", "PrefixCalls"), "disabled plugin prefix stays off");

        run.Reset();
        run.Enable("B");
        Equal((42, 7), run.Call(2), "other postfix gates stay independent");
        Equal(0, run.PatchField("A", "PostfixCalls"), "A gate");
        Equal(0, run.PatchField("C", "PostfixCalls"), "C gate");

        run.Reset();
        Equal((14, 4), run.Call(2), "all gates off preserves positive original return");
        Equal((-1, -3), run.Call(-5), "all gates off preserves negative original return");
        Equal(2, run.GameField("OriginalCalls"), "both original returns executed");
        foreach (var name in new[] { "A", "B", "C" })
            Equal(0, run.PatchField(name, "PostfixCalls"), "default-off postfix " + name);
    }

    static void DefaultResult()
    {
        using var fixture = new Fixture();
        var post = fixture.Plugin("Post", new Patch());
        var skip = fixture.Plugin("Skip", new Patch { Prefix = false, Postfix = false });
        foreach (var report in fixture.Run(post, skip)) Accepted(report);
        using var run = fixture.Load();
        run.Enable("Post", "Skip");
        Equal((1, 2), run.Call(2), "postfix starts from default result on skip");
        Equal(0, run.PatchField("Post", "ResultSeen"), "default __result");
        Equal(1, run.PatchField("Post", "PostfixCalls"), "postfix survives prefix-only patch");
    }

    static void State(bool skip)
    {
        using var fixture = new Fixture();
        var a = fixture.Plugin("A", new Patch
        {
            Prefix = true, State = 11, ArgumentDelta = 2, PostfixArgumentDelta = 1,
            Digit = 1, PrefixDigit = 3,
        });
        var b = fixture.Plugin("B", new Patch
        {
            Prefix = !skip, State = 22, ArgumentDelta = 3, PostfixArgumentDelta = 2,
            Result = skip ? 7 : null, Digit = 2, PrefixDigit = 4,
        });
        foreach (var report in fixture.Run(a, b)) Accepted(report);
        using var run = fixture.Load();
        run.Enable("A", "B");
        Equal(skip ? (712, 7) : (1812, 11), run.Call(1), "result and ref-argument composition");
        Equal(skip ? 412 : 43512, run.GameField("Trace"), "reverse prefixes, original, forward postfixes");
        Equal(skip ? 0 : 11, run.PatchField("A", "StateSeen"), "A has its own state");
        Equal(22, run.PatchField("B", "StateSeen"), "B has its own state");
        Equal(skip ? 0 : 1, run.PatchField("A", "PrefixCalls"), "remaining prefix skip policy unchanged");
        Equal(1, run.PatchField("A", "PostfixCalls"), "A postfix always runs");
        Equal(1, run.PatchField("B", "PostfixCalls"), "B postfix always runs");

        run.Reset();
        run.Enable("A");
        Equal((151, 6), run.Call(1), "disabled second prefix does not affect first state or original");
        Equal(11, run.PatchField("A", "StateSeen"), "enabled state pair");
        Equal(0, run.PatchField("B", "StateSeen"), "disabled state pair");
    }

    static void MultiplePostfixes()
    {
        using var fixture = new Fixture();
        var multi = fixture.Plugin("Multi", new Patch { Digit = 1 }, new Patch { Digit = 2 });
        var first = multi.MainModule.GetType("Fixture.Patch0");
        var second = multi.MainModule.GetType("Fixture.Patch1");
        var postfix = second.Methods.Single();
        second.Methods.Remove(postfix);
        postfix.Name = "OtherPostfix";
        first.Methods.Add(postfix);
        var attribute = Fixture.Attribute(multi, "HarmonyLib", "HarmonyPostfix", 0);
        postfix.CustomAttributes.Add(new CustomAttribute(attribute));
        var skip = fixture.Plugin("Skip", new Patch { Prefix = false, Postfix = false, Result = 4 });
        var reports = fixture.Run(multi, skip);
        Equal(PluginStatus.Partial, reports[0].Status, "existing state-pairing limitation still reported");
        Equal(2, reports[0].Patched, "both postfixes woven");
        Contains(reports[0], "state is paired by position");
        Accepted(reports[1]);
        using var run = fixture.Load();
        run.Enable("Multi", "Skip");
        Equal((412, 2), run.Call(2), "all same-class postfixes run on skip");
        Equal(1, run.PatchField("Multi", "PostfixCalls", 0), "first postfix");
        Equal(1, run.PatchField("Multi", "PostfixCalls", 1), "second postfix");
    }

    static void VoidTarget()
    {
        using var fixture = new Fixture();
        var a = fixture.Plugin("A", new Patch { Target = "Touch", VoidTarget = true });
        var b = fixture.Plugin("B", new Patch
        {
            Target = "Touch", VoidTarget = true, Prefix = false, State = 9, ArgumentDelta = 3, Digit = 2,
        });
        foreach (var report in fixture.Run(a, b)) Accepted(report);
        Structure(fixture, "Touch", resultLocals: 2);
        using var run = fixture.Load();
        run.Enable("A", "B");
        Equal(((int?)null, 5), run.Call(2, "Touch"), "void original skipped");
        Equal(0, run.GameField("OriginalCalls"), "void original not called");
        Equal(1, run.PatchField("A", "PostfixCalls"), "earlier void postfix");
        Equal(9, run.PatchField("B", "StateSeen"), "void state");
        run.Reset();
        Equal(((int?)null, 4), run.Call(2, "Touch"), "void original with gates off");
        run.Reset();
        run.Enable("A");
        Equal(((int?)null, -1), run.Call(-1, "Touch"), "void early return");
        Equal(1, run.PatchField("A", "PostfixCalls"), "void early return postfix");
    }

    static void Finally()
    {
        using var fixture = new Fixture();
        var a = fixture.Plugin("A", new Patch { Target = "WithFinally" });
        var b = fixture.Plugin("B", new Patch
        {
            Target = "WithFinally", Prefix = false, State = 12, Result = 4, Digit = 2,
        });
        foreach (var report in fixture.Run(a, b)) Accepted(report);
        Structure(fixture, "WithFinally", resultLocals: 4);
        using var run = fixture.Load();
        run.Enable("A");
        Equal((41, 4), run.Call(2, "WithFinally"), "postfix after finally");
        Equal(1, run.GameField("FinallyCalls"), "finally ran once");
        Equal(561, run.GameField("Trace"), "finally before postfix");
        run.Reset();
        run.Enable("A", "B");
        Equal((412, 2), run.Call(2, "WithFinally"), "skip reaches every postfix outside try");
        Equal(0, run.GameField("FinallyCalls"), "skip does not enter original finally");
        Equal(12, run.PatchField("B", "StateSeen"), "state outside exception regions");
        run.Reset();
        run.Enable("A");
        Throws<InvalidOperationException>(() => run.Call(-1, "WithFinally"), "original exception preserved");
        Equal(1, run.GameField("FinallyCalls"), "finally runs while unwinding");
        Equal(0, run.PatchField("A", "PostfixCalls"), "postfix is not a finalizer");
        Equal(56, run.GameField("Trace"), "exception path unchanged");
        run.Reset();
        Equal((4, 4), run.Call(2, "WithFinally"), "gates off preserves protected body");
    }

    static void ProtectedReturn()
    {
        using var fixture = new Fixture();
        var post = fixture.Plugin("Post", new Patch { Target = "ProtectedReturn" });
        var skip = fixture.Plugin("Skip", new Patch
        {
            Target = "ProtectedReturn", Prefix = false, Result = 4, Digit = 2,
        });
        foreach (var report in fixture.Run(post, skip)) Accepted(report);
        Structure(fixture, "ProtectedReturn", resultLocals: 3);
        using var run = fixture.Load();
        run.Enable("Post");
        Equal((71, 2), run.Call(2, "ProtectedReturn"), "leave from original return executes finally");
        Equal(561, run.GameField("Trace"), "open handler ends before postfix");
        run.Reset();
        run.Enable("Post", "Skip");
        Equal((412, 2), run.Call(2, "ProtectedReturn"), "false prefix lands outside open handler");
        Equal(0, run.GameField("FinallyCalls"), "handler not entered on skip");
        run.Reset();
        Equal((7, 2), run.Call(2, "ProtectedReturn"), "disabled gates preserve protected return");
        Equal(1, run.GameField("FinallyCalls"), "finally still runs with gates off");
    }

    static void RejectedPatch()
    {
        using var fixture = new Fixture();
        var bad = fixture.Plugin("Unsupported", new Patch { Prefix = false, Result = 9, Digit = 9 });
        bad.MainModule.GetType("Fixture.Patch0").Methods[0].Parameters[0].Name = "notAnArgument";
        var a = fixture.Plugin("A", new Patch());
        var b = fixture.Plugin("B", new Patch { Prefix = false, Result = 4, Digit = 2 });
        var reports = fixture.Run(bad, a, b);
        Equal(PluginStatus.Partial, reports[0].Status, "unsupported injection remains partial, not invalid DLL");
        Equal(0, reports[0].Patched, "unsupported pair not committed");
        Accepted(reports[1]);
        Accepted(reports[2]);
        using var run = fixture.Load();
        run.Enable("Unsupported", "A", "B");
        Equal((412, 2), run.Call(2), "rejected pair cannot poison shared target");
        Equal(0, run.PatchField("Unsupported", "PrefixCalls"), "unsupported prefix absent");
        Equal(0, run.PatchField("Unsupported", "PostfixCalls"), "unsupported postfix absent");
    }

    static void InvalidMember(bool field, bool signature)
    {
        using var fixture = new Fixture();
        var before = File.ReadAllBytes(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        var bad = fixture.Plugin("Invalid", new Patch { Prefix = false, Result = 9, Digit = 9 });
        fixture.MissingMember(bad, field, signature);
        var report = fixture.Run(bad).Single();
        Rejected(fixture, report);
        Contains(report, signature ? (field ? "Api.Value" : "Api.Present") : (field ? "Api.MissingField" : "Api.Missing"));
        Equal("tests.Invalid", report.Guid, "failed plugin still described");
        True(before.SequenceEqual(File.ReadAllBytes(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"))),
            "definite invalid DLL must leave target bytes untouched");
        using var run = fixture.Load();
        Equal((13, 3), run.Call(1), "original runs with no invalid plugin effects");
    }

    static void DependencyCascade()
    {
        using var fixture = new Fixture();
        var bad = fixture.Plugin("Invalid", new Patch { Prefix = false, Result = 9, Digit = 9 });
        fixture.MissingMember(bad, field: false);
        var middle = fixture.Plugin("Middle", new Patch { Digit = 8 });
        var top = fixture.Plugin("Top", new Patch { Digit = 7 });
        var good = fixture.Plugin("Good", new Patch());
        Fixture.DependsOn(middle, bad);
        Fixture.DependsOn(top, middle);
        Fixture.DependsOn(bad, top);
        var reports = fixture.Run(top, good, middle, bad).ToDictionary(r => r.Assembly);
        foreach (var name in new[] { "Invalid", "Middle", "Top" }) Rejected(fixture, reports[name]);
        Contains(reports["Middle"], "needs Invalid");
        Contains(reports["Top"], "needs Middle");
        Contains(reports["Top"], "rejected");
        Accepted(reports["Good"]);
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        True(!game.MainModule.AssemblyReferences.Any(r => r.Name is "Invalid" or "Middle" or "Top"),
            "rejected plugins have no woven calls or gates in the target");
        using var run = fixture.Load();
        run.Enable("Good");
        Equal((131, 3), run.Call(1), "unrelated valid plugin stays accepted");
        Equal(1, run.GameField("OriginalCalls"), "no rejected prefix effects");
    }

    static void MissingAssembly()
    {
        using var fixture = new Fixture();
        var bad = fixture.Plugin("MissingLibrary", new Patch());
        bad.MainModule.AssemblyReferences.Add(new AssemblyNameReference("NotInstalled", new Version(1, 0)));
        var dependent = fixture.Plugin("Dependent", new Patch());
        Fixture.DependsOn(dependent, bad);
        var before = File.ReadAllBytes(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        var reports = fixture.Run(dependent, bad);
        foreach (var report in reports) Rejected(fixture, report);
        Contains(reports[1], "needs NotInstalled");
        Contains(reports[0], "needs MissingLibrary");
        True(before.SequenceEqual(File.ReadAllBytes(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"))),
            "dependency preflight happens before any target change");
    }

    static void RejectedStringTarget()
    {
        using var fixture = new Fixture();
        var bad = fixture.Plugin("Invalid");
        fixture.MissingMember(bad, field: true);
        var removed = Fixture.Type(bad, "Removed", isStatic: false);
        removed.BaseType = bad.MainModule.ImportReference(fixture.Target);
        var method = Fixture.Method(removed, "Run", bad.MainModule.TypeSystem.Int32, isStatic: false);
        Fixture.Parameter(method, "value", new ByReferenceType(bad.MainModule.TypeSystem.Int32));
        method.Body.GetILProcessor().Emit(OpCodes.Ldc_I4_7);
        method.Body.GetILProcessor().Emit(OpCodes.Ret);
        var good = fixture.Plugin("StringTarget", new Patch());
        var attribute = good.MainModule.GetType("Fixture.Patch0").CustomAttributes.Single();
        attribute.ConstructorArguments[0] =
            new CustomAttributeArgument(good.MainModule.TypeSystem.String, "Fixture.Removed");
        var reports = fixture.Run(good, bad);
        Rejected(fixture, reports[1]);
        Equal(PluginStatus.Partial, reports[0].Status, "unavailable dynamic target remains a reported limitation");
        Equal(0, reports[0].Patched, "cannot patch a rejected DLL via a string");
        Contains(reports[0], "Fixture.Removed");
        True(File.Exists(Path.Combine(fixture.Staged, "StringTarget.dll")), "unrelated plugin code still staged");
    }

    static void GenericMembers()
    {
        using var fixture = new Fixture();
        var plugin = fixture.Plugin("Generic", new Patch());
        AddGenericCall(fixture, plugin, inherited: false);
        AddGenericCall(fixture, plugin, inherited: true);
        Accepted(fixture.Run(plugin).Single());
        using var resolver = new StagedResolver(fixture.Staged);
        using var input = AssemblyDefinition.ReadAssembly(fixture.InputPath(plugin),
            new ReaderParameters { AssemblyResolver = resolver });
        var inherited = input.MainModule.GetMemberReferences()
            .Where(r => r.DeclaringType?.Name == "Derived`2").ToList();
        True(inherited.Count > 0, "fixture includes an inherited generic method reference");
        True(inherited.Any(r => r.Resolve() is null),
            "fixture exercises a genuine Cecil generic-resolution uncertainty");
        using var run = fixture.Load();
        Equal(23, run.Invoke("Generic", "ReadGeneric"), "generic method and field execute");
        Equal(23, run.Invoke("Generic", "ReadInherited"), "unresolved generic references still execute");
        run.Enable("Generic");
        Equal((131, 3), run.Call(1), "generic plugin patches still woven");
    }

    static void AddGenericCall(Fixture fixture, AssemblyDefinition plugin, bool inherited)
    {
        var module = plugin.MainModule;
        var box = new GenericInstanceType(module.ImportReference(
            fixture.Game.MainModule.GetType(inherited ? "Fixture.Derived`2" : "Fixture.Box`1")));
        if (inherited) box.GenericArguments.Add(module.TypeSystem.String);
        box.GenericArguments.Add(module.TypeSystem.Int32);
        var parameter = box.ElementType.GenericParameters[inherited ? 1 : 0];
        var echo = new MethodReference("Echo", parameter, box);
        echo.Parameters.Add(new ParameterDefinition(parameter));
        var fieldOwner = new GenericInstanceType(module.ImportReference(fixture.Game.MainModule.GetType("Fixture.Box`1")));
        fieldOwner.GenericArguments.Add(module.TypeSystem.Int32);
        var field = new FieldReference("Value", fieldOwner.ElementType.GenericParameters[0], fieldOwner);
        var identity = new GenericInstanceMethod(module.ImportReference(fixture.Api.Methods.Single(m => m.Name == "Identity")));
        identity.GenericArguments.Add(module.TypeSystem.Int32);
        var method = Fixture.Method(module.GetType("Fixture.Plugin"),
            inherited ? "ReadInherited" : "ReadGeneric", module.TypeSystem.Int32);
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldc_I4, 23);
        il.Emit(OpCodes.Call, identity);
        il.Emit(OpCodes.Call, echo);
        il.Emit(OpCodes.Stsfld, field);
        il.Emit(OpCodes.Ldsfld, field);
        il.Emit(OpCodes.Ret);
    }

    static void HollowKnightMapAuthorityBuiltin()
    {
        using var fixture = new Fixture();
        PrepareHollowKnightRequiredFixture(fixture);
        Builtin.Apply(fixture.Staged);
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(fixture.Staged,"Assembly-CSharp.dll"));
        var player = game.MainModule.GetType("PlayerData");
        var setter = player.Methods.Single(m => m.Name == "SetBool");
        var setterCall = setter.Body.Instructions.SingleOrDefault(i => i.Operand is MethodReference m && m.Name == "BeforeAuthoritativeMapBoolSet");
        True(setterCall != null,"native SetBool calls typed map rebase hook");
        True(setter.Body.Instructions[0].OpCode == OpCodes.Call && setter.Body.Instructions[0].Operand is MethodReference getter && getter.Name == "get_instance",
            "native SetBool hook receives singleton rather than receiver");
        var map = player.Methods.Single(m => m.Name == "UpdateGameMap");
        True(map.Body.Instructions[1].Operand is MethodReference begin && begin.Name == "BeginAuthoritativeMapUpdate", "native map entry starts authority transaction");
        var handler = map.Body.ExceptionHandlers.Single(e => e.HandlerType == ExceptionHandlerType.Finally);
        True(handler.HandlerStart.Next.Operand is MethodReference end && end.Name == "EndAuthoritativeMapUpdate", "native map outer finally ends authority transaction");
        True(handler.HandlerStart.Next.Next.OpCode == OpCodes.Endfinally,"map end runs during unwind");
        var before = File.ReadAllBytes(Path.Combine(fixture.Staged,"Assembly-CSharp.dll"));
        Builtin.Apply(fixture.Staged);
        True(before.SequenceEqual(File.ReadAllBytes(Path.Combine(fixture.Staged,"Assembly-CSharp.dll"))), "complete map weave idempotent bytes");
    }

    // A dialogue box with an early return, reached by a branch, like the game's own.
    static void AddVoiceFixture(Fixture fixture, string changed = "")
    {
        var gamePath = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        var patchPath = Path.Combine(fixture.Staged, "HollowKnightPatches.dll");
        using var game = AssemblyDefinition.ReadAssembly(gamePath, new ReaderParameters { InMemory = true });
        using var patch = AssemblyDefinition.ReadAssembly(patchPath, new ReaderParameters { InMemory = true });
        var behaviour = new TypeDefinition("UnityEngine", "MonoBehaviour", TypeAttributes.Public, game.MainModule.TypeSystem.Object);
        game.MainModule.Types.Add(behaviour);
        var box = new TypeDefinition("", "DialogueBox", TypeAttributes.Public, behaviour);
        game.MainModule.Types.Add(box);
        Fixture.Field(box, "currentPage", game.MainModule.TypeSystem.Int32, isStatic: false);
        Fixture.Field(box, changed == "member" ? "conversation" : "currentConversation", game.MainModule.TypeSystem.String, isStatic: false);
        var show = Fixture.Method(box, "ShowPage", game.MainModule.TypeSystem.Void, isStatic: false);
        Fixture.Parameter(show, "pageNum", changed == "method" ? game.MainModule.TypeSystem.String : game.MainModule.TypeSystem.Int32);
        var il = show.Body.GetILProcessor();
        var last = il.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Brtrue_S, last);
        il.Emit(OpCodes.Ret);
        il.Append(last);
        Fixture.Method(box, "HideText", game.MainModule.TypeSystem.Void, isStatic: false).Body.GetILProcessor().Emit(OpCodes.Ret);
        game.Write(gamePath);
        var hooks = new TypeDefinition("DualSouls.Voices", "HollowKnightVoiceHooks",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, patch.MainModule.TypeSystem.Object);
        patch.MainModule.Types.Add(hooks);
        var shown = Fixture.Method(hooks, "AfterShowPage", patch.MainModule.TypeSystem.Void);
        Fixture.Parameter(shown, "box", patch.MainModule.ImportReference(behaviour));
        Fixture.Parameter(shown, "conversation", patch.MainModule.TypeSystem.String);
        Fixture.Parameter(shown, "shown", patch.MainModule.TypeSystem.Int32);
        Fixture.Parameter(shown, "page", patch.MainModule.TypeSystem.Int32);
        shown.Body.GetILProcessor().Emit(OpCodes.Ret);
        Fixture.Method(hooks, "BeforeHideText", patch.MainModule.TypeSystem.Void).Body.GetILProcessor().Emit(OpCodes.Ret);
        patch.Write(patchPath);
    }

    static void HollowKnightVoiceBuiltin()
    {
        using var fixture = new Fixture();
        PrepareHollowKnightRequiredFixture(fixture);
        AddVoiceFixture(fixture);
        Builtin.Apply(fixture.Staged);
        var path = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        using (var game = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true }))
        {
            var box = game.MainModule.GetType("DialogueBox");
            var show = box.Methods.Single(m => m.Name == "ShowPage").Body.Instructions;
            var exits = show.Where(i => i.OpCode == OpCodes.Ret).ToList();
            Equal(2, exits.Count, "both returns are kept");
            True(exits.All(i => i.Previous.Operand is MethodReference { Name: "AfterShowPage" }), "every return tells the voices");
            var target = (Instruction)show.Single(i => i.OpCode == OpCodes.Brtrue || i.OpCode == OpCodes.Brtrue_S).Operand;
            var handed = Enumerable.Range(0, 7).Aggregate(new List<Instruction> { target }, (list, _) => { list.Add(list[^1].Next); return list; });
            True(target.OpCode == OpCodes.Ldarg_0 && handed[6].Operand is MethodReference { Name: "AfterShowPage" },
                "a jump to a return runs the hook");
            True(handed[2].Operand is FieldReference { Name: "currentConversation" } &&
                handed[4].Operand is FieldReference { Name: "currentPage" }, "the hook gets the box's own values");
            True(box.Methods.Single(m => m.Name == "HideText").Body.Instructions[0].Operand is MethodReference { Name: "BeforeHideText" },
                "hiding the text stops the voice");
            True(game.MainModule.GetType("DualSoulsHollowKnightVoiceGate") != null, "voices report themselves available");
        }
        var before = File.ReadAllBytes(path);
        Builtin.Apply(fixture.Staged);
        True(before.SequenceEqual(File.ReadAllBytes(path)), "second run changes nothing");
    }

    static void HollowKnightVoiceMisfit(string changed)
    {
        using var fixture = new Fixture();
        PrepareHollowKnightRequiredFixture(fixture);
        AddVoiceFixture(fixture, changed);
        True(Builtin.Apply(fixture.Staged).Any(n => n.Contains("ported without voices", StringComparison.Ordinal)), "the misfit is reported");
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        True(game.MainModule.GetType("DualSoulsHollowKnightHookGate") != null, "the gameplay hooks are woven all the same");
        True(game.MainModule.GetType("DualSoulsHollowKnightVoiceGate") == null, "voices report themselves unavailable");
    }

    static void HollowKnightVoiceExtraHooksBuiltin()
    {
        using var fixture = new Fixture();
        PrepareHollowKnightRequiredFixture(fixture);
        AddVoiceFixture(fixture);
        var gamePath = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        var patchPath = Path.Combine(fixture.Staged, "HollowKnightPatches.dll");
        using (var game = AssemblyDefinition.ReadAssembly(gamePath, new ReaderParameters { InMemory = true }))
        {
            foreach (var name in new[] { "AudioPlayerOneShot", "AudioPlayerOneShotSingle", "AudioPlaySimple" })
            {
                var t = new TypeDefinition("HutongGames.PlayMaker.Actions", name, TypeAttributes.Public, game.MainModule.TypeSystem.Object);
                game.MainModule.Types.Add(t);
                Fixture.Method(t, "OnEnter", game.MainModule.TypeSystem.Void, isStatic: false).Body.GetILProcessor().Emit(OpCodes.Ret);
            }
            var lang = new TypeDefinition("Language", "Language", TypeAttributes.Public, game.MainModule.TypeSystem.Object);
            game.MainModule.Types.Add(lang);
            var get = Fixture.Method(lang, "Get", game.MainModule.TypeSystem.String);
            Fixture.Parameter(get, "key", game.MainModule.TypeSystem.String);
            Fixture.Parameter(get, "sheet", game.MainModule.TypeSystem.String);
            var il = get.Body.GetILProcessor();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ret);
            game.Write(gamePath);
        }
        using (var patch = AssemblyDefinition.ReadAssembly(patchPath, new ReaderParameters { InMemory = true }))
        {
            var hooks = patch.MainModule.GetType("DualSouls.Voices.HollowKnightVoiceHooks");
            var before = Fixture.Method(hooks, "BeforeAudioAction", patch.MainModule.TypeSystem.Boolean);
            Fixture.Parameter(before, "action", patch.MainModule.TypeSystem.Object);
            var bil = before.Body.GetILProcessor();
            bil.Emit(OpCodes.Ldc_I4_0);
            bil.Emit(OpCodes.Ret);
            var after = Fixture.Method(hooks, "AfterLanguageGet", patch.MainModule.TypeSystem.String);
            Fixture.Parameter(after, "value", patch.MainModule.TypeSystem.String);
            Fixture.Parameter(after, "key", patch.MainModule.TypeSystem.String);
            Fixture.Parameter(after, "sheet", patch.MainModule.TypeSystem.String);
            var ail = after.Body.GetILProcessor();
            ail.Emit(OpCodes.Ldarg_0);
            ail.Emit(OpCodes.Ret);
            patch.Write(patchPath);
        }
        Builtin.Apply(fixture.Staged);
        using (var game = AssemblyDefinition.ReadAssembly(gamePath, new ReaderParameters { InMemory = true }))
        {
            True(game.MainModule.GetType("DualSoulsHollowKnightVoiceAudioGate") != null, "audio gate woven");
            True(game.MainModule.GetType("DualSoulsHollowKnightVoiceLangGate") != null, "language gate woven");
            var get = game.MainModule.GetType("Language.Language").Methods.Single(m => m.Name == "Get").Body.Instructions;
            True(get.Last().Previous.Operand is MethodReference { Name: "AfterLanguageGet" }, "Language.Get calls hook");
            var onEnter = game.MainModule.GetType("HutongGames.PlayMaker.Actions.AudioPlaySimple").Methods.Single(m => m.Name == "OnEnter").Body.Instructions;
            True(onEnter[1].Operand is MethodReference { Name: "BeforeAudioAction" }, "audio action calls hook");
        }
        var beforeBytes = File.ReadAllBytes(gamePath);
        Builtin.Apply(fixture.Staged);
        True(beforeBytes.SequenceEqual(File.ReadAllBytes(gamePath)), "second run changes nothing for extra voice hooks");
    }

    static void AddSaveFixture(Fixture fixture, bool silksong, bool misfit = false)
    {
        var gamePath = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        var patchPath = Path.Combine(fixture.Staged, silksong ? "SilksongPatches.dll" : "HollowKnightPatches.dll");
        using var game = AssemblyDefinition.ReadAssembly(gamePath, new ReaderParameters { InMemory = true });
        using var patch = AssemblyDefinition.ReadAssembly(patchPath, new ReaderParameters { InMemory = true });
        var types = game.MainModule.TypeSystem;
        var callback = new GenericInstanceType(game.MainModule.ImportReference(typeof(Action<>)));
        callback.GenericArguments.Add(types.Boolean);
        var platform = new TypeDefinition("", "DesktopPlatform", TypeAttributes.Public, types.Object);
        game.MainModule.Types.Add(platform);
        var write = Fixture.Method(platform, "WriteSaveSlot", types.Void, isStatic: false);
        Fixture.Parameter(write, "slotIndex", types.Int32);
        Fixture.Parameter(write, "bytes", misfit ? types.String : new ArrayType(types.Byte));
        Fixture.Parameter(write, "callback", callback);
        write.Body.GetILProcessor().Emit(OpCodes.Ret);
        var clear = Fixture.Method(platform, "ClearSaveSlot", types.Void, isStatic: false);
        Fixture.Parameter(clear, "slotIndex", types.Int32);
        Fixture.Parameter(clear, "callback", callback);
        clear.Body.GetILProcessor().Emit(OpCodes.Ret);
        if (silksong) RestorePointFixture.Add(game.MainModule);
        game.Write(gamePath);

        types = patch.MainModule.TypeSystem;
        var marks = new TypeDefinition("DualSouls.Saves", "SaveMarks",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, types.Object);
        patch.MainModule.Types.Add(marks);
        var beforeWrite = Fixture.Method(marks, "BeforeWrite", types.Void);
        Fixture.Parameter(beforeWrite, "slot", types.Int32);
        Fixture.Parameter(beforeWrite, "bytes", new ArrayType(types.Byte));
        beforeWrite.Body.GetILProcessor().Emit(OpCodes.Ret);
        var beforeClear = Fixture.Method(marks, "BeforeClear", types.Void);
        Fixture.Parameter(beforeClear, "slot", types.Int32);
        beforeClear.Body.GetILProcessor().Emit(OpCodes.Ret);
        var writePoint = Fixture.Method(marks, "WriteRestorePoint", types.Void);
        Fixture.Parameter(writePoint, "path", types.String);
        Fixture.Parameter(writePoint, "bytes", new ArrayType(types.Byte));
        writePoint.Body.GetILProcessor().Emit(OpCodes.Ret);
        var beforeRestore = Fixture.Method(marks, "BeforeRestore", types.Void);
        Fixture.Parameter(beforeRestore, "slot", types.Int32);
        beforeRestore.Body.GetILProcessor().Emit(OpCodes.Ret);
        patch.Write(patchPath);
    }

    static void SaveMarksBuiltin(bool silksong)
    {
        using var fixture = new Fixture();
        if (silksong) PrepareSilksongGameplayFixture(fixture); else PrepareHollowKnightRequiredFixture(fixture);
        AddSaveFixture(fixture, silksong);
        Builtin.Apply(fixture.Staged);
        var path = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        using (var game = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true }))
        {
            var platform = game.MainModule.GetType("DesktopPlatform");
            var write = platform.Methods.Single(m => m.Name == "WriteSaveSlot").Body.Instructions;
            Equal(4, write.Count, "one call in front of the save");
            True(write[0].OpCode == OpCodes.Ldarg_1 || write[0].Operand is ParameterDefinition { Name: "slotIndex" }, "the slot is handed over");
            True(write[1].OpCode == OpCodes.Ldarg_2 || write[1].Operand is ParameterDefinition { Name: "bytes" }, "the content is handed over");
            True(write[2].Operand is MethodReference { Name: "BeforeWrite" }, "the marks see the save first");
            var clear = platform.Methods.Single(m => m.Name == "ClearSaveSlot").Body.Instructions;
            True(clear[1].Operand is MethodReference { Name: "BeforeClear" }, "the marks see a cleared slot");
            if (silksong)
            {
                string Written(string method) => game.MainModule.GetType("DesktopSaveRestoreHandler").NestedTypes[0].Methods.Single(m => m.Name == method)
                    .Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().Last().Name;
                Equal("WriteRestorePoint", Written("WritePoint"), "the marks write a restore point");
                Equal("WriteAllBytes", Written("WriteVersionCopy"), "an older copy has the content of a save they have seen");
                var back = game.MainModule.GetType("UnityEngine.UI.SaveSlotButton").Methods.Single(m => m.Name == "OverrideSaveData").Body.Instructions;
                Equal(4, back.Count, "one call in front of the way back");
                True(back[1].Operand is MethodReference { Name: "get_SaveSlotIndex" }, "the slot is handed over");
                True(back[2].Operand is MethodReference { Name: "BeforeRestore" }, "the marks see a restored slot");
            }
        }
        var before = File.ReadAllBytes(path);
        Builtin.Apply(fixture.Staged);
        True(before.SequenceEqual(File.ReadAllBytes(path)), "second run changes nothing");
    }

    static void SaveMarksMisfit()
    {
        using var fixture = new Fixture();
        PrepareHollowKnightRequiredFixture(fixture);
        AddSaveFixture(fixture, silksong: false, misfit: true);
        True(Builtin.Apply(fixture.Staged).Any(n => n.Contains("will ask about each save", StringComparison.Ordinal)), "the misfit is reported");
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        True(game.MainModule.GetType("DualSoulsHollowKnightHookGate") != null, "the gameplay hooks are woven all the same");
        True(game.MainModule.GetType("DualSoulsSaveMarksGate") == null, "nothing claims the marks are there");
    }

    static void HollowKnightUnreadableGame(bool corrupt)
    {
        using var fixture = new Fixture(); PrepareHollowKnightRequiredFixture(fixture);
        var path = Path.Combine(fixture.Staged,"Assembly-CSharp.dll");
        if (corrupt) File.WriteAllText(path,"invalid assembly"); else File.Move(path,path + ".missing");
        var before = Directory.GetFiles(fixture.Staged).ToDictionary(file => file,File.ReadAllBytes);
        Throws<InvalidOperationException>(() => Builtin.Apply(fixture.Staged),"required assembly unavailable");
        True(before.All(pair => pair.Value.SequenceEqual(File.ReadAllBytes(pair.Key))),"unreadable assembly writes no staged bytes");
        Equal(before.Count,Directory.GetFiles(fixture.Staged).Length,"no new staged output on failed preflight");
    }

    static void HollowKnightRequiredFailure(string defect)
    {
        using var fixture = new Fixture();
        PrepareHollowKnightRequiredFixture(fixture);
        var gamePath = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        var patchPath = Path.Combine(fixture.Staged, "HollowKnightPatches.dll");
        using (var game = AssemblyDefinition.ReadAssembly(gamePath, new ReaderParameters { InMemory = true }))
        using (var patch = AssemblyDefinition.ReadAssembly(patchPath, new ReaderParameters { InMemory = true }))
        {
            var hooks = patch.MainModule.GetType("DualSouls.Mods.HollowKnight.HollowKnightGameplayHooks");
            if (defect == "missing")
                game.MainModule.GetType("HeroController").Methods.Remove(
                    game.MainModule.GetType("HeroController").Methods.Single(m => m.Name == "AddGeoQuietly"));
            else if (defect == "signature")
                hooks.Methods.Single(m => m.Name == "BeforeTakeDamage").Parameters[0].ParameterType = patch.MainModule.TypeSystem.Int32;
            else
            {
                var target = game.MainModule.GetType("HeroController").Methods.Single(m => m.Name == "AddGeo");
                var hook = hooks.Methods.Single(m => m.Name == "BeforeAddGeo");
                var il = target.Body.GetILProcessor(); var first = target.Body.Instructions[0];
                var reference = game.MainModule.ImportReference(hook);
                if (defect == "malformed") reference.ReturnType = game.MainModule.TypeSystem.Int32;
                il.InsertBefore(first, il.Create(OpCodes.Ldarga, target.Parameters[0]));
                il.InsertBefore(first, il.Create(OpCodes.Call, reference));
            }
            game.Write(gamePath); patch.Write(patchPath);
        }
        var beforeGame = File.ReadAllBytes(gamePath); var beforePatch = File.ReadAllBytes(patchPath);
        Throws<InvalidOperationException>(() => Builtin.Apply(fixture.Staged), "mandatory HK " + defect + " rejected");
        True(beforeGame.SequenceEqual(File.ReadAllBytes(gamePath)), "game unchanged after " + defect);
        True(beforePatch.SequenceEqual(File.ReadAllBytes(patchPath)), "patch unchanged after " + defect);
    }

    static void HollowKnightMalformedComplete(string defect)
    {
        using var fixture = new Fixture(); PrepareHollowKnightRequiredFixture(fixture);
        Builtin.Apply(fixture.Staged);
        var path = Path.Combine(fixture.Staged,"Assembly-CSharp.dll");
        using (var game = AssemblyDefinition.ReadAssembly(path,new ReaderParameters { InMemory = true }))
        {
            var geo = game.MainModule.GetType("HeroController").Methods.Single(m => m.Name == "AddGeo");
            if (defect == "argument") geo.Body.Instructions[0].OpCode = OpCodes.Ldarg;
            else if (defect == "signature") ((MethodReference)geo.Body.Instructions[1].Operand).ReturnType = game.MainModule.TypeSystem.Int32;
            else if (defect == "duplicate") geo.Body.GetILProcessor().InsertBefore(geo.Body.Instructions[2],Instruction.Create(OpCodes.Call,(MethodReference)geo.Body.Instructions[1].Operand));
            else if (defect == "finally") game.MainModule.GetType("PlayerData").Methods.Single(m => m.Name == "UpdateGameMap").Body.ExceptionHandlers.Clear();
            else {
                var gate = game.MainModule.GetType("DualSoulsHollowKnightHookGate");
                True(gate != null,"complete weave capability gate exists before corruption");
                game.MainModule.Types.Remove(gate);
            }
            game.Write(path);
        }
        var before = File.ReadAllBytes(path);
        Throws<InvalidOperationException>(() => Builtin.Apply(fixture.Staged),"malformed complete weave " + defect);
        True(before.SequenceEqual(File.ReadAllBytes(path)),"malformed complete weave preserves bytes " + defect);
    }

    static void PrepareHollowKnightRequiredFixture(Fixture fixture)
    {
        var game = fixture.Game.MainModule;
        TypeDefinition Type(string ns, string name) {
            var t = game.GetType(ns.Length == 0 ? name : ns + "." + name);
            if (t != null) return t;
            t = new TypeDefinition(ns, name, TypeAttributes.Public, game.TypeSystem.Object); game.Types.Add(t); return t;
        }
        var player = Type("", "PlayerData"); var hero = Type("", "HeroController");
        var gameManager = Type("", "GameManager");
        var health = Type("", "HealthManager"); var hit = Type("", "HitInstance");
        var unityObject = Type("UnityEngine", "GameObject"); var side = Type("GlobalEnums", "CollisionSide");
        MethodDefinition Target(TypeDefinition t, string name, TypeReference returns, params TypeReference[] ps) {
            var method = t.Methods.SingleOrDefault(m => m.Name == name);
            if (method != null) return method;
            method = Fixture.Method(t, name, returns, isStatic: false);
            for (int i = 0; i < ps.Length; i++) Fixture.Parameter(method, "arg" + i, ps[i]);
            var il = method.Body.GetILProcessor();
            if (returns.MetadataType == MetadataType.Boolean) il.Emit(OpCodes.Ldc_I4_0);
            else if (returns.MetadataType != MetadataType.Void) il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ret); return method;
        }
        Target(health, "Hit", game.TypeSystem.Void, hit);
        Target(hero, "TakeDamage", game.TypeSystem.Void, unityObject, side, game.TypeSystem.Int32, game.TypeSystem.Int32);
        Target(hero, "AddGeo", game.TypeSystem.Void, game.TypeSystem.Int32);
        Target(hero, "AddGeoQuietly", game.TypeSystem.Void, game.TypeSystem.Int32);
        Target(hero, "Die", game.ImportReference(typeof(System.Collections.IEnumerator)));
        Target(player, "SetInt", game.TypeSystem.Void, game.TypeSystem.String, game.TypeSystem.Int32);
        Target(player, "SetBool", game.TypeSystem.Void, game.TypeSystem.String, game.TypeSystem.Boolean);
        Target(player, "UpdateGameMap", game.TypeSystem.Boolean);
        Target(gameManager, "SaveGame", game.TypeSystem.Void, game.TypeSystem.Int32, game.ImportReference(typeof(Action<bool>)));
        var sceneData = Type("", "SceneData"); var saveData = Type("", "SaveGameData");
        if (!saveData.Methods.Any(m => m.Name == ".ctor"))
        {
            var ctor = Fixture.Method(saveData, ".ctor", game.TypeSystem.Void, isStatic: false);
            ctor.IsSpecialName = ctor.IsRuntimeSpecialName = true;
            Fixture.Parameter(ctor, "playerData", player); Fixture.Parameter(ctor, "sceneData", sceneData);
            var ctorIl = ctor.Body.GetILProcessor();
            ctorIl.Emit(OpCodes.Ldarg_0);
            ctorIl.Emit(OpCodes.Call, game.ImportReference(typeof(object).GetConstructor(System.Type.EmptyTypes)!));
            ctorIl.Emit(OpCodes.Ret);
        }
        var getter = Fixture.Method(player, "get_instance", player); getter.Body.GetILProcessor().Emit(OpCodes.Ldnull); getter.Body.GetILProcessor().Emit(OpCodes.Ret);
        fixture.Game.Write(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        var patchPath = Path.Combine(fixture.Staged, "HollowKnightPatches.dll");
        using var patches = File.Exists(patchPath) ? AssemblyDefinition.ReadAssembly(patchPath, new ReaderParameters { InMemory = true }) : Fixture.NewAssembly("HollowKnightPatches");
        TypeDefinition PatchType(string name) {
            var t = patches.MainModule.GetType("DualSouls.Mods.HollowKnight." + name);
            if (t != null) return t;
            t = new TypeDefinition("DualSouls.Mods.HollowKnight", name, TypeAttributes.Public|TypeAttributes.Abstract|TypeAttributes.Sealed, patches.MainModule.TypeSystem.Object);
            patches.MainModule.Types.Add(t); return t;
        }
        void Hook(TypeDefinition t, string name, params TypeReference[] parameters) {
            if (t.Methods.Any(m=>m.Name==name)) return;
            var m = Fixture.Method(t,name,patches.MainModule.TypeSystem.Void);
            for(int i=0;i<parameters.Length;i++) Fixture.Parameter(m,"arg"+i,patches.MainModule.ImportReference(parameters[i]));
            m.Body.GetILProcessor().Emit(OpCodes.Ret);
        }
        var hooks = PatchType("HollowKnightGameplayHooks");
        Hook(hooks,"BeforeTakeDamage",new ByReferenceType(game.TypeSystem.Int32),game.TypeSystem.Int32);
        Hook(hooks,"BeforeAddGeo",new ByReferenceType(game.TypeSystem.Int32));
        Hook(hooks,"BeforeJournalSetInt",player,game.TypeSystem.String,new ByReferenceType(game.TypeSystem.Int32));
        Hook(hooks,"BeforeDeath");
        Hook(hooks,"BeforeAuthoritativeMapBoolSet",player,game.TypeSystem.String,game.TypeSystem.Boolean);
        Hook(hooks,"BeginAuthoritativeMapUpdate",player); Hook(hooks,"EndAuthoritativeMapUpdate",player);
        Hook(hooks,"BeforeSaveGameData",new ByReferenceType(player));
        Hook(PatchType("HollowKnightOneHitDamagePatch"),"BeforeHit",health,new ByReferenceType(hit));
        patches.Write(patchPath);
    }

    static void HollowKnightOneHitBuiltin()
    {
        using var fixture = new Fixture();
        var gameModule = fixture.Game.MainModule;
        var hitType = new TypeDefinition("", "HitInstance",
            TypeAttributes.Public | TypeAttributes.SequentialLayout |
            TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            gameModule.ImportReference(typeof(ValueType)));
        gameModule.Types.Add(hitType);
        Fixture.Field(hitType, "DamageDealt", gameModule.TypeSystem.Int32, isStatic: false);
        var healthType = new TypeDefinition("", "HealthManager",
            TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.BeforeFieldInit,
            gameModule.TypeSystem.Object);
        gameModule.Types.Add(healthType);
        Fixture.Field(healthType, "hp", gameModule.TypeSystem.Int32, isStatic: false);
        Fixture.Field(healthType, "isDead", gameModule.TypeSystem.Boolean, isStatic: false);
        var hit = Fixture.Method(healthType, "Hit", gameModule.TypeSystem.Void, isStatic: false);
        Fixture.Parameter(hit, "hitInstance", hitType);
        hit.Body.GetILProcessor().Emit(OpCodes.Ret);
        var aspectType = new TypeDefinition("", "ForceCameraAspect", TypeAttributes.Public,
            gameModule.TypeSystem.Object);
        gameModule.Types.Add(aspectType);
        var aspect = Fixture.Method(aspectType, "AutoScaleViewportShared",
            gameModule.TypeSystem.Single);
        var aspectIl = aspect.Body.GetILProcessor();
        aspectIl.Emit(OpCodes.Ldc_R4, 1.6f);
        aspectIl.Emit(OpCodes.Ldc_R4, 2.3916667f);
        aspectIl.Emit(OpCodes.Add);
        aspectIl.Emit(OpCodes.Ret);
        fixture.Game.Write(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));

        using var patches = Fixture.NewAssembly("HollowKnightPatches");
        var patchType = new TypeDefinition(
            "DualSouls.Mods.HollowKnight", "HollowKnightOneHitDamagePatch",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed |
            TypeAttributes.Class | TypeAttributes.BeforeFieldInit,
            patches.MainModule.TypeSystem.Object);
        patches.MainModule.Types.Add(patchType);
        var beforeHit = Fixture.Method(
            patchType, "BeforeHit", patches.MainModule.TypeSystem.Void);
        Fixture.Parameter(beforeHit, "target", patches.MainModule.ImportReference(healthType));
        Fixture.Parameter(beforeHit, "hitInstance",
            new ByReferenceType(patches.MainModule.ImportReference(hitType)));
        beforeHit.Body.GetILProcessor().Emit(OpCodes.Ret);
        patches.Write(Path.Combine(fixture.Staged, "HollowKnightPatches.dll"));
        PrepareHollowKnightRequiredFixture(fixture);

        True(Builtin.Apply(fixture.Staged).Any(n => n.Contains("one-hit", StringComparison.Ordinal)),
            "Hollow Knight one-hit builtin reports its result");
        using var rewritten = AssemblyDefinition.ReadAssembly(
            Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        True(rewritten.MainModule.GetType(Builtin.GateType) is not null,
            "Hollow Knight asks the aspect gate too");
        var rewrittenHit = rewritten.MainModule.GetType("HealthManager").Methods
            .Single(m => m.Name == "Hit");
        var instructions = rewrittenHit.Body.Instructions;
        Equal(Code.Ldarg_0, instructions[0].OpCode.Code, "one-hit prefix loads HealthManager");
        True(instructions[1].OpCode.Code is Code.Ldarga or Code.Ldarga_S,
            "one-hit prefix loads HitInstance by reference");
        var call = instructions[2].Operand as MethodReference;
        Equal("DualSouls.Mods.HollowKnight.HollowKnightOneHitDamagePatch",
            call?.DeclaringType.FullName, "one-hit prefix owner");
        Equal("BeforeHit", call?.Name, "one-hit prefix method");

        True(Builtin.Apply(fixture.Staged).Any(n => n.Contains("already woven", StringComparison.Ordinal)),
            "Hollow Knight one-hit builtin is idempotent");
    }

    static void HollowKnightGameplayBuiltins()
    {
        using var fixture = new Fixture();
        var game = fixture.Game.MainModule;
        var player = new TypeDefinition("", "PlayerData", TypeAttributes.Public, game.TypeSystem.Object);
        game.Types.Add(player);
        var setInt = Fixture.Method(player, "SetInt", game.TypeSystem.Void, isStatic: false);
        Fixture.Parameter(setInt, "name", game.TypeSystem.String);
        Fixture.Parameter(setInt, "value", game.TypeSystem.Int32);
        setInt.Body.GetILProcessor().Emit(OpCodes.Ret);

        var hero = new TypeDefinition("", "HeroController", TypeAttributes.Public, game.TypeSystem.Object);
        game.Types.Add(hero);
        var takeDamage = Fixture.Method(hero, "TakeDamage", game.TypeSystem.Void, isStatic: false);
        var gameObject = new TypeDefinition("UnityEngine", "GameObject", TypeAttributes.Public, game.TypeSystem.Object);
        var collisionSide = new TypeDefinition("GlobalEnums", "CollisionSide", TypeAttributes.Public, game.TypeSystem.Object);
        game.Types.Add(gameObject); game.Types.Add(collisionSide);
        Fixture.Parameter(takeDamage, "source", gameObject);
        Fixture.Parameter(takeDamage, "side", collisionSide);
        Fixture.Parameter(takeDamage, "damageAmount", game.TypeSystem.Int32);
        Fixture.Parameter(takeDamage, "hazardType", game.TypeSystem.Int32);
        takeDamage.Body.GetILProcessor().Emit(OpCodes.Ret);
        foreach (string name in new[] { "AddGeo", "AddGeoQuietly" })
        {
            var method = Fixture.Method(hero, name, game.TypeSystem.Void, isStatic: false);
            Fixture.Parameter(method, "amount", game.TypeSystem.Int32);
            method.Body.GetILProcessor().Emit(OpCodes.Ret);
        }
        var die = Fixture.Method(hero, "Die", game.ImportReference(typeof(System.Collections.IEnumerator)), isStatic: false);
        die.Body.GetILProcessor().Emit(OpCodes.Ldnull);
        die.Body.GetILProcessor().Emit(OpCodes.Ret);
        fixture.Game.Write(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));

        using var patches = Fixture.NewAssembly("HollowKnightPatches");
        var hooks = new TypeDefinition("DualSouls.Mods.HollowKnight", "HollowKnightGameplayHooks",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed,
            patches.MainModule.TypeSystem.Object);
        patches.MainModule.Types.Add(hooks);
        AddHook("BeforeTakeDamage", ("damageAmount", new ByReferenceType(patches.MainModule.TypeSystem.Int32)), ("hazardType", patches.MainModule.TypeSystem.Int32));
        AddHook("BeforeAddGeo", ("amount", new ByReferenceType(patches.MainModule.TypeSystem.Int32)));
        AddHook("BeforeJournalSetInt",
            ("playerData", patches.MainModule.ImportReference(player)),
            ("fieldName", patches.MainModule.TypeSystem.String),
            ("value", new ByReferenceType(patches.MainModule.TypeSystem.Int32)));
        AddHook("BeforeDeath");
        patches.Write(Path.Combine(fixture.Staged, "HollowKnightPatches.dll"));
        PrepareHollowKnightRequiredFixture(fixture);

        var notes = Builtin.Apply(fixture.Staged);
        True(notes.Any(n => n.Contains("gameplay hooks", StringComparison.Ordinal)), "gameplay hooks report their result");
        using var rewritten = AssemblyDefinition.ReadAssembly(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        AssertCall("HeroController", "TakeDamage", "BeforeTakeDamage");
        AssertCall("HeroController", "AddGeo", "BeforeAddGeo");
        AssertCall("HeroController", "AddGeoQuietly", "BeforeAddGeo");
        AssertCall("PlayerData", "SetInt", "BeforeJournalSetInt");
        AssertCall("HeroController", "Die", "BeforeDeath");
        AssertCall("SaveGameData", ".ctor", "BeforeSaveGameData");

        void AddHook(string name, params (string Name, TypeReference Type)[] parameters)
        {
            var method = Fixture.Method(hooks, name, patches.MainModule.TypeSystem.Void);
            foreach (var parameter in parameters) Fixture.Parameter(method, parameter.Name, parameter.Type);
            method.Body.GetILProcessor().Emit(OpCodes.Ret);
        }
        void AssertCall(string typeName, string methodName, string hookName)
        {
            MethodDefinition method = rewritten.MainModule.GetType(typeName).Methods.Single(m => m.Name == methodName);
            True(method.Body.Instructions.Any(i => i.OpCode == OpCodes.Call &&
                i.Operand is MethodReference called && called.DeclaringType.FullName ==
                "DualSouls.Mods.HollowKnight.HollowKnightGameplayHooks" && called.Name == hookName),
                typeName + "." + methodName + " calls " + hookName);
        }
    }

    static void SilksongGameplayBuiltins(bool current)
    {
        using var fixture = new Fixture();
        PrepareSilksongGameplayFixture(fixture, current);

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

    static void SilksongPartialGameplayWeaveFailsClosed()
    {
        using var fixture = new Fixture();
        PrepareSilksongGameplayFixture(fixture);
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

    static void SilksongMissingGameplaySignatureFailsClosed()
    {
        using var fixture = new Fixture();
        PrepareSilksongGameplayFixture(fixture);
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

    static (int Code, string LastLine) RunBuiltin(string staged)
    {
        var stderr = Console.Error;
        var said = new StringWriter();
        Console.SetError(said);
        try
        {
            int code = (int)typeof(Builtin).Assembly.GetType("ModWeaver.Program")!
                .GetMethod("RunBuiltin", Reflection.BindingFlags.Static | Reflection.BindingFlags.NonPublic)!
                .Invoke(null, new object[] { new[] { "builtin", "--assemblies", staged } })!;
            return (code, said.ToString().TrimEnd().Split('\n')[^1].TrimEnd('\r'));
        }
        finally { Console.SetError(stderr); }
    }

    // Trouble with the files must not send the player looking for an update.
    static void BuiltinUnwritableGame()
    {
        using var fixture = new Fixture();
        PrepareSilksongGameplayFixture(fixture);
        var path = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var (code, line) = RunBuiltin(fixture.Staged);
            Equal(1, code, "a game that cannot be written ends with exit 1");
            True(line.StartsWith("mod-weaver failed: Mandatory gameplay hooks could not be written: ", StringComparison.Ordinal),
                "it is reported as trouble with the files: " + line);
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); }
    }

    static void BuiltinNamesItsFailure()
    {
        using var fixture = new Fixture();
        PrepareSilksongGameplayFixture(fixture);
        string path = Path.Combine(fixture.Staged, "Assembly-CSharp.dll");
        using (var game = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { InMemory = true }))
        {
            var hero = game.MainModule.GetType("HeroController");
            hero.Methods.Remove(hero.Methods.Single(method => method.Name == "TakeDamage"));
            game.Write(path);
        }
        var (code, line) = RunBuiltin(fixture.Staged);
        Equal(1, code, "a gameplay weave that does not fit ends with exit 1");
        Equal("mod-weaver misfit: Silksong gameplay target signature is missing or ambiguous: HeroController.TakeDamage",
            line, "the last line names the target");
    }

    static void PrepareSilksongGameplayFixture(Fixture fixture, bool current = false)
    {
        var game = fixture.Game.MainModule;
        TypeDefinition Class(string name, string ns = "")
        {
            var type = new TypeDefinition(ns, name, TypeAttributes.Public, game.TypeSystem.Object);
            game.Types.Add(type);
            return type;
        }
        TypeDefinition Enum(string name, string ns = "")
        {
            var type = new TypeDefinition(ns, name,
                TypeAttributes.Public | TypeAttributes.Sealed, game.ImportReference(typeof(Enum)));
            game.Types.Add(type);
            return type;
        }
        MethodDefinition Method(TypeDefinition type, string name, TypeReference returns, bool isStatic,
            params (string Name, TypeReference Type)[] parameters)
        {
            var method = Fixture.Method(type, name, returns, isStatic);
            foreach (var parameter in parameters) Fixture.Parameter(method, parameter.Name, parameter.Type);
            return method;
        }
        void Ret(MethodDefinition method)
        {
            var il = method.Body.GetILProcessor();
            if (method.ReturnType.MetadataType == MetadataType.Boolean ||
                method.ReturnType.MetadataType == MetadataType.ValueType) il.Emit(OpCodes.Ldc_I4_0);
            else if (method.ReturnType.MetadataType == MetadataType.Single) il.Emit(OpCodes.Ldc_R4, 1f);
            else if (method.ReturnType.MetadataType != MetadataType.Void) il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ret);
        }

        var gameObject = Class("GameObject", "UnityEngine");
        var collision = Enum("CollisionSide", "GlobalEnums");
        var hazard = Enum("HazardType", "GlobalEnums");
        var properties = Enum("DamagePropertyFlags", "GlobalEnums");
        var currencyType = Enum("CurrencyType");
        var hitResponder = Class("IHitResponder");
        var hitResponse = new TypeDefinition("", "HitResponse",
            TypeAttributes.NestedPublic | TypeAttributes.Sealed, game.ImportReference(typeof(Enum)));
        hitResponder.NestedTypes.Add(hitResponse);
        var hitInstance = new TypeDefinition("", "HitInstance",
            TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed,
            game.ImportReference(typeof(ValueType)));
        game.Types.Add(hitInstance);
        var player = Class("PlayerData");
        var playerSilk = Fixture.Field(player, "silk", game.TypeSystem.Int32, isStatic: false);
        var playerSilkParts = Fixture.Field(player, "silkParts", game.TypeSystem.Int32, isStatic: false);
        var playerCtor = Method(player, ".ctor", game.TypeSystem.Void, false);
        playerCtor.IsSpecialName = playerCtor.IsRuntimeSpecialName = true;
        var playerCtorIl = playerCtor.Body.GetILProcessor();
        playerCtorIl.Emit(OpCodes.Ldarg_0);
        playerCtorIl.Emit(OpCodes.Call, game.ImportReference(typeof(object).GetConstructor(System.Type.EmptyTypes)!));
        playerCtorIl.Emit(OpCodes.Ret);
        Ret(Method(player, "SetBool", game.TypeSystem.Void, false,
            ("boolName", game.TypeSystem.String), ("value", game.TypeSystem.Boolean)));
        var addSilk = Method(player, "AddSilk", game.TypeSystem.Boolean, false,
            ("amount", game.TypeSystem.Int32));
        var addSilkIl = addSilk.Body.GetILProcessor();
        var silkAdded = addSilkIl.Create(OpCodes.Ldc_I4_1);
        addSilkIl.Emit(OpCodes.Ldarg_0);
        addSilkIl.Emit(OpCodes.Dup);
        addSilkIl.Emit(OpCodes.Ldfld, playerSilk);
        addSilkIl.Emit(OpCodes.Ldarg_1);
        addSilkIl.Emit(OpCodes.Add);
        addSilkIl.Emit(OpCodes.Stfld, playerSilk);
        addSilkIl.Emit(OpCodes.Ldarg_1);
        addSilkIl.Emit(OpCodes.Ldc_I4_0);
        addSilkIl.Emit(OpCodes.Bge, silkAdded);
        addSilkIl.Emit(OpCodes.Newobj, game.ImportReference(
            typeof(InvalidOperationException).GetConstructor(System.Type.EmptyTypes)!));
        addSilkIl.Emit(OpCodes.Throw);
        addSilkIl.Append(silkAdded);
        addSilkIl.Emit(OpCodes.Ret);
        var gameMap = Class("GameMap");
        var updateMap = Method(gameMap, "UpdateGameMap", game.TypeSystem.Boolean, false);
        var mapIl = updateMap.Body.GetILProcessor();
        var mapped = mapIl.Create(OpCodes.Ldc_I4_1);
        mapIl.Emit(OpCodes.Ldc_I4_0);
        mapIl.Emit(OpCodes.Brtrue, mapped);
        mapIl.Emit(OpCodes.Ldc_I4_0);
        mapIl.Emit(OpCodes.Ret);
        mapIl.Append(mapped);
        mapIl.Emit(OpCodes.Ret);
        var toolCrestsData = Class("ToolCrestsData");
        var slotData = new TypeDefinition("", "SlotData",
            TypeAttributes.NestedPublic | TypeAttributes.SequentialLayout | TypeAttributes.Sealed,
            game.ImportReference(typeof(ValueType)));
        toolCrestsData.NestedTypes.Add(slotData);
        var crestSlot = Class("InventoryToolCrestSlot");
        Ret(Method(crestSlot, "set_SaveData", game.TypeSystem.Void, false,
            ("value", slotData)));
        var deliveryItem = Class("DeliveryQuestItem");
        Ret(Method(deliveryItem, "TakeHit", game.TypeSystem.Void, true, ("hits", game.TypeSystem.Int32)));
        Ret(Method(deliveryItem, "BreakAll", game.TypeSystem.Void, true));
        Ret(Method(deliveryItem, "BreakAllNoEffects", game.TypeSystem.Void, true));
        var sceneData = Class("SceneData");
        var saveGameData = Class("SaveGameData");
        var saveCtor = Method(saveGameData, ".ctor", game.TypeSystem.Void, false,
            ("playerData", player), ("sceneData", sceneData));
        saveCtor.IsSpecialName = saveCtor.IsRuntimeSpecialName = true;
        var saveCtorIl = saveCtor.Body.GetILProcessor();
        saveCtorIl.Emit(OpCodes.Ldarg_0);
        saveCtorIl.Emit(OpCodes.Call, game.ImportReference(typeof(object).GetConstructor(System.Type.EmptyTypes)!));
        saveCtorIl.Emit(OpCodes.Ret);
        var stateAction = Class("FsmStateAction", "HutongGames.PlayMaker");
        var finish = Method(stateAction, "Finish", game.TypeSystem.Void, false);
        Ret(finish);
        var constantsValue = Class("GetConstantsValue");
        constantsValue.BaseType = stateAction;
        var constantsEnter = Method(constantsValue, "OnEnter", game.TypeSystem.Void, false);
        var constantsIl = constantsEnter.Body.GetILProcessor();
        constantsIl.Emit(OpCodes.Ldarg_0);
        constantsIl.Emit(OpCodes.Call, finish);
        constantsIl.Emit(OpCodes.Ret);
        var fleaScore = Fixture.Field(player, "fleaScore", game.TypeSystem.Int32, isStatic: false);
        foreach (var (getter, stock) in new[] {
            ("get_FleaGamesIsJugglingChampion", 30), ("get_FleaGamesIsJugglingSethChampion", 55),
            ("get_FleaGamesIsBouncingChampion", 42), ("get_FleaGamesIsBouncingSethChampion", 68),
            ("get_FleaGamesIsDodgingChampion", 65), ("get_FleaGamesIsDodgingSethChampion", 90) })
        {
            var champion = Method(player, getter, game.TypeSystem.Boolean, false);
            var championIl = champion.Body.GetILProcessor();
            championIl.Emit(OpCodes.Ldarg_0);
            championIl.Emit(OpCodes.Ldfld, fleaScore);
            championIl.Emit(OpCodes.Ldc_I4_S, (sbyte)stock);
            championIl.Emit(OpCodes.Cgt);
            championIl.Emit(OpCodes.Ret);
        }
        var health = Class("HealthManager");
        Ret(Method(health, "Hit", hitResponse, false, ("hit", hitInstance)));
        var hero = Class("HeroController");
        var heroPlayerData = Fixture.Field(hero, "playerData", player, isStatic: false);
        var heroCtor = Method(hero, ".ctor", game.TypeSystem.Void, false,
            ("player", player));
        heroCtor.IsSpecialName = heroCtor.IsRuntimeSpecialName = true;
        var heroCtorIl = heroCtor.Body.GetILProcessor();
        heroCtorIl.Emit(OpCodes.Ldarg_0);
        heroCtorIl.Emit(OpCodes.Call, game.ImportReference(typeof(object).GetConstructor(System.Type.EmptyTypes)!));
        heroCtorIl.Emit(OpCodes.Ldarg_0);
        heroCtorIl.Emit(OpCodes.Ldarg_1);
        heroCtorIl.Emit(OpCodes.Stfld, heroPlayerData);
        heroCtorIl.Emit(OpCodes.Ret);
        // "current" is the shape of 1.1.33502; the default is 1.0.29980.
        var deathTypes = new TypeDefinition("", "DeathTypes",
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed, game.ImportReference(typeof(Enum)));
        if (current) hero.NestedTypes.Add(deathTypes);
        var takeDamage = Method(hero, "TakeDamage", game.TypeSystem.Void, false,
            ("source", gameObject), ("side", collision), ("amount", game.TypeSystem.Int32),
            ("hazard", hazard), ("properties", properties));
        if (current) Fixture.Parameter(takeDamage, "playWoundAudio", game.TypeSystem.Boolean);
        Ret(takeDamage);
        Ret(Method(hero, "Die", game.ImportReference(typeof(System.Collections.IEnumerator)), false,
            ("nonLethal", game.TypeSystem.Boolean),
            current ? ("deathTypes", deathTypes) : ("frostDeath", game.TypeSystem.Boolean)));
        var addSilkParts = Method(hero, "AddSilkParts", game.TypeSystem.Void, false,
            ("amount", game.TypeSystem.Int32));
        var partsIl = addSilkParts.Body.GetILProcessor();
        var mutateParts = partsIl.Create(OpCodes.Ldarg_0);
        var grantParts = partsIl.Create(OpCodes.Ldarg_0);
        partsIl.Emit(OpCodes.Ldarg_1);
        partsIl.Emit(OpCodes.Brtrue, mutateParts);
        partsIl.Emit(OpCodes.Ret);
        partsIl.Append(mutateParts);
        partsIl.Emit(OpCodes.Ldfld, heroPlayerData);
        partsIl.Emit(OpCodes.Dup);
        partsIl.Emit(OpCodes.Ldfld, playerSilkParts);
        partsIl.Emit(OpCodes.Ldarg_1);
        partsIl.Emit(OpCodes.Add);
        partsIl.Emit(OpCodes.Stfld, playerSilkParts);
        partsIl.Emit(OpCodes.Ldarg_1);
        partsIl.Emit(OpCodes.Ldc_I4_0);
        partsIl.Emit(OpCodes.Bge, grantParts);
        partsIl.Emit(OpCodes.Newobj, game.ImportReference(
            typeof(InvalidOperationException).GetConstructor(System.Type.EmptyTypes)!));
        partsIl.Emit(OpCodes.Throw);
        partsIl.Append(grantParts);
        partsIl.Emit(OpCodes.Ldfld, heroPlayerData);
        partsIl.Emit(OpCodes.Ldarg_1);
        partsIl.Emit(OpCodes.Callvirt, addSilk);
        partsIl.Emit(OpCodes.Pop);
        partsIl.Emit(OpCodes.Ret);
        var currency = Class("CurrencyManager");
        Ret(Method(currency, "ChangeCurrency", game.TypeSystem.Void, true,
            ("amount", game.TypeSystem.Int32), ("type", currencyType), ("show", game.TypeSystem.Boolean)));
        Ret(Method(currency, "AddGeoQuietly", game.TypeSystem.Void, true,
            ("amount", game.TypeSystem.Int32)));
        var journalRecord = Class("EnemyJournalRecord");
        var journal = Class("EnemyJournalManager");
        Ret(Method(journal, "RecordKill", game.TypeSystem.Void, true,
            ("record", journalRecord), ("show", game.TypeSystem.Boolean), ("force", game.TypeSystem.Boolean)));
        var tool = Class("ToolItem");
        Ret(Method(tool, "get_IsEquipped", game.TypeSystem.Boolean, false));
        var multiplier = Method(tool, "get_ReplenishUsageMultiplier", game.TypeSystem.Single, false);
        Ret(multiplier);
        var tools = Class("ToolItemManager");
        var replenishMethod = new TypeDefinition("", "ReplenishMethod",
            TypeAttributes.NestedPublic | TypeAttributes.Sealed, game.ImportReference(typeof(Enum)));
        tools.NestedTypes.Add(replenishMethod);
        var replenish = Method(tools, "TryReplenishTools", game.TypeSystem.Boolean, true,
            ("doReplenish", game.TypeSystem.Boolean), ("method", replenishMethod));
        replenish.Body.InitLocals = true;
        var cost = new VariableDefinition(game.TypeSystem.Single);
        replenish.Body.Variables.Add(cost);
        var ril = replenish.Body.GetILProcessor();
        ril.Emit(OpCodes.Ldc_R4, 2f);
        ril.Emit(OpCodes.Ldnull);
        ril.Emit(OpCodes.Callvirt, multiplier);
        ril.Emit(OpCodes.Mul);
        ril.Emit(OpCodes.Stloc, cost);
        ril.Emit(OpCodes.Ldc_I4_0);
        ril.Emit(OpCodes.Ret);
        fixture.Game.Write(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));

        using var patches = Fixture.NewAssembly("SilksongPatches");
        var hooks = new TypeDefinition("DualSouls.Mods.Silksong", "SilksongGameplayHooks",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed,
            patches.MainModule.TypeSystem.Object);
        patches.MainModule.Types.Add(hooks);
        var hookDepth = Fixture.Field(hooks, "Depth", patches.MainModule.TypeSystem.Int32);
        var hookMaxDepth = Fixture.Field(hooks, "MaxDepth", patches.MainModule.TypeSystem.Int32);
        var hookBeginCalls = Fixture.Field(hooks, "BeginCalls", patches.MainModule.TypeSystem.Int32);
        var hookEndCalls = Fixture.Field(hooks, "EndCalls", patches.MainModule.TypeSystem.Int32);
        AddHook("BeforeEnemyHit", patches.MainModule.TypeSystem.Void,
            ("target", patches.MainModule.ImportReference(health)),
            ("hit", new ByReferenceType(patches.MainModule.ImportReference(hitInstance))));
        AddHook("BeforeHeroDamage", patches.MainModule.TypeSystem.Void,
            ("amount", new ByReferenceType(patches.MainModule.TypeSystem.Int32)),
            ("hazard", patches.MainModule.ImportReference(hazard)));
        AddHook("BeforeCurrencyChange", patches.MainModule.TypeSystem.Void,
            ("amount", new ByReferenceType(patches.MainModule.TypeSystem.Int32)),
            ("type", patches.MainModule.ImportReference(currencyType)));
        AddHook("BeforeAddGeoQuietly", patches.MainModule.TypeSystem.Void,
            ("amount", new ByReferenceType(patches.MainModule.TypeSystem.Int32)));
        AddHook("BeforeJournalKill", patches.MainModule.TypeSystem.Void,
            ("record", patches.MainModule.ImportReference(journalRecord)));
        AddHook("BeforeHeroDeath", patches.MainModule.TypeSystem.Void,
            ("nonLethal", patches.MainModule.TypeSystem.Boolean));
        AddHook("ShouldForceToolEquipped", patches.MainModule.TypeSystem.Boolean,
            ("tool", patches.MainModule.ImportReference(tool)));
        AddHook("BeforeToolReplenishCost", patches.MainModule.TypeSystem.Void,
            ("cost", new ByReferenceType(patches.MainModule.TypeSystem.Single)));
        AddHook("BeforeAuthoritativeBoolSet", patches.MainModule.TypeSystem.Void,
            ("player", patches.MainModule.ImportReference(player)),
            ("boolName", patches.MainModule.TypeSystem.String),
            ("value", patches.MainModule.TypeSystem.Boolean));
        AddHook("BeginAuthoritativeSilkGrant", patches.MainModule.TypeSystem.Void,
            ("player", patches.MainModule.ImportReference(player)));
        AddHook("EndAuthoritativeSilkGrant", patches.MainModule.TypeSystem.Void,
            ("player", patches.MainModule.ImportReference(player)));
        AddHook("BeginAuthoritativeSilkPartsGrant", patches.MainModule.TypeSystem.Void,
            ("player", patches.MainModule.ImportReference(player)));
        AddHook("EndAuthoritativeSilkPartsGrant", patches.MainModule.TypeSystem.Void,
            ("player", patches.MainModule.ImportReference(player)));
        AddHook("BeginAuthoritativeMapUpdate", patches.MainModule.TypeSystem.Void);
        AddHook("EndAuthoritativeMapUpdate", patches.MainModule.TypeSystem.Void);
        AddHook("BeforeAuthoritativeCrestSlotSet", patches.MainModule.TypeSystem.Void,
            ("slot", patches.MainModule.ImportReference(crestSlot)),
            ("value", patches.MainModule.ImportReference(slotData)));
        AddHook("BeforeDeliveryHit", patches.MainModule.TypeSystem.Void,
            ("hits", new ByReferenceType(patches.MainModule.TypeSystem.Int32)));
        AddHook("ShouldKeepDeliveries", patches.MainModule.TypeSystem.Boolean);
        AddHook("BeforeSaveGameData", patches.MainModule.TypeSystem.Void,
            ("playerData", new ByReferenceType(patches.MainModule.ImportReference(player))));
        AddHook("FinishConstantsValue", patches.MainModule.TypeSystem.Void,
            ("action", patches.MainModule.ImportReference(constantsValue)));
        {
            var target = Fixture.Method(hooks, "FleaGameTarget", patches.MainModule.TypeSystem.Int32);
            Fixture.Parameter(target, "stock", patches.MainModule.TypeSystem.Int32);
            var targetIl = target.Body.GetILProcessor();
            targetIl.Emit(OpCodes.Ldarg_0);
            targetIl.Emit(OpCodes.Ret);
        }
        InstrumentGrantHook("BeginAuthoritativeSilkGrant", begin: true);
        InstrumentGrantHook("EndAuthoritativeSilkGrant", begin: false);
        InstrumentGrantHook("BeginAuthoritativeSilkPartsGrant", begin: true);
        InstrumentGrantHook("EndAuthoritativeSilkPartsGrant", begin: false);
        patches.Write(Path.Combine(fixture.Staged, "SilksongPatches.dll"));

        void InstrumentGrantHook(string name, bool begin)
        {
            var method = hooks.Methods.Single(candidate => candidate.Name == name);
            method.Body.Instructions.Clear();
            var il = method.Body.GetILProcessor();
            void Increment(FieldReference field, int amount)
            {
                il.Emit(OpCodes.Ldsfld, field);
                il.Emit(OpCodes.Ldc_I4, amount);
                il.Emit(OpCodes.Add);
                il.Emit(OpCodes.Stsfld, field);
            }
            Increment(begin ? hookBeginCalls : hookEndCalls, 1);
            Increment(hookDepth, begin ? 1 : -1);
            if (begin)
            {
                var done = il.Create(OpCodes.Ret);
                il.Emit(OpCodes.Ldsfld, hookDepth);
                il.Emit(OpCodes.Ldsfld, hookMaxDepth);
                il.Emit(OpCodes.Ble, done);
                il.Emit(OpCodes.Ldsfld, hookDepth);
                il.Emit(OpCodes.Stsfld, hookMaxDepth);
                il.Append(done);
            }
            else il.Emit(OpCodes.Ret);
        }

        void AddHook(string name, TypeReference returns,
            params (string Name, TypeReference Type)[] parameters)
        {
            var method = Fixture.Method(hooks, name, returns);
            foreach (var parameter in parameters) Fixture.Parameter(method, parameter.Name, parameter.Type);
            var il = method.Body.GetILProcessor();
            if (returns.MetadataType == MetadataType.Boolean) il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ret);
        }
    }

    static void BuiltinComposition()
    {
        using var fixture = new Fixture();
        var type = Fixture.Type(fixture.Game, "ForceCameraAspect");
        type.Namespace = "";
        var method = Fixture.Method(type, "AutoScaleViewportShared", fixture.Game.MainModule.TypeSystem.Single);
        var il = method.Body.GetILProcessor();
        il.Emit(OpCodes.Ldc_R4, 1.6f);
        il.Emit(OpCodes.Ldc_R4, 2.3916667f);
        il.Emit(OpCodes.Add);
        il.Emit(OpCodes.Ret);
        fixture.Game.Write(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        using var patches = Fixture.NewAssembly("SilksongPatches");
        patches.Write(Path.Combine(fixture.Staged, "SilksongPatches.dll"));
        True(Builtin.Apply(fixture.Staged).Any(n => n.Contains("rewritten")), "builtin applied");
        var plugin = fixture.Plugin("Post", new Patch());
        Accepted(fixture.Run(plugin).Single());
        True(Builtin.Apply(fixture.Staged).Any(n => n.Contains("already woven")), "builtin remains idempotent");
        using var run = fixture.Load();
        var aspect = run.Target.Assembly.GetType("ForceCameraAspect")!.GetMethod("AutoScaleViewportShared")!;
        Equal(1.6f + 2.3916667f, aspect.Invoke(null, null), "builtin gates default to stock constants");
        var gate = run.Target.Assembly.GetType(Builtin.GateType)!;
        gate.GetField(Builtin.FloorField)!.SetValue(null, 1.1f);
        gate.GetField(Builtin.CeilingField)!.SetValue(null, 10f);
        Equal(11.1f, aspect.Invoke(null, null), "builtin gate still works");
        run.Enable("Post");
        Equal((131, 3), run.Call(1), "plugin weave coexists with builtin");
    }

    static void StaticInstance()
    {
        using var fixture = new Fixture();
        var plugin = fixture.Plugin("Static", new Patch { Target = "Static", VoidTarget = true });
        var type = plugin.MainModule.GetType("Fixture.Patch0");
        var postfix = type.Methods.Single(m => m.Name == "Postfix");
        postfix.Body.Instructions.Clear();
        var il = postfix.Body.GetILProcessor();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stsfld, type.Fields.Single(f => f.Name == "PostfixCalls"));
        il.Emit(OpCodes.Ldarg, postfix.Parameters.Single(p => p.Name == "__instance"));
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ceq);
        il.Emit(OpCodes.Stsfld, type.Fields.Single(f => f.Name == "InstanceSeen"));
        il.Emit(OpCodes.Ret);
        Accepted(fixture.Run(plugin).Single());
        using var run = fixture.Load();
        run.Enable("Static");
        Equal(((int?)null, 2), run.Call(2, "Static"), "static original still runs");
        Equal(1, run.GameField("OriginalCalls"), "original called once");
        Equal(1, run.PatchField("Static", "PostfixCalls"), "postfix woven into static target");
        Equal(1, run.PatchField("Static", "InstanceSeen"), "__instance is null");
    }

    static void Structure(Fixture fixture, string name, int resultLocals)
    {
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        var method = game.MainModule.GetType("Fixture.Target").Methods.Single(m => m.Name == name);
        var instructions = method.Body.Instructions.ToHashSet();
        Equal(1, instructions.Count(i => i.OpCode.Code == Code.Ret), "one composed return path");
        Equal(resultLocals, method.Body.Variables.Count, "one shared result, separate state locals");
        foreach (var instruction in instructions)
        {
            if (instruction.Operand is Instruction branch) True(instructions.Contains(branch), "branch target attached");
            if (instruction.Operand is Instruction[] branches)
                True(branches.All(instructions.Contains), "switch targets attached");
            if (instruction.OpCode.OperandType == OperandType.ShortInlineBrTarget)
            {
                var distance = ((Instruction)instruction.Operand).Offset - instruction.Offset - instruction.GetSize();
                True(distance is >= sbyte.MinValue and <= sbyte.MaxValue, "short branch within range");
            }
        }
        foreach (var handler in method.Body.ExceptionHandlers)
        {
            True(handler.TryEnd is not null && instructions.Contains(handler.TryEnd), "try end preserved");
            True(handler.HandlerEnd is not null && instructions.Contains(handler.HandlerEnd), "handler closed before postfixes");
            var end = method.Body.Instructions.IndexOf(handler.HandlerEnd);
            foreach (var call in instructions.Where(i => i.OpCode.Code == Code.Call &&
                         i.Operand is MethodReference m && m.Name == "Postfix"))
                True(method.Body.Instructions.IndexOf(call) >= end, "postfix outside original handler");
        }
    }

    static void Accepted(PluginReport report)
    {
        Equal(PluginStatus.Ok, report.Status, $"{report.Assembly}: {string.Join("; ", report.Issues)}");
        Equal(1, report.Patched, report.Assembly + " patch count");
    }

    static void Rejected(Fixture fixture, PluginReport report)
    {
        Equal(PluginStatus.Failed, report.Status, report.Assembly + " rejected");
        Equal(0, report.Patched, report.Assembly + " no patch effects");
        True(!File.Exists(Path.Combine(fixture.Staged, report.Assembly + ".dll")), report.Assembly + " not staged");
        True(report.Issues.Count > 0, report.Assembly + " has a diagnostic");
    }

    static void Contains(PluginReport report, string text) =>
        True(report.Issues.Any(issue => issue.Contains(text, StringComparison.Ordinal)),
            $"{report.Assembly} diagnostic contains '{text}': {string.Join("; ", report.Issues)}");

    static void Equal(object? expected, object? actual, string message)
    {
        // ValueTuple<int, int> and ValueTuple<int?, int> are distinct boxed types.
        if (actual is ValueTuple<int?, int> nullable && expected is ValueTuple<int, int> integer)
            expected = ((int?)integer.Item1, integer.Item2);
        if (!Equals(expected, actual)) throw new InvalidOperationException($"{message}: expected {expected}, got {actual}");
    }

    static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    static void Throws<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        catch (Reflection.TargetInvocationException e) when (e.InnerException is T) { return; }
        throw new InvalidOperationException(message + ": expected " + typeof(T).Name);
    }
}
