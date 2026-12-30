using DualSouls.Voices;
using Xunit;

public class VoiceLoadingTests
{
    [Fact]
    public void Quick_load_or_no_file_shows_nothing()
    {
        var quick = new VoiceLoading();
        quick.Begin(1, 10f);
        Assert.Null(quick.Text(10f));
        quick.Report(0, 0.9f);
        Assert.Null(quick.Text(10.4f));
        quick.End(true, 10.45f);
        Assert.Null(quick.Text(10.45f));
        Assert.Null(quick.Text(20f));

        var none = new VoiceLoading();
        none.Begin(0, 10f);
        none.Report(0, 0.5f);
        Assert.Null(none.Text(11f));
        none.End(false, 11f);
        Assert.Null(none.Text(11f));
    }

    [Fact]
    public void Slow_load_shows_rising_numbers_until_it_is_ready()
    {
        var loading = new VoiceLoading();
        loading.Begin(1, 0f);
        Assert.Equal("Loading voices 0 %", loading.Text(0.5f));
        loading.Report(0, 0.4f);
        Assert.Equal("Loading voices 40 %", loading.Text(1f));
        loading.Report(0, 0.2f);
        Assert.Equal("Loading voices 40 %", loading.Text(1.1f));
        loading.Report(0, float.NaN);
        Assert.Equal("Loading voices 40 %", loading.Text(1.2f));
        loading.Report(0, 0.75f);
        Assert.Equal("Loading voices 75 %", loading.Text(2f));
        loading.End(true, 3f);
        Assert.Null(loading.Text(3f));
    }

    [Fact]
    public void Several_files_share_the_percentage_and_never_pass_100()
    {
        var loading = new VoiceLoading();
        loading.Begin(4, 0f);
        int last = 0;
        for (int file = 0; file < 4; file++)
        {
            foreach (float progress in new[] { 0f, 0.5f, 1f, 1.5f })
            {
                loading.Report(file, progress);
                Assert.InRange(loading.Percent, last, 100);
                last = loading.Percent;
            }
            Assert.Equal((file + 1) * 25, last);
        }
        loading.Report(4, 1f);
        Assert.Equal("Loading voices 100 %", loading.Text(5f));
    }

    [Fact]
    public void Failure_is_told_for_four_seconds_also_after_a_quick_load()
    {
        var loading = new VoiceLoading();
        loading.Begin(2, 0f);
        loading.End(false, 0.1f);
        Assert.Equal(VoiceLoading.FailureText, loading.Text(0.1f));
        Assert.Equal(VoiceLoading.FailureText, loading.Text(4f));
        Assert.Null(loading.Text(4.2f));
        loading.Report(2, 1f);
        Assert.Null(loading.Text(5f));
    }
}
