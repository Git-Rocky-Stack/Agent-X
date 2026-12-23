using AgentX.Core.Data.Entities;

namespace AgentX.Core.Services.Chat;

/// <summary>
/// What two conversations have in common. A branch starts as a copy of the messages before it,
/// so the two read the same from the first message on until one of them went its own way.
/// </summary>
public static class ConversationOverlap
{
    /// <summary>How many messages, counted from the first, are the same in both.</summary>
    public static int Count(IEnumerable<MessageEntity> first, IEnumerable<MessageEntity> second) =>
        first.Zip(second)
            .TakeWhile(pair => pair.First.Role == pair.Second.Role && pair.First.Content == pair.Second.Content)
            .Count();

    /// <summary>
    /// The messages of <paramref name="source"/> that <paramref name="target"/> does not have yet:
    /// neither from the beginning they share nor from an earlier merge, which left them standing
    /// as one run further down.
    /// </summary>
    public static IReadOnlyList<MessageEntity> OnlyIn(
        IReadOnlyList<MessageEntity> source, IReadOnlyList<MessageEntity> target)
    {
        var shared = Count(source, target);
        var own = source.Skip(shared).ToList();
        var merged = Enumerable.Range(shared, target.Count - shared)
            .Select(start => Count(own, target.Skip(start)))
            .DefaultIfEmpty(0)
            .Max();

        // The same question asked in both, answered differently, is not a merged one
        while (merged > 0 && own[merged - 1].Role == "user")
        {
            merged--;
        }

        return own.Skip(merged).ToList();
    }
}
