using AgentX.App.Helpers;

namespace AgentX.App.ViewModels;

/// <summary>One part of a whole before it is worded: how many, and how much (tokens or bytes).</summary>
public sealed record Share(string Name, long Count, long Amount = 0);

/// <summary>One part of a whole as a page lists it, with a bar for its percentage.</summary>
public sealed record ShareRow(string Name, string Detail, double Percentage)
{
    private const int MaxRows = 6;

    public string PercentageLabel => Figures.Percent(Percentage);

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;

    /// <summary>
    /// The parts in the order given, each with its share of <paramref name="total"/>. The ones past the
    /// fifth are added up in a last row.
    /// </summary>
    public static IReadOnlyList<ShareRow> List(
        IReadOnlyList<Share> shares, long total, string otherName, Func<Share, string> describe)
    {
        if (shares.Count > MaxRows)
        {
            var rest = shares.Skip(MaxRows - 1).ToList();
            shares =
            [
                .. shares.Take(MaxRows - 1),
                new Share(otherName, rest.Sum(share => share.Count), rest.Sum(share => share.Amount))
            ];
        }

        return shares
            .Select(share => new ShareRow(share.Name, describe(share), total > 0 ? share.Count * 100.0 / total : 0))
            .ToList();
    }
}
