namespace AgentX.Core.Helpers;

internal static class Sampling
{
    /// <summary>
    /// All items, or <paramref name="max"/> of them (at least two) at even distances from the
    /// first to the last.
    /// </summary>
    public static IReadOnlyList<T> SpreadEvenly<T>(IReadOnlyList<T> items, int max) =>
        items.Count <= max
            ? items
            : Enumerable.Range(0, max).Select(i => items[(int)((long)i * (items.Count - 1) / (max - 1))]).ToList();
}
