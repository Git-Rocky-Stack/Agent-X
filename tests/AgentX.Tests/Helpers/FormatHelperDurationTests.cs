using System.Globalization;
using AgentX.Core.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Helpers;

/// <summary>
/// The same duration read "3200ms" in the chat, "3200 ms" in Workflows, "3s" in Operations and "3.2 s"
/// in Analytics. There is one formatter now, worded by the app's resources.
/// </summary>
public sealed class FormatHelperDurationTests
{
    [Theory]
    [InlineData(0, "0 ms")]
    [InlineData(999, "999 ms")]
    [InlineData(1_000, "1 s")]
    [InlineData(3_240, "3.2 s")]
    [InlineData(42_000, "42 s")]
    [InlineData(60_000, "1 min")]
    [InlineData(90_000, "1.5 min")]
    public void FormatDuration_picks_the_unit_that_reads_best(double milliseconds, string expected)
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            FormatHelper.FormatDuration(milliseconds, localizedText: null).Should().Be(expected);
            FormatHelper.FormatDuration(milliseconds, ReswLocalization.For().GetString).Should().Be(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void FormatDuration_is_worded_in_the_users_language()
    {
        FormatHelper.FormatDuration(90_000, ReswLocalization.For("ja").GetString).Should().EndWith(" 分");
        FormatHelper.FormatDuration(500, ReswLocalization.For("zh-CN").GetString).Should().EndWith(" 毫秒");
    }
}
