using BundleSurgery;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

public sealed class BridgeSilksongNormalDeathTests
{
    [Fact]
    public void Fresh_rewrite_output_must_match_canonical_identity_before_publication()
    {
        string root = Path.Combine(Path.GetTempPath(), "dualsouls-death-bridge-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string output = Path.Combine(root, "Assembly-CSharp.dll.rewritten");
        try
        {
            File.WriteAllBytes(output, new byte[] { (byte)'M', (byte)'Z', 1, 2, 3 });

            var failure = Assert.Throws<InvalidOperationException>(() =>
                BridgeSilksongNormalDeath.RequireCanonicalOutput(output));

            Assert.Contains("canonical rewritten identity", failure.Message);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Final_structural_verifier_rejects_a_managed_image_without_the_exact_bridge()
    {
        string root = Path.Combine(Path.GetTempPath(), "dualsouls-death-final-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string output = Path.Combine(root, "Assembly-CSharp.dll");
        try
        {
            File.WriteAllBytes(output, new byte[] { (byte)'M', (byte)'Z', 1, 2, 3 });
            Assert.ThrowsAny<Exception>(() => BridgeSilksongNormalDeath.RequireStructuralOutput(output));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Another_build_with_the_same_death_code_is_bridged_and_verified_by_structure()
    {
        using var game = new OtherBuild(_ => { });

        Assert.Equal(0, BridgeSilksongNormalDeath.Run(game.Input, game.Output));

        Assert.False(File.Exists(game.Skipped));
        BridgeSilksongNormalDeath.RequireStructuralOutput(game.Output);
        Assert.ThrowsAny<Exception>(() => BridgeSilksongNormalDeath.RequireCanonicalOutput(game.Output));
    }

    [Fact]
    public void The_structural_bridge_records_real_deaths_and_ignores_memory_scenes()
    {
        using var game = new OtherBuild(_ => { });
        Assert.Equal(0, BridgeSilksongNormalDeath.Run(game.Input, game.Output));
        var assembly = System.Reflection.Assembly.Load(File.ReadAllBytes(game.Output));
        Type heroType = assembly.GetType("HeroController", true)!, managerType = assembly.GetType("GameManager", true)!;

        long Deaths() => (long)managerType.GetField("__dsNormalDeathOccurrence")!.GetValue(null)!;
        void Die(bool memoryScene)
        {
            object hero = Activator.CreateInstance(heroType)!, manager = Activator.CreateInstance(managerType)!;
            managerType.GetField("MemoryScene")!.SetValue(manager, memoryScene);
            heroType.GetField("gm")!.SetValue(hero, manager);
            heroType.GetProperty("SilentInstance")!.SetValue(null, hero);
            managerType.GetProperty("SilentInstance")!.SetValue(null, manager);
            var routine = (System.Collections.IEnumerator)heroType.GetMethod("Die")!.Invoke(hero, new object[] { false, false })!;
            while (routine.MoveNext()) { }
        }

        Die(memoryScene: false);
        Assert.Equal(1, Deaths());
        Die(memoryScene: true);
        Assert.Equal(1, Deaths());
        Die(memoryScene: false);
        Assert.Equal(2, Deaths());
    }

    [Fact]
    public void An_extra_Die_parameter_does_not_cost_the_bridge()
    {
        using var game = new OtherBuild(module => Die(module).Parameters.Add(
            new ParameterDefinition("newFlag", ParameterAttributes.None, module.TypeSystem.Boolean)));

        Assert.Equal(0, BridgeSilksongNormalDeath.Run(game.Input, game.Output));

        Assert.True(File.Exists(game.Output));
        Assert.False(File.Exists(game.Skipped));
    }

    [Fact]
    public void Different_death_code_skips_the_bridge_and_says_why_instead_of_failing_the_port()
    {
        foreach (Action<ModuleDefinition> change in new Action<ModuleDefinition>[]
        {
            module => Die(module).Name = "DieDifferently",
            module => module.GetType("GameManager").Methods.Single(x => x.Name == "PlayerDead").Name = "PlayerGone",
            module => module.GetType("GameManager").Fields.Single(x => x.Name == "isPaused").Name = "paused",
            module => module.Types.Remove(module.GetType("DemoHelper")),
            // Same name, type and arity, but the injected code would call them without, or with one too many, objects.
            module => MakeInstance(module.GetType("DemoHelper").Methods.Single(x => x.Name == "get_IsDemoMode")),
            module => module.GetType("GameManager").Fields.Single(x => x.Name == "isPaused").IsStatic = true,
        })
        {
            using var game = new OtherBuild(change);

            Assert.Equal(0, BridgeSilksongNormalDeath.Run(game.Input, game.Output));

            Assert.False(File.Exists(game.Output));
            Assert.False(File.Exists(game.Output + ".rewritten"));
            Assert.NotEmpty(File.ReadAllText(game.Skipped));
        }
    }

    [Fact]
    public void A_short_branch_over_the_injected_calls_still_reaches_its_target()
    {
        // 104 bytes of padding is the most a short branch spans before the calls are inserted.
        for (int padding = 80; padding <= 104; padding++)
        {
            using var game = new OtherBuild(module => SpanDeathCall(module, padding));
            Assert.Equal(0, BridgeSilksongNormalDeath.Run(game.Input, game.Output));
            Assert.False(File.Exists(game.Skipped));
            using var output = AssemblyDefinition.ReadAssembly(game.Output);
            var guards = MoveNext(output.MainModule).Body.Instructions.Where(x =>
                x.OpCode.Code is Code.Brtrue or Code.Brtrue_S && x.Previous.OpCode.Code == Code.Ldc_I4_0);
            var target = Assert.Single(guards).Operand as Instruction;
            Assert.Equal(SpanMarker, target?.Operand);
        }
    }

    [Fact]
    public void The_final_check_tells_a_missing_bridge_from_a_check_that_could_not_run()
    {
        using var game = new OtherBuild(_ => { });
        Assert.Equal(BridgeSilksongNormalDeath.RejectedExit, BridgeSilksongNormalDeath.VerifyFinal(game.Input));
        Assert.Equal(1, BridgeSilksongNormalDeath.VerifyFinal(game.Input + ".missing"));
    }

    const string SpanMarker = "after the death call";

    /// <summary>Puts a never-taken short branch over the death call: guard, padding, the call, then the marker.</summary>
    static void SpanDeathCall(ModuleDefinition module, int padding)
    {
        var body = MoveNext(module).Body;
        var il = body.GetILProcessor();
        var call = body.Instructions.Single(x => x.Operand is MethodReference { Name: "PlayerDead" });
        var start = call.Previous.Previous.Previous.Previous.Previous; // the hero StartCoroutine is called on
        var after = call.Next.Next;
        // The method's own short branches across this place would overflow in the input already.
        int middle = body.Instructions.IndexOf(start);
        foreach (var x in body.Instructions.Where(x => x.OpCode.OperandType == OperandType.ShortInlineBrTarget))
            if (body.Instructions.IndexOf(x) < middle != body.Instructions.IndexOf((Instruction)x.Operand) < middle)
                x.OpCode = BridgeSilksongNormalDeath.LongBranch(x.OpCode.Code);

        var marker = Instruction.Create(OpCodes.Ldstr, SpanMarker);
        il.InsertBefore(start, Instruction.Create(OpCodes.Ldc_I4_0));
        il.InsertBefore(start, Instruction.Create(OpCodes.Brtrue_S, marker));
        for (int i = 0; i < padding; i++) il.InsertBefore(start, Instruction.Create(OpCodes.Nop));
        il.InsertBefore(after, marker);
        il.InsertBefore(after, Instruction.Create(OpCodes.Pop));
    }

    static MethodDefinition MoveNext(ModuleDefinition module) =>
        module.GetType("HeroController").NestedTypes.Single(x => x.Name.StartsWith("<Die>")).Methods.Single(x => x.Name == "MoveNext");

    static void MakeInstance(MethodDefinition method)
    {
        method.IsStatic = false;
        method.HasThis = true;
    }

    static MethodDefinition Die(ModuleDefinition module) =>
        module.GetType("HeroController").Methods.Single(x => x.Name == "Die");

    /// <summary>This test assembly, changed and written out as a game build the bridge has never seen.</summary>
    sealed class OtherBuild : IDisposable
    {
        // Beside the test's own dependencies, so the bridge can resolve references like it does on the device.
        readonly string stem = Path.Combine(AppContext.BaseDirectory, "death-bridge-" + Guid.NewGuid().ToString("N"));
        public string Input => stem + ".dll";
        public string Output => stem + ".out";
        public string Skipped => Output + BridgeSilksongNormalDeath.SkippedSuffix;

        public OtherBuild(Action<ModuleDefinition> change)
        {
            using var assembly = AssemblyDefinition.ReadAssembly(typeof(HeroController).Assembly.Location);
            change(assembly.MainModule);
            assembly.Write(Input);
        }

        public void Dispose()
        {
            foreach (string path in new[] { Input, Output, Skipped }) File.Delete(path);
        }
    }
}
