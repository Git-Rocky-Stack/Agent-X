using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// Writing to the clipboard throws while another program holds it. Three keys let that exception
/// through, which ended the app, and four said nothing at all when they had copied. Every key that
/// copies is now a CopyButton, which catches it and says on itself what happened.
/// </summary>
public sealed class CopyKeysAreOneControlTests
{
    /// <summary>The control itself, and the export dialog, whose result line says it.</summary>
    private static readonly string[] MayWrite = ["CopyButton.cs", "ExportViewModel.cs"];

    [Fact]
    public void Only_the_copy_key_and_the_export_dialog_write_to_the_clipboard()
    {
        var separator = Path.DirectorySeparatorChar;
        Directory.EnumerateFiles(Path.Combine(ReswLocalization.SourceRoot(), "AgentX.App"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{separator}obj{separator}") && !path.Contains($"{separator}bin{separator}"))
            .Where(path => File.ReadAllText(path).Contains("Clipboard.SetContent"))
            .Select(Path.GetFileName)
            .Should().BeEquivalentTo(MayWrite);
    }

    [Fact]
    public void Code_blocks_in_answers_use_it_too() =>
        File.ReadAllText(Path.Combine(ReswLocalization.SourceRoot(), "AgentX.App", "Controls", "MarkdownMessageControl.xaml.cs"))
            .Should().Contain("new CopyButton");
}
