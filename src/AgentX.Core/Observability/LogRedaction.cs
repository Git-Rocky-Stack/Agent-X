using System.Security.Cryptography;
using System.Text;

namespace AgentX.Core.Observability;

/// <summary>
/// Privacy-sensitive log helpers (P2-10).
/// <para>
/// A model reply can repeat the passages it was asked about. <see cref="ForLog"/> writes its length
/// and the start of its SHA-256 instead, which is enough to tell replies apart, and none of its text.
/// </para>
/// </summary>
internal static class LogRedaction
{
    private const int HashBytes = 4; // 8 hex chars - enough for grouping equivalent failures

    /// <summary>What a log line says of <paramref name="text"/>: <c>[len=NNN hash=ABCDEF12]</c>.</summary>
    public static string ForLog(string? text) =>
        string.IsNullOrEmpty(text) ? "<empty>" : $"[len={text.Length} hash={ShortHash(text)}]";

    private static string ShortHash(string text)
    {
        Span<byte> hash = stackalloc byte[32];
        if (SHA256.TryHashData(Encoding.UTF8.GetBytes(text), hash, out _))
        {
            return Convert.ToHexString(hash[..HashBytes]);
        }

        return "????????";
    }
}
