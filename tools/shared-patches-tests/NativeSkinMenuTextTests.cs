using System;
using DualSouls.Skins;
using Xunit;

namespace SharedPatches.Tests;

public sealed class NativeSkinMenuTextTests
{
    [Fact]
    public void AChangeIsSavedOnlyWhenItsOwnRowReadsDifferently()
    {
        NativeSkinMenuModel menu = Menu("ON", "p0");

        Assert.Equal("CHANGE SAVED · MODE · ON", NativeSkinMenuText.ChangeResult(menu, true, 0, "OFF", null));
        Assert.Equal("CHANGE NOT APPLIED · TRY AGAIN", NativeSkinMenuText.ChangeResult(menu, false, 0, "OFF", null));
        Assert.Equal("CHANGE NOT APPLIED · TRY AGAIN", NativeSkinMenuText.ChangeResult(menu, true, 0, "ON", null));
        Assert.Equal("SELECT FIRST", NativeSkinMenuText.ChangeResult(menu, true, 0, "ON", "SELECT FIRST"));
        Assert.Equal("CHANGE NOT APPLIED · TRY AGAIN", NativeSkinMenuText.ChangeResult(menu, true, -1, "OFF", null));
        Assert.Equal("CHANGE NOT APPLIED · TRY AGAIN", NativeSkinMenuText.ChangeResult(menu, true, 9, "OFF", null));
        Assert.Equal("CHANGE SAVED · Pack 0 · CLEARED",
            NativeSkinMenuText.ChangeResult(Menu("OFF", null), true, 2, "SELECTED", null));
    }

    [Fact]
    public void TheLastRotationNeverReplacesTheAnswerToAChange()
    {
        Assert.True(NativeSkinMenuText.IsAboutAChange("CHANGE SAVED · MODE · ON", null));
        Assert.True(NativeSkinMenuText.IsAboutAChange(NativeSkinMenuText.NotConfirmed, null));
        Assert.True(NativeSkinMenuText.IsAboutAChange("SELECT FIRST", "SELECT FIRST"));
        Assert.False(NativeSkinMenuText.IsAboutAChange("SELECT FIRST", null));
        Assert.False(NativeSkinMenuText.IsAboutAChange("", null));
        Assert.False(NativeSkinMenuText.IsAboutAChange(NativeSkinMenuText.Busy(true), null));
        Assert.True(NativeSkinMenuText.IsFailure(NativeSkinMenuText.Failed("no bridge")));
        Assert.False(NativeSkinMenuText.IsFailure(NativeSkinMenuText.NotConfirmed));
    }

    [Theory]
    [InlineData("TERMINAL", "APPLIED", null, "LAST ROTATION · APPLIED")]
    [InlineData("TERMINAL", "FAILED", "short", "LAST ROTATION · FAILED · short")]
    [InlineData("TERMINAL", "FAILED", "1234567890123456789012345678901234567890X",
        "LAST ROTATION · FAILED · 1234567890123456789012345678901234567890...")]
    [InlineData("TERMINAL", "", "short", "WAITING FOR GAME TO APPLY")]
    [InlineData("UNREADABLE", "APPLIED", null, "SKIN RESULT UNREADABLE")]
    [InlineData("PENDING", "APPLIED", null, "WAITING FOR GAME TO APPLY")]
    [InlineData(null, null, null, "WAITING FOR GAME TO APPLY")]
    public void TheLastRotationIsOneShortLine(string state, string status, string detail, string expected) =>
        Assert.Equal(expected, NativeSkinMenuText.Evidence(state, status, detail));

    [Fact]
    public void RowsAndTheReportShowLabelAndValue()
    {
        NativeSkinMenuModel menu = Menu("ON", "p0");
        menu.SelectRow(2);

        Assert.Equal("PACK 0     ENABLED", NativeSkinMenuText.Row(menu.Rows[2]));
        Assert.Equal("BACK", NativeSkinMenuText.Row(menu.Rows[3]));
        Assert.Equal("ready=True inflight=False status=S\n0   MODE = ON\n1   SPRITES = EVERYTHING\n" +
            "2 > Pack 0 = ENABLED\n3   BACK = \n", NativeSkinMenuText.Report(menu, true, false, "S"));
        Assert.Equal("Select this installed skin for the current mode.", NativeSkinMenuText.FocusDescription(menu));
        Assert.Equal("The installed skin library is unavailable.", NativeSkinMenuText.FocusDescription(null));
    }

    static NativeSkinMenuModel Menu(string mode, string selected) =>
        new NativeSkinMenuModel(new NativeSkinMenuSnapshot("silksong", "configuration", mode, "ALL", selected,
            Array.Empty<string>(), new[] { new NativeSkinPackDescriptor("p0", "Pack 0", "A") }), 3);
}
