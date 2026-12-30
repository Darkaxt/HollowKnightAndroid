using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver;

// The optional hooks behind enemies' thoughts, boss shouts and an enemy that is spared.
internal static partial class Builtin
{
    const string HollowKnightVoiceDreamHooks = "DualSouls.Voices.VoiceDreamNailHooks";
    const string HollowKnightVoiceThoughtGate = "DualSoulsHollowKnightVoiceThoughtGate";
    const string HollowKnightVoiceBossGate = "DualSoulsHollowKnightVoiceBossGate";
    const string HollowKnightVoiceDeathGate = "DualSoulsHollowKnightVoiceDeathGate";

    /// <summary>
    /// An enemy tells the voices that its thought is about to be shown, that its health has
    /// started, and that it is about to die, which they can refuse. Each hook is woven on its
    /// own: without one, only what it serves is missing.
    /// </summary>
    static bool WeaveVoiceDream(AssemblyDefinition game, AssemblyDefinition patches, List<string> notes)
    {
        var hooks = patches.MainModule.GetType(HollowKnightVoiceDreamHooks);
        var changed = WeaveVoiceEnemy(game, hooks, "thoughts", HollowKnightVoiceThoughtGate,
            "EnemyDreamnailReaction", "ShowConvo", "BeforeEnemyThought", atEnd: false, notes);
        changed |= WeaveVoiceEnemy(game, hooks, "boss shouts", HollowKnightVoiceBossGate,
            "HealthManager", "Start", "AfterEnemyStart", atEnd: true, notes);
        changed |= WeaveVoiceDeath(game, hooks, notes);
        return changed;
    }

    static bool WeaveVoiceDeath(AssemblyDefinition game, TypeDefinition? hooks, List<string> notes)
    {
        var module = game.MainModule;
        if (module.GetType(HollowKnightVoiceDeathGate) is not null)
        {
            notes.Add("Hollow Knight voices (sparing): already woven; nothing to do");
            return false;
        }
        var type = module.GetType("HealthManager");
        var die = FindVoiceMethod(type, "Die", false, MetadataType.Void,
            "System.Nullable`1<System.Single>", "AttackTypes", "System.Boolean");
        var hook = FindVoiceMethod(hooks, "BeforeEnemyDeath", true, MetadataType.Boolean, BehaviourType);
        if (die is null || hook is null || type!.BaseType?.FullName != BehaviourType)
        {
            notes.Add("Hollow Knight voices (sparing): HealthManager.Die is not as expected; skipped");
            return false;
        }

        LengthenBranches(die);
        var il = die.Body.GetILProcessor();
        var first = die.Body.Instructions[0];
        il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first, il.Create(OpCodes.Call, module.ImportReference(hook)));
        il.InsertBefore(first, il.Create(OpCodes.Brfalse, first));
        il.InsertBefore(first, il.Create(OpCodes.Ret));
        AddVoiceGate(module, HollowKnightVoiceDeathGate);
        notes.Add("Hollow Knight voices (sparing): HealthManager.Die woven");
        return true;
    }

    static bool WeaveVoiceEnemy(
        AssemblyDefinition game, TypeDefinition? hooks, string what, string gate,
        string typeName, string methodName, string hookName, bool atEnd, List<string> notes)
    {
        var module = game.MainModule;
        if (module.GetType(gate) is not null)
        {
            notes.Add($"Hollow Knight voices ({what}): already woven; nothing to do");
            return false;
        }
        var type = module.GetType(typeName);
        var target = FindVoiceMethod(type, methodName, false, MetadataType.Void);
        var hook = FindVoiceMethod(hooks, hookName, true, MetadataType.Void, BehaviourType);
        if (target is null || hook is null || type!.BaseType?.FullName != BehaviourType)
        {
            notes.Add($"Hollow Knight voices ({what}): {typeName}.{methodName} is not as expected; skipped");
            return false;
        }

        var hookReference = module.ImportReference(hook);
        LengthenBranches(target);
        var il = target.Body.GetILProcessor();
        if (atEnd)
        {
            foreach (var exit in target.Body.Instructions.Where(instruction => instruction.OpCode == OpCodes.Ret).ToList())
            {
                // The return itself becomes the first new instruction, so whatever jumped to it runs the hook too.
                exit.OpCode = OpCodes.Ldarg_0;
                var call = il.Create(OpCodes.Call, hookReference);
                il.InsertAfter(exit, call);
                il.InsertAfter(call, il.Create(OpCodes.Ret));
            }
        }
        else
        {
            var first = target.Body.Instructions[0];
            il.InsertBefore(first, il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first, il.Create(OpCodes.Call, hookReference));
        }
        AddVoiceGate(module, gate);
        notes.Add($"Hollow Knight voices ({what}): {typeName}.{methodName} woven");
        return true;
    }
}
