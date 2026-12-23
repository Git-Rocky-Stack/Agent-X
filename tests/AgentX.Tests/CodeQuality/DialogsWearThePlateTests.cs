using System.Xml.Linq;
using AgentX.Tests.Helpers;
using FluentAssertions;
using Xunit;

namespace AgentX.Tests.CodeQuality;

/// <summary>
/// An implicit style reaches the dialogs built in code but not a class derived from
/// ContentDialog. Jump To, the shortcut list and the export dialog were plain Windows boxes for
/// that reason, with their chords cut off at the edge.
/// </summary>
public sealed class DialogsWearThePlateTests
{
    private static readonly string AppRoot = Path.Combine(ReswLocalization.SourceRoot(), "AgentX.App");

    public static TheoryData<string> Dialogs()
    {
        var dialogs = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppRoot, "Views"), "*.xaml", SearchOption.AllDirectories)
                     .Where(file => XDocument.Load(file).Root!.Name.LocalName == "ContentDialog"))
        {
            dialogs.Add(Path.GetRelativePath(AppRoot, file));
        }

        return dialogs;
    }

    [Theory]
    [MemberData(nameof(Dialogs))]
    public void ADialogClass_NamesThePlateStyle_AndItsKeysAreTranslated(string file)
    {
        var root = XDocument.Load(Path.Combine(AppRoot, file)).Root!;

        ((string?)root.Attribute("Style")).Should().Be("{StaticResource PlateDialogStyle}");

        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var uid = (string)root.Attribute(x + "Uid")!;
        var keys = ReswLocalization.Values("de");
        foreach (var name in new[] { "Title", "PrimaryButtonText", "SecondaryButtonText", "CloseButtonText" }
                     .Where(name => root.Attribute(name) is not null))
        {
            keys.Should().ContainKey($"{uid}.{name}");
        }
    }

    [Fact]
    public void ThePlateStyle_KeepsThePageBehindTheDialogDark()
    {
        // "DialogShowingWithoutSmokeLayer" is the state every dialog in a window is shown in: the
        // framework moves the layer behind the whole window. Hiding it there left the page as
        // bright as the dialog on top of it.
        var styles = File.ReadAllText(Path.Combine(AppRoot, "Styles", "Controls.xaml"));

        styles.Should().Contain("x:Name=\"SmokeLayerBackground\"");
        styles.Should().NotContain("Target=\"SmokeLayerBackground.");
    }

    [Fact]
    public void NoPage_DrawsItsOwnDialog()
    {
        // Three boxes were a dimmed layer with a tray on it: the page showed through behind their
        // text, Tab walked out of them and Esc did nothing
        Directory.EnumerateFiles(Path.Combine(AppRoot, "Views"), "*.xaml", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file).Contains("OverlayBrush"))
            .Select(file => Path.GetRelativePath(AppRoot, file))
            .Should().BeEmpty("a question over the page is a ContentDialog, opened through DialogHost");
    }

    [Fact]
    public void EveryDialog_IsOpenedThroughTheHost()
    {
        // Eight dialogs built on their pages never asked for the light or dark shift the user had
        // chosen, and a second dialog threw
        var others = Directory.EnumerateFiles(AppRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.Combine("AgentX.App", "obj")) && !file.Contains(Path.Combine("AgentX.App", "bin")))
            .Where(file => Path.GetFileName(file) != "DialogHost.cs")
            .Where(file => File.ReadAllText(file).Contains("ialog.ShowAsync()"))
            .Select(file => Path.GetRelativePath(AppRoot, file));

        others.Should().BeEmpty("DialogHost.ShowOverAsync sets the window and the shift");
    }
}
