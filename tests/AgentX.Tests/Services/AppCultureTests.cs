using System.Globalization;
using AgentX.App.Services;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.Services;

public sealed class AppCultureTests
{
    private static readonly string[] Shipped = ["en-US", "es", "de", "fr", "ja", "zh-CN"];

    private static readonly DateTime Day = new(2026, 12, 23, 19, 50, 0);

    private static CultureInfo Culture(string name) => CultureInfo.CreateSpecificCulture(name);

    [Fact]
    public void A_german_app_on_an_english_windows_names_the_months_in_german()
    {
        var blend = AppCulture.Blend(Culture("de"), Culture("en-US"));

        Day.ToString("d. MMMM yyyy", blend).Should().Be("23. Dezember 2026");
        Day.ToString(blend.DateTimeFormat.MonthDayPattern, blend).Should().Be("23. Dezember");
    }

    [Fact]
    public void Figures_times_and_short_dates_stay_as_windows_is_set()
    {
        var region = Culture("en-US");
        var blend = AppCulture.Blend(Culture("de"), region);

        14143.5.ToString("N1", blend).Should().Be("14,143.5");
        Day.ToString("t", blend).Should().Be(Day.ToString("t", region));
        Day.ToString("d", blend).Should().Be(Day.ToString("d", region));
    }

    [Fact]
    public void A_region_of_the_same_language_is_left_alone()
    {
        var region = Culture("en-GB");

        AppCulture.Blend(Culture("en-US"), region).Should().BeSameAs(region);
    }

    [Fact]
    public void Another_calendar_keeps_its_own_months()
    {
        var region = Culture("fa-IR");

        AppCulture.Blend(Culture("de"), region).Should().BeSameAs(region);
    }

    [Theory]
    [InlineData("de", "de")]
    [InlineData("de-AT", "de-AT")]
    [InlineData("en-GB", "en-GB")]
    [InlineData("zh-SG", "zh-SG")]
    [InlineData("zh-TW", "en-US")]
    [InlineData("it-IT", "en-US")]
    [InlineData("no such language", "en-US")]
    public void The_language_is_the_one_whose_texts_are_on_screen(string wanted, string shown) =>
        AppCulture.Shown(wanted, Shipped).Should().Be(shown);
}
