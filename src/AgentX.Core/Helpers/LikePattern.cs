namespace AgentX.Core.Helpers;

/// <summary>
/// Patterns for <c>EF.Functions.Like</c>, which matches regardless of case where
/// <c>string.Contains</c> does not.
/// </summary>
internal static class LikePattern
{
    /// <summary>The escape character of <see cref="Containing"/>, to be passed to Like with it.</summary>
    public const string Escape = @"\";

    /// <summary>Matches text that contains <paramref name="value"/> as typed: % and _ are wildcards only to SQLite.</summary>
    public static string Containing(string value) =>
        "%" + value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
}
