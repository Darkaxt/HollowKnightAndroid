using DualSouls.Mods;
using Xunit;

namespace SharedPatches.Tests;

[Collection(HollowKnightGameApiCollection.Name)]
public sealed class OneHitKillsTests
{
    [Theory]
    [InlineData("off", OneHitMode.Off)] [InlineData("on", OneHitMode.Regular)] [InlineData("bosses_too", OneHitMode.BossesToo)]
    public void EveryValueOfTheRowIsAModeAndBack(string value, OneHitMode mode)
    {
        Assert.Equal(mode, OneHitKills.Parse(value));
        Assert.Equal(value, OneHitKills.Value(mode));
    }

    [Fact]
    public void AnEnemyIsJudgedByItsHealthAtTheFirstHit()
    {
        try
        {
            object regular = new object(), boss = new object();
            OneHitKills.Mode = OneHitMode.Regular;
            Assert.True(OneHitKills.Damage(regular, 199, 5) > 100000);
            Assert.Equal(5, OneHitKills.Damage(boss, 200, 5));
            Assert.Equal(5, OneHitKills.Damage(boss, 10, 5));
            Assert.Equal(0, OneHitKills.Damage(regular, 199, 0));

            OneHitKills.Mode = OneHitMode.BossesToo;
            Assert.True(OneHitKills.Damage(boss, 200, 5) > 100000);

            OneHitKills.Mode = OneHitMode.Off;
            Assert.Equal(5, OneHitKills.Damage(regular, 199, 5));
        }
        finally { OneHitKills.Mode = OneHitMode.Off; }
    }
}
