using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;
using System.Text;

namespace BundleSurgery;

internal static class BridgeSilksongNormalDeath
{
    internal const string PINNED_GAME_VERSION = "1.0.29980";
    internal const string PINNED_ASSEMBLY_SHA256 = "1af095416b89f73993058f9cbac3a93959d928314b735cc4acbca7bf1a952d2d";
    internal const string PINNED_REWRITTEN_ASSEMBLY_SHA256 = "86e8ffd402bb5e58c57d89ef2e0c3fa8dd3e89a9c1c049d4bf663484434b6a8e";
    /// <summary>Written beside the requested output, with the reason, when another game build cannot take the bridge.</summary>
    internal const string SkippedSuffix = ".skipped";
    // Prefix only: the compiler numbers hoisted locals and iterator classes, and any edit to the game shifts them.
    const string DeathWaitPrefix = "<deathWait>5__";
    const string OccurrenceName = "__dsNormalDeathOccurrence";
    const string HeroesName = "__dsNormalDeathHeroes";
    const string ManagersName = "__dsNormalDeathManagers";
    const string TokensName = "__dsNormalDeathTokens";
    const int OccurrenceCapacity = 32;
    const string EligibleName = "__dsNormalDeathEligible";
    const string ClassifierName = "DsClassifyNormalDeath";
    const string RecorderName = "DsRecordNormalDeath";
    const string PinnedClassifierSha256 = "816e58334b5f6ba6de252ef20cb7a71aff1b41bca720fa577ca9babf17ee2fd2";
    const string PinnedRecorderSha256 = "2195f14702bd92bdd84a58ba38b653299c76bafb4588ffa03d4aa8a7d46751d3";

    sealed class DieShape
    {
        public required ModuleDefinition Module;
        public required TypeDefinition Hero;
        public required TypeDefinition Manager;
        public required TypeDefinition StateMachine;
        public required MethodDefinition MoveNext;
        public required FieldDefinition HeroManager;
        public required FieldDefinition NonLethal;
        public required VariableDefinition MemoryScene;
        public required Instruction NormalizedBranch;
        public required Instruction NormalizedSite;
        public required Instruction NativeStart;
    }

    sealed class BridgeMembers
    {
        public required MethodDefinition Classifier;
        public required MethodDefinition Recorder;
        public required FieldDefinition Eligible;
    }

    public static int Verify(string path)
    {
        try
        {
            if (!File.Exists(path)) throw new InvalidOperationException("managed assembly input is missing");
            RequireCanonicalOutput(path);
            Console.WriteLine("  verified executable strict-death bridge: normalized nonlethal, memory, cinematic/control, permadeath, demo terminal, duplicate, hazard, and unstable guards");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("  Silksong normal-death verification failed closed: " + error.Message);
            return 1;
        }
    }

    /// <summary>
    /// The assembly was read and holds no intact bridge. Any other nonzero exit means the check itself failed;
    /// the launcher (Il2cppConverter) goes on without the bridge only for this one.
    /// </summary>
    internal const int RejectedExit = 3;

    static bool IsRejection(Exception error) => error is AssemblyResolutionException ||
        error is not (IOException or UnauthorizedAccessException or OutOfMemoryException);

