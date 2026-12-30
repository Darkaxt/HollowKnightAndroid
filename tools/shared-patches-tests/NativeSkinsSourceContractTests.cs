using System;
using System.IO;
using DualSouls.Skins;
using Xunit;

namespace SharedPatches.Tests;

public sealed class NativeSkinsSourceContractTests
{
    [Theory]
    [InlineData("HollowKnightNativeModsMenu.cs", "HollowKnightNativeModsMenu")]
    [InlineData("SilksongNativeModsMenu.cs", "SilksongNativeModsMenu")]
    public void ExistingOptionsOwnerOwnsBothRoutes(string file, string owner)
    {
        string source = Menu(file);

        Assert.Contains("enum NativeMenuRoute { Mods, Skins }", source, StringComparison.Ordinal);
        Assert.Contains("NativeMenuRoute.Mods", source, StringComparison.Ordinal);
        Assert.Contains("NativeMenuRoute.Skins", source, StringComparison.Ordinal);
        Assert.Contains("\"MODS\"", source, StringComparison.Ordinal);
        Assert.Contains("\"SKINS\"", source, StringComparison.Ordinal);
        Assert.Contains("Open(NativeMenuRoute route)", source, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(source, "public sealed partial class " + owner + " : MonoBehaviour"));
    }

    [Theory]
    [InlineData("HollowKnightNativeModsMenu.cs")]
    [InlineData("SilksongNativeModsMenu.cs")]
    public void ClonedLabelsStaySingleLineAndRoutesHaveQaCommands(string file)
    {
        // #23: Silksong's cloned labels kept Wrap at their frozen width, stacking "MOD"/"S"
        // and overlapping the Skins rows. Both games must also open and drive Skins by command.
        string source = Menu(file);

        Assert.Contains("horizontalOverflow = HorizontalWrapMode.Overflow", source, StringComparison.Ordinal);
        Assert.Contains("internal static string OpenForCommand(int route)", source, StringComparison.Ordinal);
        Assert.Contains("internal static string SkinCommand(string verb, string argument)", source, StringComparison.Ordinal);
        Assert.Contains("UIGoToOptionsMenu()", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HollowKnightNativeModsMenu.cs")]
    [InlineData("SilksongNativeModsMenu.cs")]
    public void ClonedScreensDestroyTheInheritedOptionsButtonList(string file)
    {
        // #23 (2.0.15 device): a merely disabled clone of the Options MenuButtonList still ran
        // SetupActive inside ShowMenu over destroyed buttons, threw, and left UI input stopped
        // and the Skins/Mods open transition stuck.
        string source = Menu(file);

        Assert.Equal(2, Count(source, "if (oldList != null) UnityObject.Destroy(oldList);"));
        Assert.DoesNotContain("oldList.enabled = false", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HollowKnightNativeModsMenu.cs")]
    [InlineData("SilksongNativeModsMenu.cs")]
    public void SkinsRouteUsesBoundedProfileCheckedBridgeAndRefreshesAfterEveryMutation(string file)
    {
        string source = Menu(file);

        Assert.Contains("SkinLibraryRuntimeBridge", source, StringComparison.Ordinal);
        Assert.Contains("readMenuSnapshot", source, StringComparison.Ordinal);
        Assert.Contains("\"readMenuSnapshot\", SkinProfileId, _skinMenuSession", source, StringComparison.Ordinal);
        Assert.Contains("setMode", source, StringComparison.Ordinal);
        Assert.Contains("setSpriteScope", source, StringComparison.Ordinal);
        Assert.Contains("confirmPack", source, StringComparison.Ordinal);
        Assert.Contains("ApplySkinMutation", source, StringComparison.Ordinal);
        Assert.Contains("RefreshSkinMenu();", source, StringComparison.Ordinal);
        Assert.Contains("InvalidateSkinLibrary()", source, StringComparison.Ordinal);
        Assert.Contains("MaximumSkinSnapshotBytes", source, StringComparison.Ordinal);
        Assert.DoesNotContain("library.json", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PlayerPrefs", source, StringComparison.Ordinal);
        Assert.DoesNotContain("LineFileTweakStore", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HollowKnightNativeModsMenu.cs")]
    [InlineData("SilksongNativeModsMenu.cs")]
    public void SkinsRouteHasControllerPointerFocusAndNativeCancelSemantics(string file)
    {
        string source = Menu(file);

        Assert.Contains("MoveDirection.Left", source, StringComparison.Ordinal);
        Assert.Contains("MoveDirection.Right", source, StringComparison.Ordinal);
        Assert.Contains("IPointerClickHandler", source, StringComparison.Ordinal);
        Assert.Contains("ISelectHandler", source, StringComparison.Ordinal);
        Assert.Contains("ICancelHandler", source, StringComparison.Ordinal);
        Assert.Contains("SelectSkin", source, StringComparison.Ordinal);
        Assert.Contains("FocusSkin", source, StringComparison.Ordinal);
        Assert.Contains("Close();", source, StringComparison.Ordinal);
        Assert.Contains("UIState.PAUSED", source, StringComparison.Ordinal);
        Assert.Contains("BindingIsAlive", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HollowKnightNativeModsMenu.cs")]
    [InlineData("SilksongNativeModsMenu.cs")]
    public void SkinsRouteReadsOnlyTheBoundedLatestObservationAndPresentsEvidenceState(string file)
    {
        string source = Menu(file);

        Assert.Equal(1, Count(source, "readMenuSnapshot"));
        Assert.Contains("if (_skinTransport.Due(Time.unscaledTime)) RefreshSkinMenu();", source, StringComparison.Ordinal);
        Assert.Contains("_skinTransport.CompleteEvidence(wire.evidenceState);", source, StringComparison.Ordinal);
        Assert.Contains("_skinTransport.Cancel();", source, StringComparison.Ordinal);
        Assert.Contains("WireSkinObservation", source, StringComparison.Ordinal);
        Assert.Contains("evidenceState", source, StringComparison.Ordinal);
        Assert.Contains("operationGeneration", source, StringComparison.Ordinal);
        Assert.Contains("resultingConfigSha256", source, StringComparison.Ordinal);
        // The player-facing status is one short line (NativeSkinMenuTextTests): correlation hashes stay in native evidence.
        Assert.Contains("NativeSkinMenuText.Evidence(wire.evidenceState,", source, StringComparison.Ordinal);
        Assert.Contains("NativeSkinMenuText.ChangeResult(_skinMenu,", source, StringComparison.Ordinal);
        Assert.DoesNotContain("wire.observation.operationId", source, StringComparison.Ordinal);
        Assert.DoesNotContain("wire.operationId", source, StringComparison.Ordinal);
        Assert.DoesNotContain("outcomes", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SkinOperationJournal", source, StringComparison.Ordinal);
        Assert.DoesNotContain("UpdateSkin", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HollowKnightNativeModsMenu.cs")]
    [InlineData("SilksongNativeModsMenu.cs")]
    public void SkinsDescriptionRowResetsLineSpacingForWrappedStatus(string file)
    {
        string source = Menu(file);

        // #250: Skins reuses CreateDescriptionRow -> ConfigureDescription; negative lineSpacing from FixVerticalAlign
        // caused wrapped last-rotation status lines to draw over themselves.
        Assert.Contains("CreateDescriptionRow(", source, StringComparison.Ordinal);
        Assert.Contains("lineSpacing = 1f;", source, StringComparison.Ordinal);
        string longDetail = new string('x', 80);
        string evidence = NativeSkinMenuText.Evidence("TERMINAL", "PARTIAL", longDetail);
        Assert.EndsWith("...", evidence, StringComparison.Ordinal);
        Assert.True(evidence.Length <= 70, "Bounded last-rotation status should fit the 96px description box.");
    }

    [Theory]
    [InlineData("HollowKnightSkinLibrary.cs")]
    [InlineData("SilksongSkinLibrary.cs")]
    public void EveryPendingRotationOutcomeUsesTheCorrelatedRotationReport(string file)
    {
        string source = Source(file);

        int start = source.IndexOf("bool ReportManaged", StringComparison.Ordinal);
        int end = source.IndexOf("#endif", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        string transport = source.Substring(start, end - start);
        Assert.Contains("if (observation.PendingOccurrence > 0)\n", transport, StringComparison.Ordinal);
        Assert.DoesNotContain("observation.PendingOccurrence > 0 &&", transport, StringComparison.Ordinal);
        Assert.Contains("CallStatic<bool>(\"reportRotation\"", transport, StringComparison.Ordinal);
        Assert.Contains("observation.SaveSlot", transport, StringComparison.Ordinal);
        Assert.Contains("SkinLibraryTransport.Decode", source, StringComparison.Ordinal);
        int warningStart = transport.IndexOf("string warning", StringComparison.Ordinal);
        int warningEnd = transport.IndexOf("lastWarning = warning;", warningStart, StringComparison.Ordinal);
        Assert.True(warningStart >= 0 && warningEnd > warningStart);
        Assert.DoesNotContain("observation.Detail", transport.Substring(warningStart, warningEnd - warningStart), StringComparison.Ordinal);
        Assert.Contains("string warning = failed ? observation.Status : null;", transport, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HollowKnightSkinLibrary.cs")]
    [InlineData("SilksongSkinLibrary.cs")]
    public void EvidenceWarningsDoNotLogUnredactedRuntimeDetail(string file)
    {
        string source = Source(file);
        int start = source.IndexOf("bool ReportManaged", StringComparison.Ordinal);
        int transport = source.IndexOf("if (observation.PendingOccurrence > 0)", start, StringComparison.Ordinal);
        string warning = source.Substring(start, transport - start);
        Assert.Contains("failed ? observation.Status : null", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("observation.Detail", warning, StringComparison.Ordinal);
        Assert.Contains("Debug.LogWarning", warning, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HollowKnightModsRuntime.cs")]
    [InlineData("SilksongModsRuntime.cs")]
    public void RuntimeExposesOnlyInvalidationNotSkinPersistence(string file)
    {
        string source = Source(file);

        Assert.Contains("internal void InvalidateSkinLibrary()", source, StringComparison.Ordinal);
        Assert.Contains("skinLibrary.Invalidate()", source, StringComparison.Ordinal);
        int boundary = source.IndexOf("skinLibrary.AdmitSaveBoundary();", StringComparison.Ordinal);
        int visual = source.IndexOf("Skins.Tick();", StringComparison.Ordinal);
        int authority = source.IndexOf("skinLibrary.Tick();", StringComparison.Ordinal);
        Assert.True(boundary >= 0 && boundary < visual && visual < authority, "Save admission must precede both profiles' visual tick.");
        Assert.DoesNotContain("library.json", source, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("HollowKnightModsRuntime.cs")]
    [InlineData("SilksongModsRuntime.cs")]
    public void ResumeInvalidatesSettledSkinAuthorityWithoutPolling(string file)
    {
        string source = Source(file);
        Assert.Contains("void OnApplicationPause(bool paused)", source, StringComparison.Ordinal);
        Assert.Contains("if (!paused) InvalidateSkinLibrary();", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HollowKnight")]
    [InlineData("Silksong")]
    public void Save_visual_gate_precedes_discovery_without_reinterpreting_normal_refresh_permission(string profile)
    {
        string runtime = Source(profile + "SkinRuntime.cs");
        string owner = Source(profile + "SkinLibrary.cs");
        int tick = runtime.IndexOf("public void Tick()", StringComparison.Ordinal);
        int gate = runtime.IndexOf("SaveVisualRefreshAllowed?.Invoke()", tick, StringComparison.Ordinal);
        string discovery = profile == "HollowKnight" ? "refreshSchedule.Tick(" : "ownerRefresh.ShouldPoll(";
        int refresh = runtime.IndexOf(discovery, tick, StringComparison.Ordinal);
        Assert.True(tick >= 0 && gate > tick && gate < refresh);
        Assert.Contains("runtime.SaveVisualRefreshAllowed = () => SaveVisualRefreshAllowed;", owner, StringComparison.Ordinal);
        Assert.Contains("controller.InvalidateSave();", owner, StringComparison.Ordinal);
        if (profile == "Silksong") Assert.Contains("VisualRefreshRequired(normalRefresh)", runtime, StringComparison.Ordinal);
        else Assert.True(runtime.IndexOf("hero = nextHero; hud = nextHud;", tick, StringComparison.Ordinal) < gate);
    }

    static int Count(string value, string token)
    {
        int count = 0;
        for (int index = 0; (index = value.IndexOf(token, index, StringComparison.Ordinal)) >= 0;
             index += token.Length) count++;
        return count;
    }

    /// <summary>The menu with its Skins page.</summary>
    static string Menu(string name) => Source(name) + Source(name.Replace(".cs", ".Skins.cs"));

    static string Source(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "native-skin-contracts", name));
}
