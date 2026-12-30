using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ModWeaver.RegressionTests;

internal static class SilksongGameplayFixture
{
    private sealed class GameTypes
    {
        public required TypeDefinition Hazard;
        public required TypeDefinition CurrencyType;
        public required TypeDefinition HitInstance;
        public required TypeDefinition Player;
        public required TypeDefinition SlotData;
        public required TypeDefinition CrestSlot;
        public required TypeDefinition ConstantsValue;
        public required TypeDefinition Health;
        public required TypeDefinition JournalRecord;
        public required TypeDefinition Tool;
    }

    internal static void Prepare(Fixture fixture, bool current = false)
    {
        var game = fixture.Game.MainModule;
        var types = PopulateGameModule(game, current);
        fixture.Game.Write(Path.Combine(fixture.Staged, "Assembly-CSharp.dll"));
        WritePatchesAssembly(fixture, types);
    }

    static GameTypes PopulateGameModule(ModuleDefinition game, bool current)
    {
        var gameObject = Class(game, "GameObject", "UnityEngine");
        var collision = Enum(game, "CollisionSide", "GlobalEnums");
        var hazard = Enum(game, "HazardType", "GlobalEnums");
        var properties = Enum(game, "DamagePropertyFlags", "GlobalEnums");
        var currencyType = Enum(game, "CurrencyType");
        var hitResponder = Class(game, "IHitResponder");
        var hitResponse = new TypeDefinition("", "HitResponse",
            TypeAttributes.NestedPublic | TypeAttributes.Sealed, game.ImportReference(typeof(Enum)));
        hitResponder.NestedTypes.Add(hitResponse);
        var hitInstance = new TypeDefinition("", "HitInstance",
            TypeAttributes.Public | TypeAttributes.SequentialLayout | TypeAttributes.Sealed,
            game.ImportReference(typeof(ValueType)));
        game.Types.Add(hitInstance);

        var (player, playerSilkParts, addSilk) = AddPlayerTypes(game);
        AddWorldAndQuestTypes(game, player, out var slotData, out var crestSlot, out var constantsValue);

        var health = Class(game, "HealthManager");
        Ret(Method(health, "Hit", hitResponse, false, ("hit", hitInstance)));
        AddHeroType(game, player, playerSilkParts, addSilk, gameObject, collision, hazard, properties, current);
        AddEconomyAndToolTypes(game, currencyType, out var journalRecord, out var tool);

        return new GameTypes
        {
            Hazard = hazard,
            CurrencyType = currencyType,
            HitInstance = hitInstance,
            Player = player,
            SlotData = slotData,
            CrestSlot = crestSlot,
            ConstantsValue = constantsValue,
            Health = health,
            JournalRecord = journalRecord,
            Tool = tool,
        };
    }

    static (TypeDefinition Player, FieldDefinition SilkParts, MethodDefinition AddSilk) AddPlayerTypes(ModuleDefinition game)
    {
        var player = Class(game, "PlayerData");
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
        return (player, playerSilkParts, addSilk);
    }

    static void AddWorldAndQuestTypes(
        ModuleDefinition game, TypeDefinition player,
        out TypeDefinition slotData, out TypeDefinition crestSlot, out TypeDefinition constantsValue)
    {
        var gameMap = Class(game, "GameMap");
        var updateMap = Method(gameMap, "UpdateGameMap", game.TypeSystem.Boolean, false);
        var mapIl = updateMap.Body.GetILProcessor();
        var mapped = mapIl.Create(OpCodes.Ldc_I4_1);
        mapIl.Emit(OpCodes.Ldc_I4_0);
        mapIl.Emit(OpCodes.Brtrue, mapped);
        mapIl.Emit(OpCodes.Ldc_I4_0);
        mapIl.Emit(OpCodes.Ret);
        mapIl.Append(mapped);
        mapIl.Emit(OpCodes.Ret);
        var toolCrestsData = Class(game, "ToolCrestsData");
        slotData = new TypeDefinition("", "SlotData",
            TypeAttributes.NestedPublic | TypeAttributes.SequentialLayout | TypeAttributes.Sealed,
            game.ImportReference(typeof(ValueType)));
        toolCrestsData.NestedTypes.Add(slotData);
        crestSlot = Class(game, "InventoryToolCrestSlot");
        Ret(Method(crestSlot, "set_SaveData", game.TypeSystem.Void, false,
            ("value", slotData)));
        var deliveryItem = Class(game, "DeliveryQuestItem");
        Ret(Method(deliveryItem, "TakeHit", game.TypeSystem.Void, true, ("hits", game.TypeSystem.Int32)));
        Ret(Method(deliveryItem, "BreakAll", game.TypeSystem.Void, true));
        Ret(Method(deliveryItem, "BreakAllNoEffects", game.TypeSystem.Void, true));
        var sceneData = Class(game, "SceneData");
        var saveGameData = Class(game, "SaveGameData");
        var saveCtor = Method(saveGameData, ".ctor", game.TypeSystem.Void, false,
            ("playerData", player), ("sceneData", sceneData));
        saveCtor.IsSpecialName = saveCtor.IsRuntimeSpecialName = true;
        var saveCtorIl = saveCtor.Body.GetILProcessor();
        saveCtorIl.Emit(OpCodes.Ldarg_0);
        saveCtorIl.Emit(OpCodes.Call, game.ImportReference(typeof(object).GetConstructor(System.Type.EmptyTypes)!));
        saveCtorIl.Emit(OpCodes.Ret);
        var stateAction = Class(game, "FsmStateAction", "HutongGames.PlayMaker");
        var finish = Method(stateAction, "Finish", game.TypeSystem.Void, false);
        Ret(finish);
        constantsValue = Class(game, "GetConstantsValue");
        constantsValue.BaseType = stateAction;
        var constantsEnter = Method(constantsValue, "OnEnter", game.TypeSystem.Void, false);
        var constantsIl = constantsEnter.Body.GetILProcessor();
        constantsIl.Emit(OpCodes.Ldarg_0);
        constantsIl.Emit(OpCodes.Call, finish);
        constantsIl.Emit(OpCodes.Ret);
    }