    public static int VerifyFinal(string path)
    {
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException("final managed assembly input is missing");
            RequireStructuralOutput(path);
            Console.WriteLine("  verified final executable strict-death bridge after all managed rewrites");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("  final Silksong normal-death verification failed closed: " + error.Message);
            return IsRejection(error) ? RejectedExit : 1;
        }
    }

    /// <summary>
    /// The pinned game build must reproduce the canonical bytes. Any other build gets the same rewrite when its
    /// Die code still has the shape this step understands, and otherwise ports without it: the bridge only feeds
    /// skin rotation on death, so it must never cost anyone the port (#79).
    /// </summary>
    public static int Run(string inputPath, string outputPath)
    {
        try
        {
            RequireDistinctPaths(inputPath, outputPath);
            if (!File.Exists(inputPath)) throw new InvalidOperationException("managed assembly input is missing");
            string skippedPath = outputPath + SkippedSuffix;
            if (File.Exists(outputPath) || File.Exists(skippedPath))
                throw new InvalidOperationException("refusing to replace an existing output");
            string inputHash = FileSha256(inputPath);
            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(inputPath))!);
            var reader = new ReaderParameters { AssemblyResolver = resolver };
            using var assembly = AssemblyDefinition.ReadAssembly(inputPath, reader);
            if (inputHash == PINNED_ASSEMBLY_SHA256 || inputHash == PINNED_REWRITTEN_ASSEMBLY_SHA256)
            {
                Rewrite(assembly, inputPath, outputPath, RequireCanonicalOutput);
                Console.WriteLine("  injected exact post-normalization HeroController.Die normal-death occurrence bridge");
                return 0;
            }
            try
            {
                Rewrite(assembly, inputPath, outputPath, RequireStructuralOutput);
                Console.WriteLine($"  this Assembly-CSharp.dll is not Silksong {PINNED_GAME_VERSION} ({inputHash}); " +
                    "HeroController.Die still matches, so the normal-death bridge was injected and verified by structure");
            }
            catch (Exception error) when (IsRejection(error))
            {
                File.WriteAllText(skippedPath, error.Message);
                Console.WriteLine($"  WARNING: this Assembly-CSharp.dll is not Silksong {PINNED_GAME_VERSION} ({inputHash}) " +
                    "and its death code is different: " + error.Message);
                Console.WriteLine("  WARNING: the port continues without the normal-death bridge; skins will not rotate on death");
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("  Silksong normal-death rewrite failed closed: " + error.Message);
            return 1;
        }
    }

    static void Rewrite(AssemblyDefinition assembly, string inputPath, string outputPath, Action<string> requireOutput)
    {
        var shape = RequireDieShape(assembly.MainModule);
        if (AlreadyRewritten(shape))
        {
            requireOutput(inputPath);
            File.Copy(inputPath, outputPath, false);
            return;
        }
        var bridge = InjectBridge(shape);
        RewriteMoveNext(shape, bridge);
        if (!AlreadyRewritten(shape))
            throw new InvalidOperationException("in-memory Silksong normal-death bridge did not verify");

        WidenOverflowingBranches(shape.MoveNext.Body);

        string staging = outputPath + ".rewritten";
        try
        {
            assembly.Write(staging);
            requireOutput(staging);
            File.Move(staging, outputPath, false);
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
        }
    }

    /// <summary>
    /// The inserted calls can push the target of a short branch out of its signed-byte range, and Cecil writes the
    /// truncated distance without a word. Repeated because a widened branch moves everything after it.
    /// </summary>
    static void WidenOverflowingBranches(MethodBody body)
    {
        bool widened;
        do
        {
            widened = false;
            var starts = new Dictionary<Instruction, int>();
            int offset = 0;
            foreach (var instruction in body.Instructions)
            {
                starts[instruction] = offset;
                offset += instruction.GetSize();
            }
            foreach (var instruction in body.Instructions)
            {
                if (instruction.OpCode.OperandType != OperandType.ShortInlineBrTarget) continue;
                int distance = starts[(Instruction)instruction.Operand] - (starts[instruction] + instruction.GetSize());
                if (distance is >= sbyte.MinValue and <= sbyte.MaxValue) continue;
                instruction.OpCode = LongBranch(instruction.OpCode.Code);
                widened = true;
            }
        } while (widened);
    }

    internal static OpCode LongBranch(Code shortBranch) => shortBranch switch
    {
        Code.Br_S => OpCodes.Br, Code.Brfalse_S => OpCodes.Brfalse, Code.Brtrue_S => OpCodes.Brtrue,
        Code.Beq_S => OpCodes.Beq, Code.Bne_Un_S => OpCodes.Bne_Un,
        Code.Bge_S => OpCodes.Bge, Code.Bge_Un_S => OpCodes.Bge_Un,
        Code.Bgt_S => OpCodes.Bgt, Code.Bgt_Un_S => OpCodes.Bgt_Un,
        Code.Ble_S => OpCodes.Ble, Code.Ble_Un_S => OpCodes.Ble_Un,
        Code.Blt_S => OpCodes.Blt, Code.Blt_Un_S => OpCodes.Blt_Un, Code.Leave_S => OpCodes.Leave,
        _ => throw new InvalidOperationException("unknown short branch " + shortBranch),
    };

    internal static void RequireCanonicalOutput(string path)
    {
        string hash = FileSha256(path);
        if (hash != PINNED_REWRITTEN_ASSEMBLY_SHA256)
            throw new InvalidOperationException("rewritten assembly differs from canonical rewritten identity: " + hash);
        RequireStructuralOutput(path);
    }

    internal static void RequireStructuralOutput(string path)
    {
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var assembly = AssemblyDefinition.ReadAssembly(path,
            new ReaderParameters { AssemblyResolver = resolver });
        if (!AlreadyRewritten(RequireDieShape(assembly.MainModule)))
            throw new InvalidOperationException("exact structural strict death bridge is absent");
    }

    static void RequireDistinctPaths(string inputPath, string outputPath)
    {
        if (string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("input and output must be distinct; original assemblies are read-only");
    }

    static DieShape RequireDieShape(ModuleDefinition module)
    {
        var hero = module.Types.SingleOrDefault(x => x.FullName == "HeroController")
            ?? throw new InvalidOperationException("exact HeroController type is missing");
        var manager = module.Types.SingleOrDefault(x => x.FullName == "GameManager")
            ?? throw new InvalidOperationException("exact GameManager type is missing");
        // Other parameters may come and go between game builds; the checks on the body below decide.
        var dies = hero.Methods.Where(x => x.Name == "Die" &&
            x.Parameters.Any(p => p.Name == "nonLethal" && p.ParameterType.MetadataType == MetadataType.Boolean) &&
            x.ReturnType.FullName == "System.Collections.IEnumerator").ToList();
        if (dies.Count != 1)
            throw new InvalidOperationException("expected one HeroController.Die(... bool nonLethal ...) iterator, found " +
                dies.Count + "; Die overloads: " + string.Join(", ", hero.Methods.Where(x => x.Name == "Die").Select(x => x.FullName)));
        var iterator = dies[0].CustomAttributes.SingleOrDefault(x =>
            x.AttributeType.FullName == "System.Runtime.CompilerServices.IteratorStateMachineAttribute");
        var iteratorType = iterator?.ConstructorArguments.Count == 1
            ? iterator.ConstructorArguments[0].Value as TypeReference : null;
        var state = hero.NestedTypes.SingleOrDefault(x => x.FullName == iteratorType?.FullName)
            ?? throw new InvalidOperationException("HeroController.Die iterator state machine is missing");
        var moveNext = state.Methods.SingleOrDefault(x => x.Name == "MoveNext" && x.HasBody && !x.IsStatic &&
            x.ReturnType.MetadataType == MetadataType.Boolean && x.Parameters.Count == 0)
            ?? throw new InvalidOperationException("exact HeroController.Die MoveNext is missing");
        var calls = moveNext.Body.Instructions.Where(x => x.OpCode.Code == Code.Callvirt &&
            x.Operand is MethodReference method && method.DeclaringType.FullName == manager.FullName &&
            method.Name == "PlayerDead" && method.Parameters.Count == 1 &&
            method.Parameters[0].ParameterType.MetadataType == MetadataType.Single &&
            method.ReturnType.FullName == "System.Collections.IEnumerator").ToList();
        if (calls.Count != 1) throw new InvalidOperationException("HeroController.Die must contain exactly one normal PlayerDead call");
        var call = calls[0];
        var waitLoad = call.Previous;
        var stateLoad = waitLoad?.Previous;
        var managerLoad = stateLoad?.Previous;
        var managerOwner = managerLoad?.Previous;
        var nativeStart = managerOwner?.Previous;
        if (waitLoad?.OpCode.Code != Code.Ldfld || waitLoad.Operand is not FieldReference wait ||
            !wait.Name.StartsWith(DeathWaitPrefix, StringComparison.Ordinal) || wait.DeclaringType.FullName != state.FullName ||
            stateLoad?.OpCode.Code != Code.Ldarg_0 || managerLoad?.OpCode.Code != Code.Ldfld ||
            managerLoad.Operand is not FieldReference heroManager || heroManager.Name != "gm" ||
            heroManager.DeclaringType.FullName != hero.FullName || managerOwner?.OpCode.Code != Code.Ldloc_1 ||
            nativeStart?.OpCode.Code != Code.Ldloc_1 || moveNext.Body.Variables[1].VariableType.FullName != hero.FullName)
            throw new InvalidOperationException("normal PlayerDead ownership site changed");
        var heroManagerDefinition = hero.Fields.SingleOrDefault(x => x.Name == "gm" && !x.IsStatic && x.FieldType.FullName == manager.FullName)
            ?? throw new InvalidOperationException("HeroController manager owner field changed");
        var nonLethal = state.Fields.SingleOrDefault(x => x.Name == "nonLethal" && !x.IsStatic &&
            x.FieldType.MetadataType == MetadataType.Boolean)
            ?? throw new InvalidOperationException("normalized nonLethal iterator field changed");
        var isMemory = RequireMethod(manager, "IsMemoryScene", module.TypeSystem.Boolean.FullName, 0);
        var memoryCalls = moveNext.Body.Instructions.Where(x =>
            (x.OpCode.Code == Code.Call || x.OpCode.Code == Code.Callvirt) &&
            x.Operand is MethodReference method && method.FullName == isMemory.FullName).ToList();
        if (memoryCalls.Count != 1) throw new InvalidOperationException("exact memory normalization call changed");
        var memoryStore = memoryCalls[0].Next;
        var memoryLocal = StoredVariable(memoryStore, moveNext.Body)
            ?? throw new InvalidOperationException("memory normalization local changed");
        var memoryLoad = memoryStore.Next;
        var normalizedBranch = memoryLoad?.Next;
        var assignmentStart = normalizedBranch?.Next;
        var assignmentStore = assignmentStart?.Next?.Next;
        var normalizedSite = moveNext.Body.Instructions.SkipWhile(x => !ReferenceEquals(x, normalizedBranch))
            .FirstOrDefault(x => x.OpCode.Code == Code.Ldarg_0 && x.Next?.OpCode.Code == Code.Ldfld &&
                x.Next.Operand is FieldReference field && field.FullName == nonLethal.FullName &&
                (x.Next.Next?.OpCode.Code == Code.Brfalse || x.Next.Next?.OpCode.Code == Code.Brfalse_S));
        if (LoadedVariable(memoryLoad, moveNext.Body) != memoryLocal || normalizedBranch?.OpCode.Code != Code.Brfalse_S ||
            normalizedBranch.Operand is not Instruction branchTarget || normalizedSite == null ||
            assignmentStart?.OpCode.Code != Code.Ldarg_0 || assignmentStart.Next?.OpCode.Code != Code.Ldc_I4_1 ||
            assignmentStore?.OpCode.Code != Code.Stfld || assignmentStore.Operand is not FieldReference assignedField ||
            assignedField.FullName != nonLethal.FullName || !ReferenceEquals(assignmentStore.Next, branchTarget))
            throw new InvalidOperationException("post-guard nonLethal/memory normalization site changed");
        return new DieShape { Module = module, Hero = hero, Manager = manager, StateMachine = state,
            MoveNext = moveNext, HeroManager = heroManagerDefinition, NonLethal = nonLethal,
            MemoryScene = memoryLocal, NormalizedBranch = normalizedBranch, NormalizedSite = normalizedSite,
            NativeStart = nativeStart };
    }

    static bool HasAnyBridgeMember(DieShape shape) => shape.Manager.Fields.Any(x =>
            x.Name == OccurrenceName || x.Name == HeroesName || x.Name == ManagersName || x.Name == TokensName) ||
        shape.Manager.Methods.Any(x => x.Name == RecorderName || x.Name == ClassifierName) ||
        shape.StateMachine.Fields.Any(x => x.Name == EligibleName);

    static bool AlreadyRewritten(DieShape shape)
    {
        if (!HasAnyBridgeMember(shape)) return false;
        var occurrence = shape.Manager.Fields.SingleOrDefault(x => x.Name == OccurrenceName &&
            x.IsPublic && x.IsStatic && x.FieldType.MetadataType == MetadataType.Int64);
        var heroes = shape.Manager.Fields.SingleOrDefault(x => x.Name == HeroesName && x.IsPublic && x.IsStatic &&
            x.FieldType is ArrayType heroArray && heroArray.ElementType.FullName == shape.Hero.FullName);
        var managers = shape.Manager.Fields.SingleOrDefault(x => x.Name == ManagersName && x.IsPublic && x.IsStatic &&
            x.FieldType is ArrayType managerArray && managerArray.ElementType.FullName == shape.Manager.FullName);
        var tokens = shape.Manager.Fields.SingleOrDefault(x => x.Name == TokensName && x.IsPublic && x.IsStatic &&
            x.FieldType is ArrayType tokenArray && tokenArray.ElementType.MetadataType == MetadataType.Int64);
        var eligible = shape.StateMachine.Fields.SingleOrDefault(x => x.Name == EligibleName && !x.IsStatic &&
            x.FieldType.MetadataType == MetadataType.Boolean);
        var classifier = shape.Manager.Methods.SingleOrDefault(x => x.Name == ClassifierName && x.IsPublic && x.IsStatic &&
            x.ReturnType.MetadataType == MetadataType.Boolean && x.Parameters.Count == 4 &&
            x.Parameters[0].ParameterType.FullName == shape.Hero.FullName &&
            x.Parameters[1].ParameterType.FullName == shape.Manager.FullName &&
            x.Parameters[2].ParameterType.MetadataType == MetadataType.Boolean &&
            x.Parameters[3].ParameterType.MetadataType == MetadataType.Boolean && x.HasBody);
        var recorder = shape.Manager.Methods.SingleOrDefault(x => x.Name == RecorderName && x.IsPublic && x.IsStatic &&
            x.ReturnType.MetadataType == MetadataType.Void && x.Parameters.Count == 3 &&
            x.Parameters[0].ParameterType.FullName == shape.Hero.FullName &&
            x.Parameters[1].ParameterType.FullName == shape.Manager.FullName &&
            x.Parameters[2].ParameterType.MetadataType == MetadataType.Boolean && x.HasBody);
        if (occurrence == null || heroes == null || managers == null || tokens == null || eligible == null || classifier == null || recorder == null)
            throw new InvalidOperationException("Silksong normal-death bridge members are incomplete");
        RequireFingerprint(classifier, PinnedClassifierSha256, "classifier");
        RequireFingerprint(recorder, PinnedRecorderSha256, "recorder");
        RequireMatchingReceivers(classifier);
        RequireMatchingReceivers(recorder);

        var classifierCalls = Calls(shape.MoveNext, ClassifierName, shape.Manager.FullName);
        var recorderCalls = Calls(shape.MoveNext, RecorderName, shape.Manager.FullName);
        if (classifierCalls.Count != 1 || classifierCalls[0].Next?.OpCode.Code != Code.Stfld ||
            classifierCalls[0].Next.Operand is not FieldReference eligibilityStore || eligibilityStore.FullName != eligible.FullName ||
            !ReferenceEquals(classifierCalls[0].Next.Next, shape.NormalizedSite) ||
            LoadedVariable(classifierCalls[0].Previous, shape.MoveNext.Body) != shape.MemoryScene ||
            classifierCalls[0].Previous?.Previous?.OpCode.Code != Code.Ldfld ||
            classifierCalls[0].Previous.Previous.Operand is not FieldReference nonLethal || nonLethal.FullName != shape.NonLethal.FullName ||
            classifierCalls[0].Previous.Previous.Previous?.OpCode.Code != Code.Ldarg_0 ||
            classifierCalls[0].Previous.Previous.Previous.Previous?.OpCode.Code != Code.Ldfld ||
            classifierCalls[0].Previous.Previous.Previous.Previous.Operand is not FieldReference gm || gm.FullName != shape.HeroManager.FullName ||
            classifierCalls[0].Previous.Previous.Previous.Previous.Previous?.OpCode.Code != Code.Ldloc_1 ||
            classifierCalls[0].Previous.Previous.Previous.Previous.Previous.Previous?.OpCode.Code != Code.Ldloc_1 ||
            classifierCalls[0].Previous.Previous.Previous.Previous.Previous.Previous.Previous?.OpCode.Code != Code.Ldarg_0)
            throw new InvalidOperationException("post-normalization Silksong death classifier call site is incomplete or moved");
        if (recorderCalls.Count != 1 || !ReferenceEquals(recorderCalls[0].Next, shape.NativeStart) ||
            recorderCalls[0].Previous?.OpCode.Code != Code.Ldfld ||
            recorderCalls[0].Previous.Operand is not FieldReference eligibilityLoad || eligibilityLoad.FullName != eligible.FullName ||
            recorderCalls[0].Previous.Previous?.OpCode.Code != Code.Ldarg_0 ||
            recorderCalls[0].Previous.Previous.Previous?.OpCode.Code != Code.Ldfld ||
            recorderCalls[0].Previous.Previous.Previous.Operand is not FieldReference recorderGm || recorderGm.FullName != shape.HeroManager.FullName ||
            recorderCalls[0].Previous.Previous.Previous.Previous?.OpCode.Code != Code.Ldloc_1 ||
            recorderCalls[0].Previous.Previous.Previous.Previous.Previous?.OpCode.Code != Code.Ldloc_1)
            throw new InvalidOperationException("Silksong normal-death recorder call site is incomplete or moved");
        return true;
    }

    /// <summary>
    /// The fingerprint compares names and types, which do not say whether a member is static. One that changed
    /// kind would be called with a missing or a surplus receiver, which is invalid IL.
    /// </summary>
    static void RequireMatchingReceivers(MethodDefinition helper)
    {
        foreach (var instruction in helper.Body.Instructions)
        {
            bool? isStatic = instruction.Operand switch
            {
                MethodReference method => (method.Resolve() ?? throw Missing(method)).IsStatic,
                FieldReference field => (field.Resolve() ?? throw Missing(field)).IsStatic,
                _ => null,
            };
            if (isStatic == null) continue;
            bool expectsStatic = instruction.OpCode.Code is Code.Call or Code.Ldsfld or Code.Stsfld;
            if (isStatic != expectsStatic)
                throw new InvalidOperationException("game member is " + (expectsStatic ? "no longer" : "now") +
                    " static: " + instruction.Operand);
        }
        static Exception Missing(MemberReference member) =>
            new InvalidOperationException("required game member is missing: " + member.FullName);
    }

    static List<Instruction> Calls(MethodDefinition owner, string name, string declaringType) =>
        owner.Body.Instructions.Where(x => (x.OpCode.Code == Code.Call || x.OpCode.Code == Code.Callvirt) &&
            x.Operand is MethodReference method && method.Name == name && method.DeclaringType.FullName == declaringType).ToList();

    static BridgeMembers InjectBridge(DieShape shape)
    {
        var occurrence = new FieldDefinition(OccurrenceName, FieldAttributes.Public | FieldAttributes.Static,
            shape.Module.TypeSystem.Int64);
        var heroes = new FieldDefinition(HeroesName, FieldAttributes.Public | FieldAttributes.Static,
            new ArrayType(shape.Hero));
        var managers = new FieldDefinition(ManagersName, FieldAttributes.Public | FieldAttributes.Static,
            new ArrayType(shape.Manager));
        var tokens = new FieldDefinition(TokensName, FieldAttributes.Public | FieldAttributes.Static,
            new ArrayType(shape.Module.TypeSystem.Int64));
        var eligible = new FieldDefinition(EligibleName, FieldAttributes.Private, shape.Module.TypeSystem.Boolean);
        shape.Manager.Fields.Add(occurrence);
        shape.Manager.Fields.Add(heroes);
        shape.Manager.Fields.Add(managers);
        shape.Manager.Fields.Add(tokens);
        shape.StateMachine.Fields.Add(eligible);

        var gameState = RequireType(shape.Module, "GlobalEnums.GameState");
        var perma = RequireType(shape.Module, "GlobalEnums.PermadeathModes");
        int playing = EnumValue(gameState, "PLAYING");
        int permaOff = EnumValue(perma, "Off");
        var playerData = RequireType(shape.Module, "PlayerData");
        var heroStates = RequireType(shape.Module, "HeroControllerStates");
        var demoHelper = RequireType(shape.Module, "DemoHelper");
        var demo = RequireType(shape.Module, "GlobalSettings.Demo");
        var managerPlayerData = RequireField(shape.Manager, "playerData", playerData.FullName);
        var permaField = RequireField(playerData, "permadeathMode", perma.FullName);
        var deathCount = RequireField(shape.Manager, "heroDeathCount", shape.Module.TypeSystem.Int32.FullName);
        var gameStateGetter = RequireMethod(shape.Manager, "get_GameState", gameState.FullName, 0);
        var gameplay = RequireMethod(shape.Manager, "IsGameplayScene", shape.Module.TypeSystem.Boolean.FullName, 0);
        var finished = RequireMethod(shape.Manager, "get_HasFinishedEnteringScene", shape.Module.TypeSystem.Boolean.FullName, 0);
        var transitioning = RequireMethod(shape.Manager, "get_IsInSceneTransition", shape.Module.TypeSystem.Boolean.FullName, 0);
        var loading = RequireMethod(shape.Manager, "get_IsLoadingSceneTransition", shape.Module.TypeSystem.Boolean.FullName, 0);
        var paused = RequireField(shape.Manager, "isPaused", shape.Module.TypeSystem.Boolean.FullName);
        var heroSilent = RequireMethod(shape.Hero, "get_SilentInstance", shape.Hero.FullName, 0);
        var managerSilent = RequireMethod(shape.Manager, "get_SilentInstance", shape.Manager.FullName, 0);
        var canInput = RequireMethod(shape.Hero, "CanInput", shape.Module.TypeSystem.Boolean.FullName, 0);
        var relinquished = RequireField(shape.Hero, "controlReqlinquished", shape.Module.TypeSystem.Boolean.FullName);
        var heroState = RequireField(shape.Hero, "cState", heroStates.FullName);
        var dead = RequireField(heroStates, "dead", shape.Module.TypeSystem.Boolean.FullName);
        var hazardDeath = RequireField(heroStates, "hazardDeath", shape.Module.TypeSystem.Boolean.FullName);
        var hazardRespawning = RequireField(heroStates, "hazardRespawning", shape.Module.TypeSystem.Boolean.FullName);
        var isDemo = RequireMethod(demoHelper, "get_IsDemoMode", shape.Module.TypeSystem.Boolean.FullName, 0);
        var demoMax = RequireMethod(demo, "get_MaxDeathCount", shape.Module.TypeSystem.Int32.FullName, 0);

        var classifier = new MethodDefinition(ClassifierName,
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            shape.Module.TypeSystem.Boolean);
        classifier.Parameters.Add(new ParameterDefinition("hero", ParameterAttributes.None, shape.Hero));
        classifier.Parameters.Add(new ParameterDefinition("manager", ParameterAttributes.None, shape.Manager));
        classifier.Parameters.Add(new ParameterDefinition("normalizedNonLethal", ParameterAttributes.None, shape.Module.TypeSystem.Boolean));
        classifier.Parameters.Add(new ParameterDefinition("memoryForced", ParameterAttributes.None, shape.Module.TypeSystem.Boolean));
        classifier.Body.InitLocals = true;
        var classifierMaxDeaths = new VariableDefinition(shape.Module.TypeSystem.Int32);
        classifier.Body.Variables.Add(classifierMaxDeaths);
        shape.Manager.Methods.Add(classifier);
        var cil = classifier.Body.GetILProcessor();
        var classifierDemoDone = Instruction.Create(OpCodes.Nop);
        var classifierFalse = Instruction.Create(OpCodes.Ldc_I4_0);
        var classifierRet = Instruction.Create(OpCodes.Ret);
        void C(Instruction instruction) => cil.Append(instruction);
        C(Instruction.Create(OpCodes.Ldarg_0)); C(Instruction.Create(OpCodes.Brfalse, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Brfalse, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_2)); C(Instruction.Create(OpCodes.Brtrue, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_3)); C(Instruction.Create(OpCodes.Brtrue, classifierFalse));
        C(Instruction.Create(OpCodes.Call, heroSilent)); C(Instruction.Create(OpCodes.Ldarg_0)); C(Instruction.Create(OpCodes.Ceq)); C(Instruction.Create(OpCodes.Brfalse, classifierFalse));
        C(Instruction.Create(OpCodes.Call, managerSilent)); C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Ceq)); C(Instruction.Create(OpCodes.Brfalse, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Callvirt, gameStateGetter)); C(Instruction.Create(OpCodes.Ldc_I4, playing)); C(Instruction.Create(OpCodes.Bne_Un, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Ldfld, paused)); C(Instruction.Create(OpCodes.Brtrue, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Callvirt, gameplay)); C(Instruction.Create(OpCodes.Brfalse, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Callvirt, finished)); C(Instruction.Create(OpCodes.Brfalse, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Callvirt, transitioning)); C(Instruction.Create(OpCodes.Brtrue, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Callvirt, loading)); C(Instruction.Create(OpCodes.Brtrue, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Ldfld, managerPlayerData)); C(Instruction.Create(OpCodes.Ldfld, permaField)); C(Instruction.Create(OpCodes.Ldc_I4, permaOff)); C(Instruction.Create(OpCodes.Bne_Un, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_0)); C(Instruction.Create(OpCodes.Ldfld, relinquished)); C(Instruction.Create(OpCodes.Brtrue, classifierFalse));
        C(Instruction.Create(OpCodes.Ldarg_0)); C(Instruction.Create(OpCodes.Callvirt, canInput)); C(Instruction.Create(OpCodes.Brfalse, classifierFalse));
        foreach (var stateFlag in new[] { dead, hazardDeath, hazardRespawning })
        { C(Instruction.Create(OpCodes.Ldarg_0)); C(Instruction.Create(OpCodes.Ldfld, heroState)); C(Instruction.Create(OpCodes.Ldfld, stateFlag)); C(Instruction.Create(OpCodes.Brtrue, classifierFalse)); }
        C(Instruction.Create(OpCodes.Call, isDemo)); C(Instruction.Create(OpCodes.Brfalse, classifierDemoDone));
        C(Instruction.Create(OpCodes.Call, demoMax)); C(Instruction.Create(OpCodes.Stloc, classifierMaxDeaths));
        C(Instruction.Create(OpCodes.Ldloc, classifierMaxDeaths)); C(Instruction.Create(OpCodes.Ldc_I4_0)); C(Instruction.Create(OpCodes.Ble, classifierDemoDone));
        C(Instruction.Create(OpCodes.Ldarg_1)); C(Instruction.Create(OpCodes.Ldfld, deathCount)); C(Instruction.Create(OpCodes.Ldc_I4_1)); C(Instruction.Create(OpCodes.Add)); C(Instruction.Create(OpCodes.Ldloc, classifierMaxDeaths)); C(Instruction.Create(OpCodes.Bge, classifierFalse));
        C(classifierDemoDone); C(Instruction.Create(OpCodes.Ldc_I4_1)); C(classifierRet); C(classifierFalse); C(Instruction.Create(OpCodes.Ret));

        var recorder = new MethodDefinition(RecorderName,
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            shape.Module.TypeSystem.Void);
        recorder.Parameters.Add(new ParameterDefinition("hero", ParameterAttributes.None, shape.Hero));
        recorder.Parameters.Add(new ParameterDefinition("manager", ParameterAttributes.None, shape.Manager));
        recorder.Parameters.Add(new ParameterDefinition("eligible", ParameterAttributes.None, shape.Module.TypeSystem.Boolean));
        recorder.Body.InitLocals = true;
        var nextOccurrence = new VariableDefinition(shape.Module.TypeSystem.Int64);
        var ringIndex = new VariableDefinition(shape.Module.TypeSystem.Int32);
        recorder.Body.Variables.Add(nextOccurrence);
        recorder.Body.Variables.Add(ringIndex);
        shape.Manager.Methods.Add(recorder);
        var ril = recorder.Body.GetILProcessor();
        var allocateRing = Instruction.Create(OpCodes.Nop);
        var ringReady = Instruction.Create(OpCodes.Nop);
        var recorderRet = Instruction.Create(OpCodes.Ret);
        void R(Instruction instruction) => ril.Append(instruction);
        R(Instruction.Create(OpCodes.Ldarg_2)); R(Instruction.Create(OpCodes.Brfalse, recorderRet));
        R(Instruction.Create(OpCodes.Ldarg_0)); R(Instruction.Create(OpCodes.Brfalse, recorderRet));
        R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Brfalse, recorderRet));
        R(Instruction.Create(OpCodes.Call, heroSilent)); R(Instruction.Create(OpCodes.Ldarg_0)); R(Instruction.Create(OpCodes.Ceq)); R(Instruction.Create(OpCodes.Brfalse, recorderRet));
        R(Instruction.Create(OpCodes.Call, managerSilent)); R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Ceq)); R(Instruction.Create(OpCodes.Brfalse, recorderRet));
        R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Callvirt, gameStateGetter)); R(Instruction.Create(OpCodes.Ldc_I4, playing)); R(Instruction.Create(OpCodes.Bne_Un, recorderRet));
        R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Ldfld, paused)); R(Instruction.Create(OpCodes.Brtrue, recorderRet));
        R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Callvirt, gameplay)); R(Instruction.Create(OpCodes.Brfalse, recorderRet));
        R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Callvirt, finished)); R(Instruction.Create(OpCodes.Brfalse, recorderRet));
        R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Callvirt, transitioning)); R(Instruction.Create(OpCodes.Brtrue, recorderRet));
        R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Callvirt, loading)); R(Instruction.Create(OpCodes.Brtrue, recorderRet));
        R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Ldfld, managerPlayerData)); R(Instruction.Create(OpCodes.Ldfld, permaField)); R(Instruction.Create(OpCodes.Ldc_I4, permaOff)); R(Instruction.Create(OpCodes.Bne_Un, recorderRet));
        R(Instruction.Create(OpCodes.Ldsfld, occurrence)); R(Instruction.Create(OpCodes.Ldc_I8, long.MaxValue)); R(Instruction.Create(OpCodes.Beq, recorderRet));
        foreach (var ring in new[] { heroes, managers, tokens })
        {
            R(Instruction.Create(OpCodes.Ldsfld, ring)); R(Instruction.Create(OpCodes.Brfalse, allocateRing));
            R(Instruction.Create(OpCodes.Ldsfld, ring)); R(Instruction.Create(OpCodes.Ldlen)); R(Instruction.Create(OpCodes.Conv_I4));
            R(Instruction.Create(OpCodes.Ldc_I4, OccurrenceCapacity)); R(Instruction.Create(OpCodes.Bne_Un, allocateRing));
        }
        R(Instruction.Create(OpCodes.Br, ringReady));
        R(allocateRing);
        R(Instruction.Create(OpCodes.Ldc_I4, OccurrenceCapacity)); R(Instruction.Create(OpCodes.Newarr, shape.Hero)); R(Instruction.Create(OpCodes.Stsfld, heroes));
        R(Instruction.Create(OpCodes.Ldc_I4, OccurrenceCapacity)); R(Instruction.Create(OpCodes.Newarr, shape.Manager)); R(Instruction.Create(OpCodes.Stsfld, managers));
        R(Instruction.Create(OpCodes.Ldc_I4, OccurrenceCapacity)); R(Instruction.Create(OpCodes.Newarr, shape.Module.TypeSystem.Int64)); R(Instruction.Create(OpCodes.Stsfld, tokens));
        R(ringReady);
        R(Instruction.Create(OpCodes.Ldsfld, occurrence)); R(Instruction.Create(OpCodes.Ldc_I4_1)); R(Instruction.Create(OpCodes.Conv_I8)); R(Instruction.Create(OpCodes.Add)); R(Instruction.Create(OpCodes.Stloc, nextOccurrence));
        R(Instruction.Create(OpCodes.Ldloc, nextOccurrence)); R(Instruction.Create(OpCodes.Ldc_I4_1)); R(Instruction.Create(OpCodes.Conv_I8)); R(Instruction.Create(OpCodes.Sub));
        R(Instruction.Create(OpCodes.Ldc_I4, OccurrenceCapacity)); R(Instruction.Create(OpCodes.Conv_I8)); R(Instruction.Create(OpCodes.Rem_Un)); R(Instruction.Create(OpCodes.Conv_I4)); R(Instruction.Create(OpCodes.Stloc, ringIndex));
        R(Instruction.Create(OpCodes.Ldsfld, heroes)); R(Instruction.Create(OpCodes.Ldloc, ringIndex)); R(Instruction.Create(OpCodes.Ldarg_0)); R(Instruction.Create(OpCodes.Stelem_Ref));
        R(Instruction.Create(OpCodes.Ldsfld, managers)); R(Instruction.Create(OpCodes.Ldloc, ringIndex)); R(Instruction.Create(OpCodes.Ldarg_1)); R(Instruction.Create(OpCodes.Stelem_Ref));
        R(Instruction.Create(OpCodes.Ldsfld, tokens)); R(Instruction.Create(OpCodes.Ldloc, ringIndex)); R(Instruction.Create(OpCodes.Ldloc, nextOccurrence)); R(Instruction.Create(OpCodes.Stelem_I8));
        R(Instruction.Create(OpCodes.Ldloc, nextOccurrence)); R(Instruction.Create(OpCodes.Stsfld, occurrence));
        R(recorderRet);
        return new BridgeMembers { Classifier = classifier, Recorder = recorder, Eligible = eligible };
    }

    static void RewriteMoveNext(DieShape shape, BridgeMembers bridge)
    {
        var il = shape.MoveNext.Body.GetILProcessor();
        var classifyStart = Instruction.Create(OpCodes.Ldarg_0);
        il.InsertBefore(shape.NormalizedSite, classifyStart);
        il.InsertBefore(shape.NormalizedSite, Instruction.Create(OpCodes.Ldloc_1));
        il.InsertBefore(shape.NormalizedSite, Instruction.Create(OpCodes.Ldloc_1));
        il.InsertBefore(shape.NormalizedSite, Instruction.Create(OpCodes.Ldfld, shape.HeroManager));
        il.InsertBefore(shape.NormalizedSite, Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(shape.NormalizedSite, Instruction.Create(OpCodes.Ldfld, shape.NonLethal));
        il.InsertBefore(shape.NormalizedSite, Instruction.Create(OpCodes.Ldloc, shape.MemoryScene));
        il.InsertBefore(shape.NormalizedSite, Instruction.Create(OpCodes.Call, bridge.Classifier));
        il.InsertBefore(shape.NormalizedSite, Instruction.Create(OpCodes.Stfld, bridge.Eligible));
        shape.NormalizedBranch.Operand = classifyStart;

        il.InsertBefore(shape.NativeStart, Instruction.Create(OpCodes.Ldloc_1));
        il.InsertBefore(shape.NativeStart, Instruction.Create(OpCodes.Ldloc_1));
        il.InsertBefore(shape.NativeStart, Instruction.Create(OpCodes.Ldfld, shape.HeroManager));
        il.InsertBefore(shape.NativeStart, Instruction.Create(OpCodes.Ldarg_0));
        il.InsertBefore(shape.NativeStart, Instruction.Create(OpCodes.Ldfld, bridge.Eligible));
        il.InsertBefore(shape.NativeStart, Instruction.Create(OpCodes.Call, bridge.Recorder));
    }

    static VariableDefinition? StoredVariable(Instruction? instruction, MethodBody body) => instruction?.OpCode.Code switch
    {
        Code.Stloc_0 => body.Variables[0], Code.Stloc_1 => body.Variables[1],
        Code.Stloc_2 => body.Variables[2], Code.Stloc_3 => body.Variables[3],
        Code.Stloc or Code.Stloc_S => instruction.Operand as VariableDefinition, _ => null,
    };
    static VariableDefinition? LoadedVariable(Instruction? instruction, MethodBody body) => instruction?.OpCode.Code switch
    {
        Code.Ldloc_0 => body.Variables[0], Code.Ldloc_1 => body.Variables[1],
        Code.Ldloc_2 => body.Variables[2], Code.Ldloc_3 => body.Variables[3],
        Code.Ldloc or Code.Ldloc_S => instruction.Operand as VariableDefinition, _ => null,
    };

    static TypeDefinition RequireType(ModuleDefinition module, string fullName) =>
        module.Types.SingleOrDefault(x => x.FullName == fullName)
        ?? throw new InvalidOperationException("required exact type is missing: " + fullName);
    static FieldDefinition RequireField(TypeDefinition type, string name, string fieldType) =>
        type.Fields.SingleOrDefault(x => x.Name == name && x.FieldType.FullName == fieldType)
        ?? throw new InvalidOperationException("required exact field is missing: " + type.FullName + "::" + name);
    static MethodDefinition RequireMethod(TypeDefinition type, string name, string returnType, int parameters) =>
        type.Methods.SingleOrDefault(x => x.Name == name && x.ReturnType.FullName == returnType && x.Parameters.Count == parameters)
        ?? throw new InvalidOperationException("required exact method is missing: " + type.FullName + "::" + name);
    static int EnumValue(TypeDefinition type, string name) => Convert.ToInt32(
        type.Fields.SingleOrDefault(x => x.Name == name && x.IsLiteral)?.Constant
        ?? throw new InvalidOperationException("required exact enum value is missing: " + type.FullName + "::" + name));

    static void RequireFingerprint(MethodDefinition helper, string expected, string label)
    {
        string actual = HelperFingerprint(helper);
        if (actual != expected)
            throw new InvalidOperationException("Silksong normal-death " + label + " differs from canonical body: " + actual);
    }

    internal static string HelperFingerprint(MethodDefinition helper)
    {
        var instructions = helper.Body.Instructions;
        var indexes = instructions.Select((value, index) => (value, index)).ToDictionary(x => x.value, x => x.index);
        string Operand(object? value) => value switch
        {
            null => "-", Instruction target => "target:" + indexes[target],
            MethodReference method => "method:" + method.FullName,
            FieldReference field => "field:" + field.FullName,
            ParameterDefinition parameter => "arg:" + parameter.Index,
            VariableDefinition variable => "local:" + variable.Index,
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "-",
        };
        var normalized = new List<string> { "schema=task101-silksong-death-v3", "locals=" +
            string.Join(",", helper.Body.Variables.Select(x => x.VariableType.FullName)) };
        normalized.AddRange(instructions.Select((x, i) => i + "|" + x.OpCode.Code + "|" + Operand(x.Operand)));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", normalized)))).ToLowerInvariant();
    }

    static string FileSha256(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
    }
}
