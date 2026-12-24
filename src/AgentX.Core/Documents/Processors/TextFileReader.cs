using System.Text;

namespace AgentX.Core.Documents.Processors;

/// <summary>Reads text files of the user, whichever program wrote them.</summary>
internal static class TextFileReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// The code page of this Windows installation for programs without Unicode, or Western
    /// European when that is UTF-8. .NET has no such code pages of its own, and its
    /// Encoding.Default is always UTF-8.
    /// </summary>
    private static readonly Encoding CodePage =
        CodePagesEncodingProvider.Instance.GetEncoding(0) ?? CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    /// <summary>
    /// Reads a file as the Unicode encoding its byte order mark names, else as UTF-8, and in
    /// the Windows code page when it is not valid UTF-8. Returns the text without the mark, and
    /// the name of the encoding.
    /// </summary>
    public static async Task<(string Text, string EncodingName)> ReadAsync(string filePath, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
        try
        {
            using var reader = new StreamReader(
                new MemoryStream(bytes), StrictUtf8, detectEncodingFromByteOrderMarks: true);
            var text = await reader.ReadToEndAsync();
            return (text, reader.CurrentEncoding.WebName);
        }
        catch (DecoderFallbackException)
        {
            return (CodePage.GetString(bytes), CodePage.WebName);
        }
    }
}
