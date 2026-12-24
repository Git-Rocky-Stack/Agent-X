using System.Globalization;

namespace AgentX.App.Services;

/// <summary>
/// Gives .NET the language the app is shown in. Without this, a German app on an English Windows
/// writes "23. Dec 2026": the order comes from the app's texts, the month from Windows.
/// </summary>
public static class AppCulture
{
    private const string Fallback = "en-US";

    /// <summary>
    /// Sets the culture of every thread that has none of its own. Words in dates follow
    /// <paramref name="language"/>; figures, times and short dates stay as Windows is set.
    /// </summary>
    public static void Follow(string language, IEnumerable<string> shipped)
    {
        var words = CultureInfo.CreateSpecificCulture(Shown(language, shipped));
        CultureInfo.DefaultThreadCurrentUICulture = words;
        CultureInfo.DefaultThreadCurrentCulture = Blend(words, CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// The language the user sees: <paramref name="language"/> when the app ships it or a sibling of
    /// it (de-AT reads the German texts), otherwise English.
    /// </summary>
    public static string Shown(string language, IEnumerable<string> shipped)
    {
        try
        {
            var wanted = CultureInfo.GetCultureInfo(language);
            return shipped.Any(code => IsSameWriting(CultureInfo.GetCultureInfo(code), wanted)) ? wanted.Name : Fallback;
        }
        catch (CultureNotFoundException)
        {
            return Fallback;
        }
    }

    /// <summary>
    /// <paramref name="region"/> with the month and day names of <paramref name="words"/>, and with
    /// its order wherever a date spells the month out.
    /// </summary>
    public static CultureInfo Blend(CultureInfo words, CultureInfo region)
    {
        if (IsSameWriting(words, region)
            || words.DateTimeFormat.Calendar is not GregorianCalendar
            || region.DateTimeFormat.Calendar is not GregorianCalendar)
        {
            // The names of another calendar's months do not fit the region's.
            return region;
        }

        var blend = (CultureInfo)region.Clone();
        var (to, from) = (blend.DateTimeFormat, words.DateTimeFormat);
        to.MonthNames = from.MonthNames;
        to.MonthGenitiveNames = from.MonthGenitiveNames;
        to.AbbreviatedMonthNames = from.AbbreviatedMonthNames;
        to.AbbreviatedMonthGenitiveNames = from.AbbreviatedMonthGenitiveNames;
        to.DayNames = from.DayNames;
        to.AbbreviatedDayNames = from.AbbreviatedDayNames;
        to.ShortestDayNames = from.ShortestDayNames;
        to.MonthDayPattern = from.MonthDayPattern;
        to.YearMonthPattern = from.YearMonthPattern;
        to.LongDatePattern = from.LongDatePattern;
        return blend;
    }

    /// <summary>Same language in the same script: zh-TW is not served by the texts of zh-CN.</summary>
    private static bool IsSameWriting(CultureInfo one, CultureInfo other) =>
        one.TwoLetterISOLanguageName == other.TwoLetterISOLanguageName && IsTraditional(one) == IsTraditional(other);

    private static bool IsTraditional(CultureInfo culture)
    {
        for (; !string.IsNullOrEmpty(culture.Name); culture = culture.Parent)
        {
            if (culture.Name == "zh-Hant")
            {
                return true;
            }
        }

        return false;
    }
}
