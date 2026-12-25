using System.Globalization;

namespace AgentX.Core.Services.Collections;

/// <summary>
/// One or more collections that belong together: the ones a search looks in, or the ones a
/// workspace profile names. Two sets of the same collections are equal. There is no empty set; no
/// set at all means every document.
/// </summary>
public sealed class CollectionSet : IEquatable<CollectionSet>
{
    private readonly string _stored;

    private CollectionSet(long[] ids)
    {
        Ids = ids;
        _stored = string.Join(',', ids.Select(id => id.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>The ids of the collections, in ascending order and each one once.</summary>
    public IReadOnlyList<long> Ids { get; }

    /// <summary>The set of <paramref name="ids"/>, or null when there are none.</summary>
    public static CollectionSet? Of(params IEnumerable<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        long[] sorted = [.. ids.Distinct().Order()];
        return sorted.Length > 0 ? new CollectionSet(sorted) : null;
    }

    /// <summary>Reads the form <see cref="ToString"/> writes. Anything that is not an id is left out.</summary>
    public static CollectionSet? Parse(string? stored) =>
        Of((stored ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
            .Where(id => id > 0));

    /// <summary>The ids separated by commas ("1,4,12"), which is how the database stores a set.</summary>
    public override string ToString() => _stored;

    public bool Equals(CollectionSet? other) => other is not null && _stored == other._stored;

    public override bool Equals(object? obj) => Equals(obj as CollectionSet);

    public override int GetHashCode() => _stored.GetHashCode(StringComparison.Ordinal);
}