    static void AddHeroType(
        ModuleDefinition game, TypeDefinition player, FieldDefinition playerSilkParts, MethodDefinition addSilk,
        TypeDefinition gameObject, TypeDefinition collision, TypeDefinition hazard, TypeDefinition properties, bool current)
    {
        var hero = Class(game, "HeroController");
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
    }

    static void AddEconomyAndToolTypes(
        ModuleDefinition game, TypeDefinition currencyType,
        out TypeDefinition journalRecord, out TypeDefinition tool)
    {
        var currency = Class(game, "CurrencyManager");
        Ret(Method(currency, "ChangeCurrency", game.TypeSystem.Void, true,
            ("amount", game.TypeSystem.Int32), ("type", currencyType), ("show", game.TypeSystem.Boolean)));
        Ret(Method(currency, "AddGeoQuietly", game.TypeSystem.Void, true,
            ("amount", game.TypeSystem.Int32)));
        journalRecord = Class(game, "EnemyJournalRecord");
        var journal = Class(game, "EnemyJournalManager");
        Ret(Method(journal, "RecordKill", game.TypeSystem.Void, true,
            ("record", journalRecord), ("show", game.TypeSystem.Boolean), ("force", game.TypeSystem.Boolean)));
        tool = Class(game, "ToolItem");
        Ret(Method(tool, "get_IsEquipped", game.TypeSystem.Boolean, false));
        var multiplier = Method(tool, "get_ReplenishUsageMultiplier", game.TypeSystem.Single, false);
        Ret(multiplier);
        var tools = Class(game, "ToolItemManager");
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
    }

    static void WritePatchesAssembly(Fixture fixture, GameTypes types)
    {
        using var patches = Fixture.NewAssembly("SilksongPatches");
        var module = patches.MainModule;
        var hooks = new TypeDefinition("DualSouls.Mods.Silksong", "SilksongGameplayHooks",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.TypeSystem.Object);
        module.Types.Add(hooks);
        var hookDepth = Fixture.Field(hooks, "Depth", module.TypeSystem.Int32);
        var hookMaxDepth = Fixture.Field(hooks, "MaxDepth", module.TypeSystem.Int32);
        var hookBeginCalls = Fixture.Field(hooks, "BeginCalls", module.TypeSystem.Int32);
        var hookEndCalls = Fixture.Field(hooks, "EndCalls", module.TypeSystem.Int32);

        AddHook(hooks, "BeforeEnemyHit", module.TypeSystem.Void,
            ("target", module.ImportReference(types.Health)),
            ("hit", new ByReferenceType(module.ImportReference(types.HitInstance))));
        AddHook(hooks, "BeforeHeroDamage", module.TypeSystem.Void,
            ("amount", new ByReferenceType(module.TypeSystem.Int32)),
            ("hazard", module.ImportReference(types.Hazard)));
        AddHook(hooks, "BeforeCurrencyChange", module.TypeSystem.Void,
            ("amount", new ByReferenceType(module.TypeSystem.Int32)),
            ("type", module.ImportReference(types.CurrencyType)));
        AddHook(hooks, "BeforeAddGeoQuietly", module.TypeSystem.Void,
            ("amount", new ByReferenceType(module.TypeSystem.Int32)));
        AddHook(hooks, "BeforeJournalKill", module.TypeSystem.Void,
            ("record", module.ImportReference(types.JournalRecord)));
        AddHook(hooks, "BeforeHeroDeath", module.TypeSystem.Void,
            ("nonLethal", module.TypeSystem.Boolean));
        AddHook(hooks, "ShouldForceToolEquipped", module.TypeSystem.Boolean,
            ("tool", module.ImportReference(types.Tool)));
        AddHook(hooks, "BeforeToolReplenishCost", module.TypeSystem.Void,
            ("cost", new ByReferenceType(module.TypeSystem.Single)));
        AddHook(hooks, "BeforeAuthoritativeBoolSet", module.TypeSystem.Void,
            ("player", module.ImportReference(types.Player)),
            ("boolName", module.TypeSystem.String),
            ("value", module.TypeSystem.Boolean));
        AddHook(hooks, "BeginAuthoritativeSilkGrant", module.TypeSystem.Void,
            ("player", module.ImportReference(types.Player)));
        AddHook(hooks, "EndAuthoritativeSilkGrant", module.TypeSystem.Void,
            ("player", module.ImportReference(types.Player)));
        AddHook(hooks, "BeginAuthoritativeSilkPartsGrant", module.TypeSystem.Void,
            ("player", module.ImportReference(types.Player)));
        AddHook(hooks, "EndAuthoritativeSilkPartsGrant", module.TypeSystem.Void,
            ("player", module.ImportReference(types.Player)));
        AddHook(hooks, "BeginAuthoritativeMapUpdate", module.TypeSystem.Void);
        AddHook(hooks, "EndAuthoritativeMapUpdate", module.TypeSystem.Void);
        AddHook(hooks, "BeforeAuthoritativeCrestSlotSet", module.TypeSystem.Void,
            ("slot", module.ImportReference(types.CrestSlot)),
            ("value", module.ImportReference(types.SlotData)));
        AddHook(hooks, "BeforeDeliveryHit", module.TypeSystem.Void,
            ("hits", new ByReferenceType(module.TypeSystem.Int32)));
        AddHook(hooks, "ShouldKeepDeliveries", module.TypeSystem.Boolean);
        AddHook(hooks, "BeforeSaveGameData", module.TypeSystem.Void,
            ("playerData", new ByReferenceType(module.ImportReference(types.Player))));
        AddHook(hooks, "FinishConstantsValue", module.TypeSystem.Void,
            ("action", module.ImportReference(types.ConstantsValue)));
        var target = Fixture.Method(hooks, "FleaGameTarget", module.TypeSystem.Int32);
        Fixture.Parameter(target, "stock", module.TypeSystem.Int32);
        var targetIl = target.Body.GetILProcessor();
        targetIl.Emit(OpCodes.Ldarg_0);
        targetIl.Emit(OpCodes.Ret);

        InstrumentGrantHook(hooks, hookDepth, hookMaxDepth, hookBeginCalls, hookEndCalls, "BeginAuthoritativeSilkGrant", begin: true);
        InstrumentGrantHook(hooks, hookDepth, hookMaxDepth, hookBeginCalls, hookEndCalls, "EndAuthoritativeSilkGrant", begin: false);
        InstrumentGrantHook(hooks, hookDepth, hookMaxDepth, hookBeginCalls, hookEndCalls, "BeginAuthoritativeSilkPartsGrant", begin: true);
        InstrumentGrantHook(hooks, hookDepth, hookMaxDepth, hookBeginCalls, hookEndCalls, "EndAuthoritativeSilkPartsGrant", begin: false);
        patches.Write(Path.Combine(fixture.Staged, "SilksongPatches.dll"));
    }

    static void InstrumentGrantHook(
        TypeDefinition hooks, FieldReference hookDepth, FieldReference hookMaxDepth,
        FieldReference hookBeginCalls, FieldReference hookEndCalls, string name, bool begin)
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

    static void AddHook(TypeDefinition hooks, string name, TypeReference returns,
        params (string Name, TypeReference Type)[] parameters)
    {
        var method = Fixture.Method(hooks, name, returns);
        foreach (var parameter in parameters) Fixture.Parameter(method, parameter.Name, parameter.Type);
        var il = method.Body.GetILProcessor();
        if (returns.MetadataType == MetadataType.Boolean) il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);
    }

    static TypeDefinition Class(ModuleDefinition game, string name, string ns = "")
    {
        var type = new TypeDefinition(ns, name, TypeAttributes.Public, game.TypeSystem.Object);
        game.Types.Add(type);
        return type;
    }

    static TypeDefinition Enum(ModuleDefinition game, string name, string ns = "")
    {
        var type = new TypeDefinition(ns, name,
            TypeAttributes.Public | TypeAttributes.Sealed, game.ImportReference(typeof(Enum)));
        game.Types.Add(type);
        return type;
    }

    static MethodDefinition Method(TypeDefinition type, string name, TypeReference returns, bool isStatic,
        params (string Name, TypeReference Type)[] parameters)
    {
        var method = Fixture.Method(type, name, returns, isStatic);
        foreach (var parameter in parameters) Fixture.Parameter(method, parameter.Name, parameter.Type);
        return method;
    }

    static void Ret(MethodDefinition method)
    {
        var il = method.Body.GetILProcessor();
        if (method.ReturnType.MetadataType == MetadataType.Boolean ||
            method.ReturnType.MetadataType == MetadataType.ValueType) il.Emit(OpCodes.Ldc_I4_0);
        else if (method.ReturnType.MetadataType == MetadataType.Single) il.Emit(OpCodes.Ldc_R4, 1f);
        else if (method.ReturnType.MetadataType != MetadataType.Void) il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ret);
    }
}
